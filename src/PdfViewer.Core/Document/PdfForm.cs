// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using PdfEngine.Interop;

namespace PdfEngine;

/// <summary>The cursors PDFium asks for over form fields.</summary>
public enum PdfFormCursor
{
    Arrow = 0, SizeNESW = 1, SizeNWSE = 2, IBeam = 3, IBeamHorizontal = 4, Hand = 5,
}

/// <summary>Keyboard modifiers.</summary>
[Flags]
public enum PdfKeyModifiers
{
    None = 0, Shift = 1, Control = 2, Alt = 4, Meta = 8,
}

/// <summary>Arguments of <see cref="PdfForm.Invalidated"/>: an area of a page to repaint.</summary>
public sealed class PdfFormInvalidatedEventArgs(int pageIndex, PdfRect area) : EventArgs
{
    public int PageIndex { get; } = pageIndex;
    public PdfRect Area { get; } = area;
}

/// <summary>Arguments of <see cref="PdfForm.TextFieldFocusChanged"/>.</summary>
public sealed class PdfTextFieldFocusEventArgs(bool focused, string value) : EventArgs
{
    /// <summary>True when a text field (or an editable combo box) got the focus; false when it lost it.</summary>
    public bool Focused { get; } = focused;
    public string Value { get; } = value;
}

/// <summary>
/// The interactive form (AcroForm) of a document: forwards pointer and keyboard input to PDFium's form filler,
/// which edits text fields, toggles check boxes and radio buttons, opens combo boxes and list boxes, and draws them.
/// No JavaScript runs (the PDFium build has no V8).
/// </summary>
public sealed unsafe class PdfForm : IDisposable
{
    private readonly PdfDocument _document;
    private IntPtr _handle;
    private FormFillInfoBlock* _info;
    private GCHandle _self;
    private readonly SynchronizationContext? _context;
    private readonly Dictionary<int, Timer> _timers = new();
    private int _nextTimer = 1;
    private bool _highlight = true;

