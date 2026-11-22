// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;

namespace PdfEngine;

/// <summary>What a press and drag on the pages does.</summary>
public enum PdfTool
{
    /// <summary>Selects text, follows links, fills form fields, selects annotations (touch: scrolls).</summary>
    Select,
    /// <summary>Scrolls the pages (the hand); links and form fields still work.</summary>
    Pan,
    /// <summary>Highlights the text dragged over.</summary>
    Highlight,
    /// <summary>Underlines the text dragged over.</summary>
    Underline,
    /// <summary>Strikes out the text dragged over.</summary>
    StrikeOut,
    /// <summary>Draws freehand (ink).</summary>
    Ink,
    /// <summary>Types text where the page is clicked.</summary>
    Text,
    /// <summary>Adds a sticky note (comment) where the page is clicked.</summary>
    Note,
    /// <summary>Puts the current stamp where the page is clicked.</summary>
    Stamp,
    /// <summary>Puts the signature where the page is clicked (or in the rectangle dragged).</summary>
    Signature,
    /// <summary>Marks areas to redact (applied by <see cref="PdfViewController.ApplyRedactions"/>).</summary>
    Redact,
}

/// <summary>The cursor the view wants.</summary>
public enum PdfCursor
{
    Arrow, IBeam, Hand, Grab, Grabbing, Cross, SizeNWSE, SizeNESW,
}

public enum PdfPointerButton
{
    Left, Right, Middle,
}

public enum PdfPointerKind
{
    Mouse, Touch, Pen,
}

public enum PdfOverlayKind
{
    /// <summary>A filled rectangle (selection, search results, redaction marks).</summary>
    Fill,
    /// <summary>A rectangle outline.</summary>
    Stroke,
    /// <summary>A line through points (ink being drawn).</summary>
    Polyline,
}

/// <summary>Something the host draws over the pages (view units).</summary>
public readonly record struct PdfOverlay(PdfOverlayKind Kind, ViewRect Rect, PdfColor Color, double Width = 1, IReadOnlyList<ViewPoint>? Points = null, bool Dashed = false);

/// <summary>Arguments of <see cref="PdfViewController.LinkClicked"/>.</summary>
public sealed class PdfLinkClickedEventArgs(string uri) : EventArgs
{
    /// <summary>The web address (or file) the link opens.</summary>
    public string Uri { get; } = uri;

    /// <summary>Set by a handler that opened it (or refused to).</summary>
    public bool Handled { get; set; }
}

public sealed partial class PdfViewController
{
    private enum DragKind { None, Pan, SelectText, Form, Ink, Rect, MaybeLink, MaybeAnnotation, Click }

    private PdfTool _tool;
    private DragKind _drag;
    private ViewPoint _downPoint, _lastPoint;
    private int _downPage = -1;
    private PdfPoint _downPagePoint;
    private bool _moved;
    private PdfLink? _downLink;
    private PdfPointerKind _pointerKind;
    private PdfCursor _cursor;
    private PdfFormCursor? _formCursor;
    private (int Page, int Char)? _selAnchor, _selFocus;
    private readonly Dictionary<int, IReadOnlyList<PdfRect>> _selectionRects = new();
    private List<PdfPoint>? _stroke;
    private int _strokePage = -1;
    private PdfAnnotation? _selectedAnnotation;
    private PdfAnnotation? _hoverAnnotation;

