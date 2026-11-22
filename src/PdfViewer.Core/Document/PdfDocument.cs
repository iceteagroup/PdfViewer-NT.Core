// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using PdfEngine.Interop;

namespace PdfEngine;

/// <summary>
/// A PDF document opened with PDFium: pages, outline, attachments, annotations, form fields, editing and saving.
/// The members can be called from any thread (every PDFium call is serialized by <see cref="PdfiumLibrary.Sync"/>);
/// the events of the form environment are raised on the thread that made the call, or on the
/// <see cref="SynchronizationContext"/> of the thread that opened the document for timers.
/// </summary>
public sealed unsafe class PdfDocument : IDisposable
{
    private const int MaxLoadedPages = 48;

    private IntPtr _handle;
    private void* _data;
    private readonly nuint _dataLength;
    private readonly PdfPage[] _pages;
    private readonly LinkedList<PdfPage> _loaded = new();
    private IReadOnlyList<PdfBookmark>? _bookmarks;
    private List<PdfAttachment>? _attachments;
    private bool _modified;

    private PdfDocument(IntPtr handle, void* data, nuint length, string? fileName)
    {
        _handle = handle;
        _data = data;
        _dataLength = length;
        FileName = fileName;
        int count = PdfiumNative.FPDF_GetPageCount(handle);
        _pages = new PdfPage[Math.Max(0, count)];
        for (int i = 0; i < _pages.Length; i++)
            _pages[i] = new PdfPage(this, i);
        Form = new PdfForm(this);
    }

    /// <summary>Opens a PDF file. The file is read into memory, so it can be overwritten by a save.</summary>
    /// <exception cref="PdfPasswordException">The document is encrypted and the password is missing or wrong.</exception>
    public static PdfDocument Load(string path, string? password = null)
    {
        using var stream = File.OpenRead(path);
        return Load(stream, password, path);
    }

