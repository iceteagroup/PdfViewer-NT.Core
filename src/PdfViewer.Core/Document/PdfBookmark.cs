// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using PdfEngine.Interop;

namespace PdfEngine;

/// <summary>An entry of the document outline.</summary>
public sealed unsafe class PdfBookmark
{
    private PdfBookmark(string title, PdfDestination? destination, string? uri, bool isOpen, IReadOnlyList<PdfBookmark> children)
    {
        Title = title;
        Destination = destination;
        Uri = uri;
        IsOpen = isOpen;
        Children = children;
    }

    public string Title { get; }

    /// <summary>The place the entry goes to, or null (a web address, or nothing).</summary>
    public PdfDestination? Destination { get; }

    /// <summary>A web address the entry opens, or null.</summary>
    public string? Uri { get; }

    /// <summary>True when the entry is shown expanded (a positive /Count).</summary>
    public bool IsOpen { get; }

    public IReadOnlyList<PdfBookmark> Children { get; }

    public override string ToString() => Title;

    internal static IReadOnlyList<PdfBookmark> Read(PdfDocument document, IntPtr parent, int depth)
    {
        var list = new List<PdfBookmark>();
        if (depth > 64)
            return list;
        IntPtr doc = document.Handle;
        IntPtr item = PdfiumNative.FPDFBookmark_GetFirstChild(doc, parent);
        var seen = new HashSet<IntPtr>();
        while (item != IntPtr.Zero && seen.Add(item) && list.Count < 10000)
        {
            IntPtr current = item;
            string title = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFBookmark_GetTitle(current, (void*)b, l));
            PdfDestination? destination = null;
            string? uri = null;
            IntPtr dest = PdfiumNative.FPDFBookmark_GetDest(doc, current);
            if (dest != IntPtr.Zero)
            {
                destination = PdfDestination.Read(doc, dest);
            }
            else
            {
                IntPtr action = PdfiumNative.FPDFBookmark_GetAction(current);
                if (action != IntPtr.Zero)
                    PdfPage.ReadAction(doc, action, out destination, out uri, out _);
            }
            int count = PdfiumNative.FPDFBookmark_GetCount(current);
            list.Add(new PdfBookmark(title, destination, uri, count > 0, Read(document, current, depth + 1)));
            item = PdfiumNative.FPDFBookmark_GetNextSibling(doc, current);
        }
        return list;
    }
}

/// <summary>A file embedded in the document (in its EmbeddedFiles name tree, or in a file attachment annotation).</summary>
public sealed unsafe class PdfAttachment
{
    private readonly byte[] _data;

    private PdfAttachment(int index, int pageIndex, string name, string description, DateTime? created, DateTime? modified, byte[] data)
    {
        Index = index;
        PageIndex = pageIndex;
        Name = name;
        Description = description;
        CreationDate = created;
        ModificationDate = modified;
        _data = data;
    }

    /// <summary>The index of the attachment in the document, or of its annotation on its page.</summary>
    public int Index { get; }

    /// <summary>The page of a file attachment annotation, or -1 for a document attachment.</summary>
    public int PageIndex { get; }

    public string Name { get; }
    public string Description { get; }
    public DateTime? CreationDate { get; }
    public DateTime? ModificationDate { get; }

    /// <summary>The size of the file in bytes.</summary>
    public long Size => _data.Length;

    /// <summary>The contents of the file.</summary>
    public byte[] GetData() => (byte[])_data.Clone();

    /// <summary>Writes the file.</summary>
    public void SaveTo(string path) => System.IO.File.WriteAllBytes(path, _data);

    public override string ToString() => Name;

    internal static PdfAttachment Read(IntPtr attachment, int index, int? pageIndex)
    {
        string name = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAttachment_GetName(attachment, (void*)b, l));
        string desc = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAttachment_GetStringValue(attachment, "Desc", (void*)b, l));
        string created = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAttachment_GetStringValue(attachment, "CreationDate", (void*)b, l));
        string modified = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAttachment_GetStringValue(attachment, "ModDate", (void*)b, l));
        byte[] data = [];
        if (PdfiumNative.FPDFAttachment_GetFile(attachment, null, new CULong(0), out CULong length) != 0 && length.Value > 0)
        {
            data = new byte[length.Value];
            fixed (byte* p = data)
                PdfiumNative.FPDFAttachment_GetFile(attachment, p, length, out _);
        }
        return new PdfAttachment(index, pageIndex ?? -1, string.IsNullOrEmpty(name) ? "attachment" : name, desc,
            PdfDate.Parse(created), PdfDate.Parse(modified), data);
    }
}