    internal PdfForm(PdfDocument document)
    {
        _document = document;
        _context = SynchronizationContext.Current;
        _self = GCHandle.Alloc(this);
        _info = (FormFillInfoBlock*)NativeMemory.AllocZeroed((nuint)sizeof(FormFillInfoBlock));
        _info->Owner = GCHandle.ToIntPtr(_self);
        ref FPDF_FORMFILLINFO i = ref _info->Info;
        i.Version = 2;
        i.FFI_Invalidate = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, IntPtr, double, double, double, double, void>)&OnInvalidate;
        i.FFI_OutputSelectedRect = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, IntPtr, double, double, double, double, void>)&OnInvalidate;
        i.FFI_SetCursor = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, int, void>)&OnSetCursor;
        i.FFI_SetTimer = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, int, IntPtr, int>)&OnSetTimer;
        i.FFI_KillTimer = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, int, void>)&OnKillTimer;
        i.FFI_GetLocalTime = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, FPDF_SYSTEMTIME>)&OnGetLocalTime;
        i.FFI_OnChange = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, void>)&OnChange;
        i.FFI_GetPage = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, IntPtr, int, IntPtr>)&OnGetPage;
        i.FFI_GetCurrentPage = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, IntPtr, IntPtr>)&OnGetCurrentPage;
        i.FFI_GetRotation = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, IntPtr, int>)&OnGetRotation;
        i.FFI_ExecuteNamedAction = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, byte*, void>)&OnNamedAction;
        i.FFI_SetTextFieldFocus = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, char*, uint, int, void>)&OnSetTextFieldFocus;
        i.FFI_DoURIAction = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, byte*, void>)&OnUriAction;
        i.FFI_DoGoToAction = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, int, int, float*, int, void>)&OnGoToAction;
        i.FFI_GetCurrentPageIndex = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, IntPtr, int>)&OnGetCurrentPageIndex;
        i.FFI_OnFocusChange = (IntPtr)(delegate* unmanaged<FPDF_FORMFILLINFO*, IntPtr, int, void>)&OnFocusChange;
        i.xfa_disabled = 1;
        lock (PdfiumLibrary.Sync)
        {
            _handle = PdfiumNative.FPDFDOC_InitFormFillEnvironment(document.Handle, &_info->Info);
            if (_handle != IntPtr.Zero)
            {
                ApplyHighlight();
                PdfiumNative.FORM_DoDocumentOpenAction(_handle);
            }
        }
    }

    internal IntPtr Handle => _handle;

    /// <summary>True when the document has an interactive form (AcroForm fields).</summary>
    public bool HasFields
    {
        get
        {
            lock (PdfiumLibrary.Sync)
                return PdfiumNative.FPDF_GetFormType(_document.Handle) != 0;
        }
    }

    /// <summary>The page shown by the viewer (used by form actions).</summary>
    public int CurrentPageIndex { get; set; }

    /// <summary>The page of the focused field, or -1.</summary>
    public int FocusedPageIndex { get; private set; } = -1;

    /// <summary>True when a form field has the keyboard focus.</summary>
    public bool HasFocus => FocusedPageIndex >= 0;

    /// <summary>The rectangle of the focused field (page space) on <see cref="FocusedPageIndex"/>, or null.</summary>
    public PdfRect? FocusedFieldBounds
    {
        get
        {
            if (_handle == IntPtr.Zero)
                return null;
            lock (PdfiumLibrary.Sync)
            {
                if (PdfiumNative.FORM_GetFocusedAnnot(_handle, out _, out IntPtr annot) == 0 || annot == IntPtr.Zero)
                    return null;
                try
                {
                    if (PdfiumNative.FPDFAnnot_GetRect(annot, out FS_RECTF r) == 0)
                        return null;
                    return new PdfRect(Math.Min(r.Left, r.Right), Math.Min(r.Bottom, r.Top), Math.Max(r.Left, r.Right), Math.Max(r.Bottom, r.Top));
                }
                finally
                {
                    PdfiumNative.FPDFPage_CloseAnnot(annot);
                }
            }
        }
    }

    /// <summary>True when a text field has the focus (the viewer shows the on-screen keyboard on touch devices).</summary>
    public bool IsTextFieldFocused { get; private set; }

    /// <summary>Shades the fillable fields (default true).</summary>
    public bool HighlightFields
    {
        get => _highlight;
        set
        {
            if (_highlight == value)
                return;
            _highlight = value;
            lock (PdfiumLibrary.Sync)
                ApplyHighlight();
            Invalidated?.Invoke(this, new PdfFormInvalidatedEventArgs(-1, default));
        }
    }

    /// <summary>The highlight color of fields (RGB).</summary>
    public PdfColor HighlightColor { get; set; } = PdfColor.FromRgb(204, 215, 255);

    private void ApplyHighlight()
    {
        if (_handle == IntPtr.Zero)
            return;
        if (_highlight)
        {
            // A COLORREF: 0x00BBGGRR.
            uint bgr = (uint)(HighlightColor.B << 16 | HighlightColor.G << 8 | HighlightColor.R);
            PdfiumNative.FPDF_SetFormFieldHighlightColor(_handle, 0, new CULong(bgr));
            PdfiumNative.FPDF_SetFormFieldHighlightAlpha(_handle, 90);
        }
        else
        {
            PdfiumNative.FPDF_RemoveFormFieldHighlight(_handle);
        }
    }

    /// <summary>An area of a page must be repainted (a field changed). PageIndex -1: every page.</summary>
    public event EventHandler<PdfFormInvalidatedEventArgs>? Invalidated;

    /// <summary>PDFium asks for a cursor (the pointer is over a field).</summary>
    public event EventHandler<PdfFormCursor>? CursorChanged;

    /// <summary>A text field got or lost the focus.</summary>
    public event EventHandler<PdfTextFieldFocusEventArgs>? TextFieldFocusChanged;

    /// <summary>A field action asks to open a web address.</summary>
    public event EventHandler<string>? UriRequested;

    /// <summary>A field action asks to go to a place of the document.</summary>
    public event EventHandler<PdfDestination>? NavigationRequested;

    /// <summary>A named action (NextPage, PrevPage, FirstPage, LastPage, Print...).</summary>
    public event EventHandler<string>? NamedActionRequested;

    /// <summary>The value of a field changed.</summary>
    public event EventHandler? ValueChanged;

    // ---- page lifetime ----

    internal void OnPageLoaded(PdfPage page)
    {
        if (_handle == IntPtr.Zero)
            return;
        PdfiumNative.FORM_OnAfterLoadPage(page.LoadedHandle, _handle);
        PdfiumNative.FORM_DoPageAAction(page.LoadedHandle, _handle, PdfiumConstants.FPDFPAGE_AACTION_OPEN);
    }

    internal void OnPageUnloading(PdfPage page)
    {
        if (_handle == IntPtr.Zero)
            return;
        if (FocusedPageIndex == page.Index)
            PdfiumNative.FORM_ForceToKillFocus(_handle);
        PdfiumNative.FORM_DoPageAAction(page.LoadedHandle, _handle, PdfiumConstants.FPDFPAGE_AACTION_CLOSE);
        PdfiumNative.FORM_OnBeforeClosePage(page.LoadedHandle, _handle);
    }

    /// <summary>Ends the editing of the focused field (its value is committed).</summary>
    internal void CommitFocusedField()
    {
        if (_handle != IntPtr.Zero && FocusedPageIndex >= 0)
            PdfiumNative.FORM_ForceToKillFocus(_handle);
    }

    // ---- input (page space coordinates) ----

    private static int Flags(PdfKeyModifiers m, bool leftButton = false) =>
        (m.HasFlag(PdfKeyModifiers.Shift) ? PdfiumConstants.FWL_EVENTFLAG_ShiftKey : 0)
        | (m.HasFlag(PdfKeyModifiers.Control) ? PdfiumConstants.FWL_EVENTFLAG_ControlKey : 0)
        | (m.HasFlag(PdfKeyModifiers.Alt) ? PdfiumConstants.FWL_EVENTFLAG_AltKey : 0)
        | (m.HasFlag(PdfKeyModifiers.Meta) ? PdfiumConstants.FWL_EVENTFLAG_MetaKey : 0)
        | (leftButton ? PdfiumConstants.FWL_EVENTFLAG_LeftButtonDown : 0);

    /// <summary>The kind of field at a point of a page, or None.</summary>
    public PdfFormFieldType GetFieldTypeAt(PdfPage page, PdfPoint point)
    {
        if (_handle == IntPtr.Zero)
            return PdfFormFieldType.None;
        lock (PdfiumLibrary.Sync)
            return (PdfFormFieldType)Math.Max(0, PdfiumNative.FPDFPage_HasFormFieldAtPoint(_handle, page.Handle, point.X, point.Y));
    }

    public bool MouseMove(PdfPage page, PdfPoint point, PdfKeyModifiers modifiers, bool leftButton)
    {
        if (_handle == IntPtr.Zero)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_OnMouseMove(_handle, page.Handle, Flags(modifiers, leftButton), point.X, point.Y) != 0;
    }

    public bool MouseDown(PdfPage page, PdfPoint point, PdfKeyModifiers modifiers)
    {
        if (_handle == IntPtr.Zero)
            return false;
        lock (PdfiumLibrary.Sync)
        {
            IntPtr p = page.Handle;
            PdfiumNative.FORM_OnFocus(_handle, p, Flags(modifiers), point.X, point.Y);
            bool handled = PdfiumNative.FORM_OnLButtonDown(_handle, p, Flags(modifiers, true), point.X, point.Y) != 0;
            UpdateFocus();
            return handled;
        }
    }

    public bool MouseUp(PdfPage page, PdfPoint point, PdfKeyModifiers modifiers)
    {
        if (_handle == IntPtr.Zero)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_OnLButtonUp(_handle, page.Handle, Flags(modifiers), point.X, point.Y) != 0;
    }

    public bool DoubleClick(PdfPage page, PdfPoint point, PdfKeyModifiers modifiers)
    {
        if (_handle == IntPtr.Zero)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_OnLButtonDoubleClick(_handle, page.Handle, Flags(modifiers), point.X, point.Y) != 0;
    }

    /// <summary>A key went down; <paramref name="virtualKey"/> is a Windows virtual-key code (as WinForms' Keys).</summary>
    public bool KeyDown(int virtualKey, PdfKeyModifiers modifiers)
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_OnKeyDown(_handle, _document.GetPage(FocusedPageIndex).Handle, virtualKey, Flags(modifiers)) != 0;
    }

    public bool KeyUp(int virtualKey, PdfKeyModifiers modifiers)
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_OnKeyUp(_handle, _document.GetPage(FocusedPageIndex).Handle, virtualKey, Flags(modifiers)) != 0;
    }

    /// <summary>A character was typed (a UTF-16 code unit).</summary>
    public bool Char(char c, PdfKeyModifiers modifiers)
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_OnChar(_handle, _document.GetPage(FocusedPageIndex).Handle, c, Flags(modifiers)) != 0;
    }

    /// <summary>Replaces the selection of the focused text field (text input, paste).</summary>
    public void ReplaceSelection(string text)
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return;
        lock (PdfiumLibrary.Sync)
            PdfiumNative.FORM_ReplaceSelection(_handle, _document.GetPage(FocusedPageIndex).Handle, text);
    }

    /// <summary>The selected text of the focused field.</summary>
    public string GetSelectedText()
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return string.Empty;
        lock (PdfiumLibrary.Sync)
        {
            IntPtr page = _document.GetPage(FocusedPageIndex).Handle;
            return PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FORM_GetSelectedText(_handle, page, (void*)b, l));
        }
    }

    /// <summary>The text of the focused field.</summary>
    public string GetFocusedText()
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return string.Empty;
        lock (PdfiumLibrary.Sync)
        {
            IntPtr page = _document.GetPage(FocusedPageIndex).Handle;
            return PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FORM_GetFocusedText(_handle, page, (void*)b, l));
        }
    }

    public bool SelectAll()
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_SelectAllText(_handle, _document.GetPage(FocusedPageIndex).Handle) != 0;
    }

    public bool Undo()
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_Undo(_handle, _document.GetPage(FocusedPageIndex).Handle) != 0;
    }

    public bool Redo()
    {
        if (_handle == IntPtr.Zero || FocusedPageIndex < 0)
            return false;
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FORM_Redo(_handle, _document.GetPage(FocusedPageIndex).Handle) != 0;
    }

    /// <summary>Removes the focus from the focused field (committing its value).</summary>
    public void KillFocus()
    {
        if (_handle == IntPtr.Zero)
            return;
        lock (PdfiumLibrary.Sync)
            PdfiumNative.FORM_ForceToKillFocus(_handle);
        UpdateFocus();
    }

    private void UpdateFocus()
    {
        lock (PdfiumLibrary.Sync)
        {
            if (_handle != IntPtr.Zero && PdfiumNative.FORM_GetFocusedAnnot(_handle, out int pageIndex, out IntPtr annot) != 0 && annot != IntPtr.Zero)
            {
                FocusedPageIndex = pageIndex;
                PdfiumNative.FPDFPage_CloseAnnot(annot);
            }
            else
            {
                FocusedPageIndex = -1;
            }
        }
    }

    public void Dispose()
    {
        lock (PdfiumLibrary.Sync)
        {
            foreach (Timer t in _timers.Values)
                t.Dispose();
            _timers.Clear();
            if (_handle != IntPtr.Zero)
            {
                PdfiumNative.FPDFDOC_ExitFormFillEnvironment(_handle);
                _handle = IntPtr.Zero;
            }
            if (_info != null)
            {
                NativeMemory.Free(_info);
                _info = null;
            }
            if (_self.IsAllocated)
                _self.Free();
        }
    }

    // ---- callbacks (made by PDFium on the thread calling it, under the PDFium lock) ----

    private static PdfForm? From(FPDF_FORMFILLINFO* info)
    {
        IntPtr owner = ((FormFillInfoBlock*)info)->Owner;
        return owner == IntPtr.Zero ? null : GCHandle.FromIntPtr(owner).Target as PdfForm;
    }

    [UnmanagedCallersOnly]
    private static void OnInvalidate(FPDF_FORMFILLINFO* info, IntPtr page, double left, double top, double right, double bottom)
    {
        try
        {
            PdfForm? form = From(info);
            PdfPage? p = form?._document.FindLoadedPage(page);
            if (form != null && p != null)
            {
                p.InvalidateAnnotations();
                form.Invalidated?.Invoke(form, new PdfFormInvalidatedEventArgs(p.Index,
                    new PdfRect(Math.Min(left, right), Math.Min(top, bottom), Math.Max(left, right), Math.Max(top, bottom))));
            }
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnSetCursor(FPDF_FORMFILLINFO* info, int cursor)
    {
        try
        {
            PdfForm? form = From(info);
            form?.CursorChanged?.Invoke(form, (PdfFormCursor)cursor);
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    [UnmanagedCallersOnly]
    private static int OnSetTimer(FPDF_FORMFILLINFO* info, int elapse, IntPtr callback)
    {
        PdfForm? form = From(info);
        if (form == null || callback == IntPtr.Zero)
            return 0;
        int id = form._nextTimer++;
        var fn = (delegate* unmanaged<int, void>)callback;
        void Tick()
        {
            lock (PdfiumLibrary.Sync)
            {
                if (form._handle != IntPtr.Zero && form._timers.ContainsKey(id))
                    fn(id);
            }
        }
        var timer = new Timer(_ =>
        {
            try
            {
                if (form._context != null)
                    form._context.Post(_ => Tick(), null);
                else
                    Tick();
            }
            catch (Exception e)
            {
                ReportCallbackError(e);
            }
        }, null, Math.Max(10, elapse), Math.Max(10, elapse));
        form._timers[id] = timer;
        return id;
    }

    [UnmanagedCallersOnly]
    private static void OnKillTimer(FPDF_FORMFILLINFO* info, int id)
    {
        PdfForm? form = From(info);
        if (form != null && form._timers.Remove(id, out Timer? timer))
            timer.Dispose();
    }

    [UnmanagedCallersOnly]
    private static FPDF_SYSTEMTIME OnGetLocalTime(FPDF_FORMFILLINFO* info)
    {
        DateTime now = DateTime.Now;
        return new FPDF_SYSTEMTIME
        {
            Year = (ushort)now.Year, Month = (ushort)now.Month, DayOfWeek = (ushort)now.DayOfWeek, Day = (ushort)now.Day,
            Hour = (ushort)now.Hour, Minute = (ushort)now.Minute, Second = (ushort)now.Second, Milliseconds = (ushort)now.Millisecond,
        };
    }

    [UnmanagedCallersOnly]
    private static void OnChange(FPDF_FORMFILLINFO* info)
    {
        try
        {
            PdfForm? form = From(info);
            if (form == null)
                return;
            form._document.IsModified = true;
            form.ValueChanged?.Invoke(form, EventArgs.Empty);
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    [UnmanagedCallersOnly]
    private static IntPtr OnGetPage(FPDF_FORMFILLINFO* info, IntPtr document, int index)
    {
        try
        {
            PdfForm? form = From(info);
            if (form == null || index < 0 || index >= form._document.PageCount)
                return IntPtr.Zero;
            return form._document.GetPage(index).Handle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly]
    private static IntPtr OnGetCurrentPage(FPDF_FORMFILLINFO* info, IntPtr document)
    {
        try
        {
            PdfForm? form = From(info);
            if (form == null || form._document.PageCount == 0)
                return IntPtr.Zero;
            return form._document.GetPage(Math.Clamp(form.CurrentPageIndex, 0, form._document.PageCount - 1)).Handle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly]
    private static int OnGetCurrentPageIndex(FPDF_FORMFILLINFO* info, IntPtr document) => From(info)?.CurrentPageIndex ?? 0;

    [UnmanagedCallersOnly]
    private static int OnGetRotation(FPDF_FORMFILLINFO* info, IntPtr page) => 0;

    [UnmanagedCallersOnly]
    private static void OnNamedAction(FPDF_FORMFILLINFO* info, byte* name)
    {
        try
        {
            PdfForm? form = From(info);
            string? action = Marshal.PtrToStringUTF8((IntPtr)name);
            if (form != null && !string.IsNullOrEmpty(action))
                form.NamedActionRequested?.Invoke(form, action);
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnSetTextFieldFocus(FPDF_FORMFILLINFO* info, char* value, uint length, int focused)
    {
        try
        {
            PdfForm? form = From(info);
            if (form == null)
                return;
            string text = value == null ? string.Empty : new string(value, 0, (int)Math.Min(length, 1_000_000));
            form.IsTextFieldFocused = focused != 0;
            form.TextFieldFocusChanged?.Invoke(form, new PdfTextFieldFocusEventArgs(focused != 0, text));
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnUriAction(FPDF_FORMFILLINFO* info, byte* uri)
    {
        try
        {
            PdfForm? form = From(info);
            string? text = Marshal.PtrToStringUTF8((IntPtr)uri);
            if (form != null && !string.IsNullOrEmpty(text))
                form.UriRequested?.Invoke(form, text);
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnGoToAction(FPDF_FORMFILLINFO* info, int pageIndex, int zoomMode, float* position, int count)
    {
        try
        {
            PdfForm? form = From(info);
            if (form == null || pageIndex < 0)
                return;
            PdfPoint? location = null;
            // XYZ destinations (zoom mode 1): left, top, zoom.
            if (zoomMode == 1 && count >= 2 && position != null)
                location = new PdfPoint(position[0], position[1]);
            form.NavigationRequested?.Invoke(form, new PdfDestination(pageIndex, location, null));
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnFocusChange(FPDF_FORMFILLINFO* info, IntPtr annot, int pageIndex)
    {
        try
        {
            PdfForm? form = From(info);
            if (form == null)
                return;
            form.FocusedPageIndex = annot == IntPtr.Zero ? -1 : pageIndex;
        }
        catch (Exception e)
        {
            ReportCallbackError(e);
        }
    }

    private static void ReportCallbackError(Exception e) =>
        System.Diagnostics.Debug.WriteLine("PdfViewer: exception in a PDFium callback: " + e);
}