    /// <summary>Opens a PDF document from a stream (read to its end).</summary>
    public static PdfDocument Load(Stream stream, string? password = null, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Load(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), password, fileName);
    }

    /// <summary>Opens a PDF document from bytes (copied).</summary>
    public static PdfDocument Load(ReadOnlySpan<byte> data, string? password = null, string? fileName = null)
    {
        PdfiumLibrary.EnsureInitialized();
        nuint length = (nuint)data.Length;
        void* copy = NativeMemory.Alloc(Math.Max(length, 1));
        data.CopyTo(new Span<byte>(copy, data.Length));
        lock (PdfiumLibrary.Sync)
        {
            IntPtr handle = PdfiumNative.FPDF_LoadMemDocument64(copy, length, password);
            if (handle == IntPtr.Zero)
            {
                ulong error = PdfiumNative.FPDF_GetLastError().Value;
                NativeMemory.Free(copy);
                throw PdfException.FromError(error);
            }
            return new PdfDocument(handle, copy, length, fileName);
        }
    }

    /// <summary>Creates a new document with no page (the editing API adds pages, for example in tests).</summary>
    public static PdfDocument CreateNew()
    {
        PdfiumLibrary.EnsureInitialized();
        lock (PdfiumLibrary.Sync)
        {
            IntPtr handle = PdfiumNative.FPDF_CreateNewDocument();
            return new PdfDocument(handle, null, 0, null);
        }
    }

    internal IntPtr Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(_handle == IntPtr.Zero, this);
            return _handle;
        }
    }

    public bool IsDisposed => _handle == IntPtr.Zero;

    /// <summary>The path the document was opened from, or null.</summary>
    public string? FileName { get; set; }

    /// <summary>The form fill environment (interactive form fields).</summary>
    public PdfForm Form { get; }

    /// <summary>The number of pages.</summary>
    public int PageCount => _pages.Length;

    /// <summary>The pages.</summary>
    public IReadOnlyList<PdfPage> Pages => _pages;

    /// <summary>True when the document was changed since it was opened or saved (form values, annotations, edits).</summary>
    public bool IsModified
    {
        get => _modified;
        internal set
        {
            if (_modified == value)
                return;
            _modified = value;
            ModifiedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised when <see cref="IsModified"/> changes.</summary>
    public event EventHandler? ModifiedChanged;

    /// <summary>Raised when the content of a page changed (an annotation added or removed, an edit, a redaction).</summary>
    public event EventHandler<PdfPageChangedEventArgs>? PageChanged;

    /// <summary>Raised when the attachments of the document changed.</summary>
    public event EventHandler? AttachmentsChanged;

    internal void OnPageChanged(int pageIndex, bool annotationsChanged)
    {
        IsModified = true;
        _pages[pageIndex].InvalidateText();
        PageChanged?.Invoke(this, new PdfPageChangedEventArgs(pageIndex, annotationsChanged));
    }

    /// <summary>The PDF version as 14 for 1.4, 17 for 1.7, or 0 when unknown.</summary>
    public int Version
    {
        get
        {
            lock (PdfiumLibrary.Sync)
                return PdfiumNative.FPDF_GetFileVersion(Handle, out int version) != 0 ? version : 0;
        }
    }

    /// <summary>The permission flags of an encrypted document (PDF 32000-1 table 22); all bits set when unencrypted.</summary>
    public uint Permissions
    {
        get
        {
            lock (PdfiumLibrary.Sync)
                return (uint)PdfiumNative.FPDF_GetDocPermissions(Handle).Value;
        }
    }

    /// <summary>True when the document allows printing.</summary>
    public bool CanPrint => (Permissions & 0x4) != 0;

    /// <summary>True when the document allows copying text.</summary>
    public bool CanCopy => (Permissions & 0x10) != 0;

    /// <summary>A metadata value of the Info dictionary: Title, Author, Subject, Keywords, Creator, Producer, CreationDate, ModDate.</summary>
    public string GetMetadata(string key)
    {
        lock (PdfiumLibrary.Sync)
        {
            IntPtr h = Handle;
            return PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDF_GetMetaText(h, key, (void*)b, l));
        }
    }

    /// <summary>The document title (metadata), or an empty string.</summary>
    public string Title => GetMetadata("Title");

    /// <summary>The page label of a page (as "iv" or "A-3"), or an empty string when the document defines none.</summary>
    public string GetPageLabel(int pageIndex)
    {
        lock (PdfiumLibrary.Sync)
        {
            IntPtr h = Handle;
            return PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDF_GetPageLabel(h, pageIndex, (void*)b, l));
        }
    }

    /// <summary>The outline (bookmarks) of the document.</summary>
    public IReadOnlyList<PdfBookmark> Bookmarks
    {
        get
        {
            if (_bookmarks == null)
            {
                lock (PdfiumLibrary.Sync)
                    _bookmarks = PdfBookmark.Read(this, IntPtr.Zero, 0);
            }
            return _bookmarks;
        }
    }

    /// <summary>The embedded files of the document.</summary>
    public IReadOnlyList<PdfAttachment> Attachments
    {
        get
        {
            if (_attachments == null)
            {
                lock (PdfiumLibrary.Sync)
                {
                    var list = new List<PdfAttachment>();
                    int count = PdfiumNative.FPDFDoc_GetAttachmentCount(Handle);
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr a = PdfiumNative.FPDFDoc_GetAttachment(Handle, i);
                        if (a != IntPtr.Zero)
                            list.Add(PdfAttachment.Read(a, i, null));
                    }
                    _attachments = list;
                }
            }
            return _attachments;
        }
    }

    /// <summary>Embeds a file in the document.</summary>
    public void AddAttachment(string name, ReadOnlySpan<byte> contents, string? description = null)
    {
        lock (PdfiumLibrary.Sync)
        {
            IntPtr a = PdfiumNative.FPDFDoc_AddAttachment(Handle, name);
            if (a == IntPtr.Zero)
                throw new PdfException($"The attachment \"{name}\" could not be added (the name may already exist).");
            fixed (byte* p = contents)
            {
                if (PdfiumNative.FPDFAttachment_SetFile(a, Handle, p, new CULong((nuint)contents.Length)) == 0)
                    throw new PdfException($"The contents of the attachment \"{name}\" could not be set.");
            }
            if (!string.IsNullOrEmpty(description))
                PdfiumNative.FPDFAttachment_SetStringValue(a, "Desc", description);
            _attachments = null;
        }
        IsModified = true;
        AttachmentsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes an embedded file.</summary>
    public void RemoveAttachment(PdfAttachment attachment)
    {
        if (attachment.PageIndex >= 0)
            throw new InvalidOperationException("File attachment annotations are removed with the annotation.");
        lock (PdfiumLibrary.Sync)
        {
            if (PdfiumNative.FPDFDoc_DeleteAttachment(Handle, attachment.Index) == 0)
                throw new PdfException($"The attachment \"{attachment.Name}\" could not be removed.");
            _attachments = null;
        }
        IsModified = true;
        AttachmentsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The digital signatures of the document (read only: PDFium does not validate them).</summary>
    public IReadOnlyList<PdfSignatureInfo> GetSignatures()
    {
        var list = new List<PdfSignatureInfo>();
        lock (PdfiumLibrary.Sync)
        {
            int count = PdfiumNative.FPDF_GetSignatureCount(Handle);
            for (int i = 0; i < count; i++)
            {
                IntPtr s = PdfiumNative.FPDF_GetSignatureObject(Handle, i);
                if (s == IntPtr.Zero)
                    continue;
                string reason = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFSignatureObj_GetReason(s, (void*)b, l));
                string time = PdfiumLibrary.GetAscii((b, l) => PdfiumNative.FPDFSignatureObj_GetTime(s, (void*)b, l));
                string filter = PdfiumLibrary.GetAscii((b, l) => PdfiumNative.FPDFSignatureObj_GetSubFilter(s, (void*)b, l));
                list.Add(new PdfSignatureInfo(i, reason, PdfDate.Parse(time), filter));
            }
        }
        return list;
    }

    /// <summary>Gets a page (pages are loaded on demand and unloaded when many are loaded).</summary>
    public PdfPage GetPage(int index) => _pages[index];

    /// <summary>The size of a page in points, without loading it (the page's /Rotate applied).</summary>
    public PdfSize GetPageSize(int index)
    {
        lock (PdfiumLibrary.Sync)
        {
            return PdfiumNative.FPDF_GetPageSizeByIndexF(Handle, index, out FS_SIZEF size) != 0
                ? new PdfSize(size.Width, size.Height)
                : new PdfSize(612, 792);
        }
    }

    // ---- loaded pages ----

    /// <summary>Loads a page (or returns its handle); must be called under the PDFium lock.</summary>
    internal IntPtr LoadPage(PdfPage page)
    {
        if (page.LoadedHandle != IntPtr.Zero)
        {
            if (page.Node != null && page.Node != _loaded.First)
            {
                _loaded.Remove(page.Node);
                _loaded.AddFirst(page.Node);
            }
            return page.LoadedHandle;
        }
        IntPtr handle = PdfiumNative.FPDF_LoadPage(Handle, page.Index);
        if (handle == IntPtr.Zero)
            throw new PdfException($"Page {page.Index + 1} could not be loaded.");
        page.LoadedHandle = handle;
        page.Node = _loaded.AddFirst(page);
        Form.OnPageLoaded(page);
        while (_loaded.Count > MaxLoadedPages)
        {
            LinkedListNode<PdfPage>? victim = _loaded.Last;
            while (victim != null && Form.FocusedPageIndex == victim.Value.Index)
                victim = victim.Previous;
            if (victim == null || victim.Value == page)
                break;
            UnloadPage(victim.Value);
        }
        return handle;
    }

    internal PdfPage? FindLoadedPage(IntPtr handle)
    {
        foreach (PdfPage p in _loaded)
        {
            if (p.LoadedHandle == handle)
                return p;
        }
        return null;
    }

    private void UnloadPage(PdfPage page)
    {
        if (page.LoadedHandle == IntPtr.Zero)
            return;
        page.CloseTextPage();
        Form.OnPageUnloading(page);
        PdfiumNative.FPDF_ClosePage(page.LoadedHandle);
        page.LoadedHandle = IntPtr.Zero;
        if (page.Node != null)
            _loaded.Remove(page.Node);
        page.Node = null;
    }

    /// <summary>Removes a page's cached state after its content was regenerated.</summary>
    internal void ReloadPage(PdfPage page)
    {
        UnloadPage(page);
    }

    // ---- saving ----

    /// <summary>Saves the document (with the current form values, annotations and edits) to a stream.</summary>
    /// <param name="stream">The destination.</param>
    /// <param name="incremental">Appends the changes to the original file instead of rewriting it (keeps digital signatures valid).</param>
    public void Save(Stream stream, bool incremental = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var gc = GCHandle.Alloc(stream);
        var block = (FileWriteBlock*)NativeMemory.AllocZeroed((nuint)sizeof(FileWriteBlock));
        try
        {
            block->Write.Version = 1;
            block->Write.WriteBlock = (IntPtr)(delegate* unmanaged<FPDF_FILEWRITE*, void*, CULong, int>)&WriteBlock;
            block->Owner = GCHandle.ToIntPtr(gc);
            lock (PdfiumLibrary.Sync)
            {
                Form.CommitFocusedField();
                uint flags = incremental ? PdfiumConstants.FPDF_INCREMENTAL : PdfiumConstants.FPDF_NO_INCREMENTAL;
                if (PdfiumNative.FPDF_SaveAsCopy(Handle, &block->Write, flags) == 0)
                    throw new PdfException("The document could not be saved.");
            }
        }
        finally
        {
            NativeMemory.Free(block);
            gc.Free();
        }
        IsModified = false;
    }

    /// <summary>Saves the document to a file (which may be the file it was opened from).</summary>
    public void Save(string path, bool incremental = false)
    {
        var buffer = new MemoryStream();
        Save(buffer, incremental);
        File.WriteAllBytes(path, buffer.ToArray());
        FileName = path;
    }

    [UnmanagedCallersOnly]
    private static int WriteBlock(FPDF_FILEWRITE* self, void* data, CULong size)
    {
        try
        {
            var block = (FileWriteBlock*)self;
            var stream = (Stream)GCHandle.FromIntPtr(block->Owner).Target!;
            stream.Write(new ReadOnlySpan<byte>(data, checked((int)size.Value)));
            return 1;
        }
        catch
        {
            return 0;
        }
    }

    public void Dispose()
    {
        lock (PdfiumLibrary.Sync)
        {
            if (_handle == IntPtr.Zero)
                return;
            while (_loaded.First != null)
            {
                PdfPage page = _loaded.First.Value;
                page.CloseTextPage();
                Form.OnPageUnloading(page);
                PdfiumNative.FPDF_ClosePage(page.LoadedHandle);
                page.LoadedHandle = IntPtr.Zero;
                page.Node = null;
                _loaded.RemoveFirst();
            }
            Form.Dispose();
            PdfiumNative.FPDF_CloseDocument(_handle);
            _handle = IntPtr.Zero;
            if (_data != null)
            {
                NativeMemory.Free(_data);
                _data = null;
            }
        }
        GC.SuppressFinalize(this);
    }

    ~PdfDocument()
    {
        // Documents must be disposed: PDFium is single threaded and the finalizer thread may not call into it
        // while another thread does. The lock makes that safe.
        Dispose();
    }
}