    /// <summary>The tool of the pointer.</summary>
    public PdfTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value)
                return;
            _tool = value;
            ResetInteraction();
            if (value is PdfTool.Highlight or PdfTool.Underline or PdfTool.StrikeOut && HasSelection)
            {
                // A selection made before choosing a markup tool is marked at once.
                ApplyMarkupToSelection((PdfMarkupKind)(value switch
                {
                    PdfTool.Underline => PdfMarkupKind.Underline,
                    PdfTool.StrikeOut => PdfMarkupKind.StrikeOut,
                    _ => PdfMarkupKind.Highlight,
                }));
            }
            SelectedAnnotation = null;
            UpdateCursor(null);
            SyncModeWithTool();
            ToolChanged?.Invoke(this, EventArgs.Empty);
            RequestInvalidate();
        }
    }

    public event EventHandler? ToolChanged;
    public event EventHandler? SelectionChanged;
    public event EventHandler? CursorChanged;
    /// <summary>The annotation under the pointer changed (the host shows its text in a tooltip).</summary>
    public event EventHandler? HoverAnnotationChanged;
    /// <summary>A link to a web address or a file was clicked. When no handler sets Handled, nothing happens.</summary>
    public event EventHandler<PdfLinkClickedEventArgs>? LinkClicked;
    /// <summary>A text field of the form got or lost the focus (the host shows the on-screen keyboard).</summary>
    public event EventHandler<PdfTextFieldFocusEventArgs>? TextFieldFocusChanged;
    /// <summary>A named action of the document (Print, ...) that the viewer does not do itself.</summary>
    public event EventHandler<string>? NamedActionRequested;

    /// <summary>The cursor for the pointer's position.</summary>
    public PdfCursor Cursor => _cursor;

    /// <summary>The annotation under the pointer (with a text), or null.</summary>
    public PdfAnnotation? HoverAnnotation => _hoverAnnotation;

    private void ResetInteraction()
    {
        _drag = DragKind.None;
        _stroke = null;
        _strokePage = -1;
        _dragRect = null;
        _downLink = null;
    }

    // ---- pointer ----

    /// <summary>A button went down (view units). <paramref name="clickCount"/>: 2 for a double click, 3 for a triple click.</summary>
    public void PointerDown(ViewPoint point, PdfPointerButton button, PdfKeyModifiers modifiers, int clickCount = 1, PdfPointerKind kind = PdfPointerKind.Mouse)
    {
        if (_document == null)
            return;
        _pointerKind = kind;
        _downPoint = _lastPoint = point;
        _moved = false;
        _downLink = null;
        if (button == PdfPointerButton.Middle)
        {
            _drag = DragKind.Pan;
            UpdateCursor(null);
            return;
        }
        if (button != PdfPointerButton.Left)
            return;
        (int Page, PdfPoint Point)? hit = HitTestPage(point);
        _downPage = hit?.Page ?? -1;
        _downPagePoint = hit?.Point ?? default;
        PdfPage? page = hit is { } h ? _document.GetPage(h.Page) : null;

        bool viewing = _tool is PdfTool.Select or PdfTool.Pan;
        if (viewing && page != null)
        {
            // Form fields first: they are on top of everything.
            if (_document.Form.GetFieldTypeAt(page, hit!.Value.Point) != PdfFormFieldType.None)
            {
                SelectedAnnotation = null;
                ClearSelection();
                if (clickCount >= 2)
                    _document.Form.DoubleClick(page, hit.Value.Point, modifiers);
                else
                    _document.Form.MouseDown(page, hit.Value.Point, modifiers);
                _drag = DragKind.Form;
                return;
            }
        }
        if (_document.Form.HasFocus)
            _document.Form.KillFocus();

        switch (_tool)
        {
            case PdfTool.Select:
            case PdfTool.Pan:
                if (page != null && page.GetLinkAt(hit!.Value.Point) is PdfLink link && !modifiers.HasFlag(PdfKeyModifiers.Shift))
                {
                    _downLink = link;
                    _drag = DragKind.MaybeLink;
                    return;
                }
                if (_tool == PdfTool.Pan || kind == PdfPointerKind.Touch)
                {
                    _drag = DragKind.Pan;
                    UpdateCursor(null);
                    return;
                }
                if (page != null && page.GetAnnotationAt(hit!.Value.Point) is PdfAnnotation annotation)
                {
                    ClearSelection();
                    SelectedAnnotation = annotation;
                    if (clickCount >= 2)
                        AnnotationActivated?.Invoke(this, annotation);
                    _drag = DragKind.MaybeAnnotation;
                    return;
                }
                SelectedAnnotation = null;
                BeginTextSelection(hit, modifiers, clickCount);
                return;
            case PdfTool.Highlight:
            case PdfTool.Underline:
            case PdfTool.StrikeOut:
                BeginTextSelection(hit, modifiers, clickCount);
                return;
            case PdfTool.Ink:
                if (page != null)
                {
                    _stroke = new List<PdfPoint> { hit!.Value.Point };
                    _strokePage = hit.Value.Page;
                    _drag = DragKind.Ink;
                }
                return;
            case PdfTool.Redact:
            case PdfTool.Signature:
                if (page != null)
                {
                    _drag = DragKind.Rect;
                    _dragRect = null;
                }
                return;
            case PdfTool.Text:
            case PdfTool.Note:
            case PdfTool.Stamp:
                if (page != null)
                    _drag = DragKind.Click;
                return;
        }
    }

    /// <summary>The pointer moved (view units); <paramref name="leftButton"/> is true while the left button is down.</summary>
    public void PointerMove(ViewPoint point, PdfKeyModifiers modifiers, bool leftButton = false, PdfPointerKind kind = PdfPointerKind.Mouse)
    {
        if (_document == null)
            return;
        ViewPoint last = _lastPoint;
        _lastPoint = point;
        if (_drag != DragKind.None && point.DistanceTo(_downPoint) > (_pointerKind == PdfPointerKind.Touch ? 8 : 3) * UnitsPerInch / 96)
            _moved = true;
        switch (_drag)
        {
            case DragKind.None:
                Hover(point, modifiers);
                return;
            case DragKind.Pan:
                ScrollBy(last.X - point.X, last.Y - point.Y);
                return;
            case DragKind.Form:
                if (_downPage >= 0)
                    _document.Form.MouseMove(_document.GetPage(_downPage), ViewToPage(_downPage, point), modifiers, leftButton);
                return;
            case DragKind.SelectText:
                AutoScroll(point);
                ExtendTextSelection(point);
                return;
            case DragKind.Ink:
                if (_stroke != null)
                {
                    _stroke.Add(ViewToPage(_strokePage, point));
                    RequestInvalidate();
                }
                return;
            case DragKind.Rect:
                if (_moved && _downPage >= 0)
                {
                    _dragRect = PdfRect.FromPoints(_downPagePoint, ViewToPage(_downPage, point));
                    RequestInvalidate();
                }
                return;
            case DragKind.MaybeLink:
                if (_moved)
                {
                    _drag = _tool == PdfTool.Pan || _pointerKind == PdfPointerKind.Touch ? DragKind.Pan : DragKind.SelectText;
                    if (_drag == DragKind.SelectText)
                        BeginTextSelection(_downPage >= 0 ? (_downPage, _downPagePoint) : null, PdfKeyModifiers.None, 1);
                }
                return;
        }
    }

    /// <summary>A button went up (view units).</summary>
    public void PointerUp(ViewPoint point, PdfPointerButton button, PdfKeyModifiers modifiers, PdfPointerKind kind = PdfPointerKind.Mouse)
    {
        if (_document == null)
            return;
        DragKind drag = _drag;
        _drag = DragKind.None;
        try
        {
            switch (drag)
            {
                case DragKind.Form:
                    if (_downPage >= 0)
                        _document.Form.MouseUp(_document.GetPage(_downPage), ViewToPage(_downPage, point), modifiers);
                    break;
                case DragKind.MaybeLink:
                    if (!_moved && _downLink != null)
                        FollowLink(_downLink);
                    break;
                case DragKind.SelectText:
                    if (_tool is PdfTool.Highlight or PdfTool.Underline or PdfTool.StrikeOut && HasSelection)
                    {
                        ApplyMarkupToSelection(_tool switch
                        {
                            PdfTool.Underline => PdfMarkupKind.Underline,
                            PdfTool.StrikeOut => PdfMarkupKind.StrikeOut,
                            _ => PdfMarkupKind.Highlight,
                        });
                    }
                    break;
                case DragKind.Ink:
                    if (_stroke != null && _strokePage >= 0)
                    {
                        var points = SimplifyStroke(_stroke);
                        int page = _strokePage;
                        PdfColor color = InkColor;
                        double width = InkWidth;
                        Do(page, "Drawing", p => p.AddInk([points], color, width));
                    }
                    break;
                case DragKind.Rect:
                    FinishRect();
                    break;
                case DragKind.Click:
                    if (!_moved && _downPage >= 0)
                        Click(_downPage, _downPagePoint);
                    break;
            }
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
        finally
        {
            _stroke = null;
            _strokePage = -1;
            _dragRect = null;
            UpdateCursor(null);
            RequestInvalidate();
        }
    }

    /// <summary>The pointer left the view.</summary>
    public void PointerLeave()
    {
        if (_hoverAnnotation != null)
        {
            _hoverAnnotation = null;
            HoverAnnotationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The wheel turned: <paramref name="deltaY"/> in notches (positive: away from the user, scrolls up).</summary>
    public void Wheel(ViewPoint point, double deltaX, double deltaY, PdfKeyModifiers modifiers)
    {
        if (_document == null)
            return;
        if (modifiers.HasFlag(PdfKeyModifiers.Control))
        {
            ZoomBy(Math.Pow(1.15, deltaY), point);
            return;
        }
        if (modifiers.HasFlag(PdfKeyModifiers.Shift) && deltaX == 0)
            (deltaX, deltaY) = (deltaY, 0);
        ScrollBy(-deltaX * LineSize * 1.5, -deltaY * LineSize * 1.5);
    }

    private void Hover(ViewPoint point, PdfKeyModifiers modifiers)
    {
        (int Page, PdfPoint Point)? hit = HitTestPage(point);
        PdfAnnotation? hover = null;
        if (hit is { } h)
        {
            PdfPage page = _document!.GetPage(h.Page);
            if (_tool is PdfTool.Select or PdfTool.Pan)
            {
                _formCursor = null;
                if (_document.Form.GetFieldTypeAt(page, h.Point) != PdfFormFieldType.None)
                {
                    _formCursor = PdfFormCursor.Arrow;
                    _document.Form.MouseMove(page, h.Point, modifiers, false);
                }
                hover = page.GetAnnotationAt(h.Point);
                if (hover != null && string.IsNullOrEmpty(hover.Contents))
                    hover = null;
            }
        }
        if (!SameAnnotation(hover, _hoverAnnotation))
        {
            _hoverAnnotation = hover;
            HoverAnnotationChanged?.Invoke(this, EventArgs.Empty);
        }
        UpdateCursor(hit);
    }

    private void UpdateCursor((int Page, PdfPoint Point)? hit)
    {
        PdfCursor cursor = PdfCursor.Arrow;
        if (_drag == DragKind.Pan)
            cursor = PdfCursor.Grabbing;
        else if (_drag == DragKind.SelectText)
            cursor = PdfCursor.IBeam;
        else if (hit is { } h && _document != null)
        {
            PdfPage page = _document.GetPage(h.Page);
            switch (_tool)
            {
                case PdfTool.Select:
                case PdfTool.Pan:
                    if (_formCursor is PdfFormCursor fc)
                        cursor = fc switch
                        {
                            PdfFormCursor.IBeam or PdfFormCursor.IBeamHorizontal => PdfCursor.IBeam,
                            PdfFormCursor.Hand => PdfCursor.Hand,
                            PdfFormCursor.SizeNESW => PdfCursor.SizeNESW,
                            PdfFormCursor.SizeNWSE => PdfCursor.SizeNWSE,
                            _ => PdfCursor.Hand,
                        };
                    else if (page.GetLinkAt(h.Point) != null)
                        cursor = PdfCursor.Hand;
                    else if (_tool == PdfTool.Pan)
                        cursor = PdfCursor.Grab;
                    else if (page.GetAnnotationAt(h.Point) != null)
                        cursor = PdfCursor.Arrow;
                    else if (IsOverText(page, h.Point))
                        cursor = PdfCursor.IBeam;
                    break;
                case PdfTool.Highlight:
                case PdfTool.Underline:
                case PdfTool.StrikeOut:
                    cursor = PdfCursor.IBeam;
                    break;
                default:
                    cursor = PdfCursor.Cross;
                    break;
            }
        }
        else if (_tool == PdfTool.Pan)
        {
            cursor = PdfCursor.Grab;
        }
        if (cursor != _cursor)
        {
            _cursor = cursor;
            CursorChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static bool IsOverText(PdfPage page, PdfPoint point)
    {
        IReadOnlyList<PdfRect> boxes = page.GetCharBoxes();
        foreach (PdfRect b in boxes)
        {
            if (!b.IsEmpty && b.Inflate(1).Contains(point))
                return true;
        }
        return false;
    }

    private void AutoScroll(ViewPoint point)
    {
        double edge = 16 * UnitsPerInch / 96;
        double dy = point.Y < edge ? point.Y - edge : point.Y > _viewport.Height - edge ? point.Y - _viewport.Height + edge : 0;
        double dx = point.X < edge ? point.X - edge : point.X > _viewport.Width - edge ? point.X - _viewport.Width + edge : 0;
        if (dx != 0 || dy != 0)
            ScrollBy(dx / 2, dy / 2);
    }

    private void FollowLink(PdfLink link)
    {
        if (link.Destination != null)
        {
            GoTo(link.Destination);
            return;
        }
        string? target = link.Uri ?? link.FilePath;
        if (!string.IsNullOrEmpty(target))
            LinkClicked?.Invoke(this, new PdfLinkClickedEventArgs(target));
    }

    private void OnFormCursor(object? sender, PdfFormCursor cursor) => OnUiThread(() =>
    {
        _formCursor = cursor;
        UpdateCursor(HitTestPage(_lastPoint));
    });

    private void OnTextFieldFocus(object? sender, PdfTextFieldFocusEventArgs e) => OnUiThread(() =>
    {
        TextFieldFocusChanged?.Invoke(this, e);
        // The host may show the on-screen keyboard now; the viewport then shrinks and the field is shown again.
        if (e.Focused)
            ShowFocusedField();
    });

    /// <summary>Scrolls the focused form field into view (above an on-screen keyboard that shrank the viewport).</summary>
    public void ShowFocusedField()
    {
        if (_document == null || !_document.Form.HasFocus)
            return;
        int page = _document.Form.FocusedPageIndex;
        if (page >= 0 && _document.Form.FocusedFieldBounds is PdfRect bounds)
            EnsureVisible(page, bounds);
    }

    private void OnFormUri(object? sender, string uri) =>
        OnUiThread(() => LinkClicked?.Invoke(this, new PdfLinkClickedEventArgs(uri)));

    private void OnFormNavigation(object? sender, PdfDestination destination) => OnUiThread(() => GoTo(destination));

    private void OnFormNamedAction(object? sender, string action) => OnUiThread(() =>
    {
        switch (action)
        {
            case "NextPage": NextPage(); break;
            case "PrevPage": PreviousPage(); break;
            case "FirstPage": FirstPage(); break;
            case "LastPage": LastPage(); break;
            default: NamedActionRequested?.Invoke(this, action); break;
        }
    });

    // ---- keyboard ----

    // Windows virtual-key codes (WinForms Keys; WPF KeyInterop.VirtualKeyFromKey).
    // The character KeyDown typed for Backspace or Enter: the same character sent next by the host is skipped.
    private char _typedFromKey;
    private long _typedFromKeyTime;

    private const int VK_BACK = 0x08, VK_ESCAPE = 0x1B, VK_RETURN = 0x0D, VK_SPACE = 0x20, VK_PRIOR = 0x21,
        VK_NEXT = 0x22, VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28,
        VK_DELETE = 0x2E, VK_0 = 0x30, VK_A = 0x41, VK_Y = 0x59, VK_Z = 0x5A, VK_ADD = 0x6B, VK_SUBTRACT = 0x6D,
        VK_OEM_PLUS = 0xBB, VK_OEM_MINUS = 0xBD;

    /// <summary>
    /// A key went down (a Windows virtual-key code). Returns true when the view used it. Clipboard keys (Ctrl+C,
    /// Ctrl+X, Ctrl+V) are left to the host: it calls <see cref="Copy"/>, <see cref="Cut"/> and <see cref="Paste"/>.
    /// </summary>
    public bool KeyDown(int virtualKey, PdfKeyModifiers modifiers)
    {
        if (_document == null)
            return false;
        bool ctrl = modifiers.HasFlag(PdfKeyModifiers.Control) || modifiers.HasFlag(PdfKeyModifiers.Meta);
        _typedFromKey = '\0';
        if (_document.Form.HasFocus)
        {
            if (virtualKey == VK_ESCAPE)
            {
                _document.Form.KillFocus();
                return true;
            }
            if (ctrl && virtualKey == VK_Z)
                _document.Form.Undo();
            else if (ctrl && virtualKey == VK_Y)
                _document.Form.Redo();
            else if (ctrl && virtualKey == VK_A)
                _document.Form.SelectAll();
            else if (!ctrl && virtualKey is VK_BACK or VK_RETURN)
            {
                // PDFium edits text fields with Backspace and Enter as characters (OnChar), not as keys: they are
                // typed here, for hosts that raise no character for them (WPF). The character a host sends next
                // (WinForms' KeyPress) is then skipped, so nothing is deleted or inserted twice.
                char c = virtualKey == VK_BACK ? '\b' : '\r';
                _document.Form.KeyDown(virtualKey, modifiers);
                _document.Form.Char(c, modifiers);
                _typedFromKey = c;
                _typedFromKeyTime = Environment.TickCount64;
            }
            else
                _document.Form.KeyDown(virtualKey, modifiers);
            // Every key goes to the focused field (arrows move its caret, not the view; Tab moves to the next field).
            return true;
        }
        switch (virtualKey)
        {
            case VK_ESCAPE:
                if (_drag != DragKind.None)
                {
                    ResetInteraction();
                    RequestInvalidate();
                    return true;
                }
                if (HasSelection || _selectedAnnotation != null)
                {
                    ClearSelection();
                    SelectedAnnotation = null;
                    return true;
                }
                if (_tool != PdfTool.Select)
                {
                    Tool = PdfTool.Select;
                    return true;
                }
                return false;
            case VK_DELETE:
            case VK_BACK:
                if (_selectedAnnotation != null && AllowAnnotationDeletion)
                {
                    DeleteSelectedAnnotation();
                    return true;
                }
                return false;
            case VK_PRIOR:
                ScrollBy(0, -_viewport.Height * 0.9);
                return true;
            case VK_NEXT:
            case VK_SPACE when !modifiers.HasFlag(PdfKeyModifiers.Shift):
                ScrollBy(0, _viewport.Height * 0.9);
                return true;
            case VK_SPACE:
                ScrollBy(0, -_viewport.Height * 0.9);
                return true;
            case VK_HOME:
                if (ctrl || !IsContinuous)
                    FirstPage();
                else
                    SetScroll(_scrollX, 0);
                return true;
            case VK_END:
                if (ctrl || !IsContinuous)
                    LastPage();
                else
                    SetScroll(_scrollX, double.MaxValue);
                return true;
            case VK_UP:
                ScrollBy(0, -LineSize);
                return true;
            case VK_DOWN:
                ScrollBy(0, LineSize);
                return true;
            case VK_LEFT:
                if (_extentWidth <= _viewport.Width + 1 || ctrl)
                    PreviousPage();
                else
                    ScrollBy(-LineSize, 0);
                return true;
            case VK_RIGHT:
                if (_extentWidth <= _viewport.Width + 1 || ctrl)
                    NextPage();
                else
                    ScrollBy(LineSize, 0);
                return true;
            case VK_ADD:
            case VK_OEM_PLUS:
                if (!ctrl)
                    return false;
                ZoomIn();
                return true;
            case VK_SUBTRACT:
            case VK_OEM_MINUS:
                if (!ctrl)
                    return false;
                ZoomOut();
                return true;
            case VK_0:
                if (!ctrl)
                    return false;
                ZoomMode = PdfZoomMode.FitPage;
                return true;
            case VK_A:
                if (!ctrl)
                    return false;
                SelectAll();
                return true;
            case VK_Z:
                if (!ctrl)
                    return false;
                if (modifiers.HasFlag(PdfKeyModifiers.Shift))
                    Redo();
                else
                    Undo();
                return true;
            case VK_Y:
                if (!ctrl)
                    return false;
                Redo();
                return true;
        }
        return false;
    }

    public bool KeyUp(int virtualKey, PdfKeyModifiers modifiers) =>
        _document != null && _document.Form.HasFocus && _document.Form.KeyUp(virtualKey, modifiers);

    /// <summary>A character was typed (text input). Returns true when a form field took it.</summary>
    public bool Char(char c, PdfKeyModifiers modifiers)
    {
        if (_document == null || !_document.Form.HasFocus)
            return false;
        if (c < 0x20 && c != '\r' && c != '\t' && c != '\b')
            return true;
        char typed = _typedFromKey;
        _typedFromKey = '\0';
        // Only the character of the same key press (it follows at once): a later one is typed.
        if (c == typed && Environment.TickCount64 - _typedFromKeyTime < 500)
            return true;
        return _document.Form.Char(c, modifiers);
    }

    /// <summary>Text from an input method or the on-screen keyboard: replaces the selection of the focused field.</summary>
    public bool InputText(string text)
    {
        if (_document == null || !_document.Form.HasFocus)
            return false;
        _typedFromKey = '\0';
        _document.Form.ReplaceSelection(text);
        return true;
    }

    /// <summary>True when a form field has the keyboard focus (keys and characters go to it).</summary>
    public bool IsFormFieldFocused => _document?.Form.HasFocus == true;

    /// <summary>True when a text field has the focus.</summary>
    public bool IsTextFieldFocused => _document?.Form.HasFocus == true && _document.Form.IsTextFieldFocused;

    // ---- clipboard ----

    /// <summary>The text to copy: the selection of the focused form field, or the selected page text.</summary>
    public string Copy()
    {
        if (_document == null)
            return string.Empty;
        if (_document.Form.HasFocus)
            return _document.Form.GetSelectedText();
        return SelectedText;
    }

    /// <summary>Copies and removes the selection of the focused form field.</summary>
    public string Cut()
    {
        if (_document == null || !_document.Form.HasFocus)
            return Copy();
        string text = _document.Form.GetSelectedText();
        if (text.Length > 0)
            _document.Form.ReplaceSelection(string.Empty);
        return text;
    }

    /// <summary>Pastes text into the focused form field.</summary>
    public bool Paste(string text) => InputText(text);

    // ---- text selection ----

    public bool HasSelection => _selAnchor is { } a && _selFocus is { } f && a != f;

    /// <summary>The selected text (pages separated by a line break).</summary>
    public string SelectedText
    {
        get
        {
            if (!HasSelection || _document == null)
                return string.Empty;
            var sb = new StringBuilder();
            foreach ((int page, int start, int count) in SelectionRanges())
            {
                if (sb.Length > 0)
                    sb.AppendLine();
                sb.Append(_document.GetPage(page).GetText(start, count));
            }
            return sb.ToString();
        }
    }

    /// <summary>Selects the text of the whole document.</summary>
    public void SelectAll()
    {
        if (_document == null || PageCount == 0)
            return;
        _selAnchor = (0, 0);
        _selFocus = (PageCount - 1, _document.GetPage(PageCount - 1).CharCount);
        _selectionRects.Clear();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        RequestInvalidate();
    }

    public void ClearSelection()
    {
        if (_selAnchor == null && _selFocus == null)
            return;
        _selAnchor = _selFocus = null;
        _selectionRects.Clear();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        RequestInvalidate();
    }

    /// <summary>The areas of the selected text on a page (page space).</summary>
    public IReadOnlyList<PdfRect> GetSelectionBounds(int pageIndex)
    {
        if (!HasSelection || _document == null)
            return [];
        if (_selectionRects.TryGetValue(pageIndex, out IReadOnlyList<PdfRect>? rects))
            return rects;
        rects = [];
        foreach ((int page, int start, int count) in SelectionRanges())
        {
            if (page == pageIndex)
                rects = _document.GetPage(page).GetTextRects(start, count);
        }
        _selectionRects[pageIndex] = rects;
        return rects;
    }

    private IEnumerable<(int Page, int Start, int Count)> SelectionRanges()
    {
        if (_selAnchor is not { } a || _selFocus is not { } f || _document == null)
            yield break;
        ((int Page, int Char) from, (int Page, int Char) to) = a.Page < f.Page || (a.Page == f.Page && a.Char <= f.Char) ? (a, f) : (f, a);
        for (int p = from.Page; p <= to.Page; p++)
        {
            int start = p == from.Page ? from.Char : 0;
            int end = p == to.Page ? to.Char : _document.GetPage(p).CharCount;
            if (end > start)
                yield return (p, start, end - start);
        }
    }

    private void BeginTextSelection((int Page, PdfPoint Point)? hit, PdfKeyModifiers modifiers, int clickCount)
    {
        if (hit is not { } h || _document == null)
        {
            ClearSelection();
            return;
        }
        PdfPage page = _document.GetPage(h.Page);
        int index = page.GetNearestCharIndex(h.Point);
        if (index < 0)
        {
            ClearSelection();
            _drag = DragKind.SelectText;
            return;
        }
        if (clickCount == 2 || clickCount >= 3)
        {
            (int start, int count) = clickCount == 2 ? page.GetWordAt(index) : page.GetLineAt(index);
            _selAnchor = (h.Page, start);
            _selFocus = (h.Page, start + count);
        }
        else if (modifiers.HasFlag(PdfKeyModifiers.Shift) && _selAnchor != null)
        {
            _selFocus = (h.Page, CaretIndex(page, index, h.Point));
        }
        else
        {
            int caret = CaretIndex(page, index, h.Point);
            _selAnchor = _selFocus = (h.Page, caret);
        }
        _selectionRects.Clear();
        _drag = DragKind.SelectText;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        RequestInvalidate();
    }

    /// <summary>The caret position at a point: before the character, or after it when the point is on its right half.</summary>
    private static int CaretIndex(PdfPage page, int index, PdfPoint point)
    {
        IReadOnlyList<PdfRect> boxes = page.GetCharBoxes();
        if (index >= 0 && index < boxes.Count && !boxes[index].IsEmpty && point.X > (boxes[index].Left + boxes[index].Right) / 2)
            return index + 1;
        return index;
    }

    private void ExtendTextSelection(ViewPoint point)
    {
        if (_selAnchor == null || _document == null)
        {
            // The press was not on text: start on the first text reached.
            (int Page, PdfPoint Point)? start = HitTestPage(point);
            if (start is { } s && _document != null)
            {
                int i = _document.GetPage(s.Page).GetNearestCharIndex(s.Point);
                if (i >= 0)
                    _selAnchor = _selFocus = (s.Page, i);
            }
            return;
        }
        (int Page, PdfPoint Point)? hit = HitTestPage(point, nearest: true);
        if (hit is not { } h)
            return;
        PdfPage page = _document.GetPage(h.Page);
        int index = page.GetNearestCharIndex(h.Point);
        if (index < 0)
            return;
        var focus = (h.Page, CaretIndex(page, index, h.Point));
        if (focus != _selFocus)
        {
            _selFocus = focus;
            _selectionRects.Clear();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            RequestInvalidate();
        }
    }

    // ---- overlays ----

    /// <summary>Colors of the overlays.</summary>
    public PdfColor SelectionColor { get; set; } = PdfColor.FromArgb(90, 0, 120, 215);
    public PdfColor SearchResultColor { get; set; } = PdfColor.FromArgb(110, 255, 210, 0);
    public PdfColor CurrentSearchResultColor { get; set; } = PdfColor.FromArgb(150, 255, 120, 0);

    /// <summary>What to draw over the pages (selection, search results, redaction marks, ink being drawn...).</summary>
    public IReadOnlyList<PdfOverlay> GetOverlays()
    {
        var list = new List<PdfOverlay>();
        if (_document == null)
            return list;
        var visible = new HashSet<int>(GetVisiblePages());
        // Search results.
        for (int i = 0; i < _searchResults.Count; i++)
        {
            PdfSearchResult r = _searchResults[i];
            if (!visible.Contains(r.PageIndex))
                continue;
            foreach (PdfRect b in r.Bounds)
                list.Add(new PdfOverlay(PdfOverlayKind.Fill, PageToView(r.PageIndex, b), i == _searchIndex ? CurrentSearchResultColor : SearchResultColor));
        }
        // Text selection.
        if (HasSelection)
        {
            foreach (int page in visible)
            {
                foreach (PdfRect b in GetSelectionBounds(page))
                    list.Add(new PdfOverlay(PdfOverlayKind.Fill, PageToView(page, b), SelectionColor));
            }
        }
        // Redaction marks.
        foreach ((int page, PdfRect area) in _pendingRedactions)
        {
            if (!visible.Contains(page))
                continue;
            ViewRect r = PageToView(page, area);
            list.Add(new PdfOverlay(PdfOverlayKind.Fill, r, PdfColor.FromArgb(110, 0, 0, 0)));
            list.Add(new PdfOverlay(PdfOverlayKind.Stroke, r, PdfColor.FromRgb(220, 38, 38), 1.5));
        }
        // The selected annotation.
        if (_selectedAnnotation is { } a && visible.Contains(a.PageIndex))
            list.Add(new PdfOverlay(PdfOverlayKind.Stroke, PageToView(a.PageIndex, a.Bounds).Inflate(3), PdfColor.FromRgb(0, 120, 215), 1.5, Dashed: true));
        // Ink being drawn.
        if (_stroke is { Count: > 0 } stroke && _strokePage >= 0)
        {
            var points = new List<ViewPoint>(stroke.Count);
            foreach (PdfPoint p in stroke)
                points.Add(PageToView(_strokePage, p));
            list.Add(new PdfOverlay(PdfOverlayKind.Polyline, default, InkColor, InkWidth * UnitsPerPoint, points));
        }
        // A rectangle being dragged.
        if (_dragRect is PdfRect dr && _downPage >= 0)
        {
            ViewRect r = PageToView(_downPage, dr);
            if (_tool == PdfTool.Redact)
                list.Add(new PdfOverlay(PdfOverlayKind.Fill, r, PdfColor.FromArgb(70, 0, 0, 0)));
            list.Add(new PdfOverlay(PdfOverlayKind.Stroke, r, _tool == PdfTool.Redact ? PdfColor.FromRgb(220, 38, 38) : PdfColor.FromRgb(0, 120, 215), 1, Dashed: true));
        }
        return list;
    }

    private static List<PdfPoint> SimplifyStroke(List<PdfPoint> points)
    {
        // Drops points closer than a quarter point to the previous one.
        var result = new List<PdfPoint>(points.Count);
        foreach (PdfPoint p in points)
        {
            if (result.Count == 0 || Math.Abs(p.X - result[^1].X) + Math.Abs(p.Y - result[^1].Y) > 0.25)
                result.Add(p);
        }
        if (result.Count == 1)
            result.Add(result[0]);
        return result;
    }
}