/// <summary>A page size in points.</summary>
public readonly record struct PdfSize(double Width, double Height);

/// <summary>Arguments of <see cref="PdfDocument.PageChanged"/>.</summary>
public sealed class PdfPageChangedEventArgs(int pageIndex, bool annotationsChanged) : EventArgs
{
    public int PageIndex { get; } = pageIndex;
    public bool AnnotationsChanged { get; } = annotationsChanged;
}

/// <summary>A digital signature of the document.</summary>
public sealed record PdfSignatureInfo(int Index, string Reason, DateTime? Time, string SubFilter);

/// <summary>An error from PDFium.</summary>
public class PdfException : Exception
{
    public PdfException(string message) : base(message) { }

    internal static PdfException FromError(ulong error) => error switch
    {
        2 => new PdfException("The file could not be opened."),
        3 => new PdfException("The file is not a PDF document or is damaged."),
        4 => new PdfPasswordException(),
        5 => new PdfException("The document uses an unsupported security handler."),
        6 => new PdfException("A page could not be loaded."),
        _ => new PdfException("The document could not be opened."),
    };
}

/// <summary>The document is encrypted: the password is missing or wrong.</summary>
public sealed class PdfPasswordException : PdfException
{
    public PdfPasswordException() : base("The document is protected by a password.") { }
}

internal static class PdfDate
{
    /// <summary>Parses a PDF date ("D:YYYYMMDDHHmmSSOHH'mm'").</summary>
    public static DateTime? Parse(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        string s = value.StartsWith("D:", StringComparison.Ordinal) ? value.Substring(2) : value;
        int Part(int start, int length, int fallback) =>
            s.Length >= start + length && int.TryParse(s.AsSpan(start, length), out int v) ? v : fallback;
        try
        {
            int year = Part(0, 4, 0);
            if (year == 0)
                return null;
            int month = Math.Clamp(Part(4, 2, 1), 1, 12);
            int day = Math.Clamp(Part(6, 2, 1), 1, DateTime.DaysInMonth(year, month));
            var local = new DateTime(year, month, day,
                Math.Clamp(Part(8, 2, 0), 0, 23), Math.Clamp(Part(10, 2, 0), 0, 59), Math.Clamp(Part(12, 2, 0), 0, 59), DateTimeKind.Unspecified);
            if (s.Length > 14 && (s[14] == '+' || s[14] == '-'))
            {
                int sign = s[14] == '-' ? -1 : 1;
                int hours = Part(15, 2, 0);
                int minutes = s.Length >= 20 ? Part(18, 2, 0) : 0;
                return DateTime.SpecifyKind(local - sign * new TimeSpan(hours, minutes, 0), DateTimeKind.Utc).ToLocalTime();
            }
            if (s.Length > 14 && s[14] == 'Z')
                return DateTime.SpecifyKind(local, DateTimeKind.Utc).ToLocalTime();
            return local;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static string Format(DateTime time)
    {
        DateTime local = time.Kind == DateTimeKind.Utc ? time.ToLocalTime() : time;
        TimeSpan offset = TimeZoneInfo.Local.GetUtcOffset(local);
        char sign = offset < TimeSpan.Zero ? '-' : '+';
        offset = offset.Duration();
        return $"D:{local:yyyyMMddHHmmss}{sign}{offset.Hours:D2}'{offset.Minutes:D2}'";
    }
}
