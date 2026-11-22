// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace PdfEngine;

/// <summary>A signature to place: strokes drawn on a pad, or a typed name.</summary>
public sealed class PdfSignature
{
    private PdfSignature(IReadOnlyList<IReadOnlyList<PdfPoint>>? strokes, string? name, double aspectRatio)
    {
        Strokes = strokes;
        Name = name;
        AspectRatio = aspectRatio;
    }

    /// <summary>The strokes, in a unit box (x right, y down, 0 to 1), or null for a typed signature.</summary>
    public IReadOnlyList<IReadOnlyList<PdfPoint>>? Strokes { get; }

    /// <summary>The typed name, or null for a drawn signature.</summary>
    public string? Name { get; }

    /// <summary>Width / height of the signature's box.</summary>
    public double AspectRatio { get; }

    /// <summary>A drawn signature: strokes in any coordinates (y down), normalized to their bounding box.</summary>
    public static PdfSignature FromStrokes(IReadOnlyList<IReadOnlyList<PdfPoint>> strokes)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var s in strokes)
        {
            foreach (PdfPoint p in s)
            {
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
        }
        if (minX > maxX)
            throw new ArgumentException("The signature has no stroke.", nameof(strokes));
        double w = Math.Max(1e-3, maxX - minX), h = Math.Max(1e-3, maxY - minY);
        var unit = new List<IReadOnlyList<PdfPoint>>();
        foreach (var s in strokes)
        {
            var list = new List<PdfPoint>(s.Count);
            foreach (PdfPoint p in s)
                list.Add(new PdfPoint((p.X - minX) / w, (p.Y - minY) / h));
            unit.Add(list);
        }
        return new PdfSignature(unit, null, Math.Clamp(w / h, 0.2, 12));
    }

    /// <summary>A typed signature (the name in an italic font).</summary>
    public static PdfSignature FromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("No name.", nameof(name));
        return new PdfSignature(null, name.Trim(), Math.Clamp(name.Trim().Length * 0.55 + 0.6, 2, 10));
    }
}

/// <summary>What text the host asks for (<see cref="PdfViewController.TextInputRequested"/>).</summary>
public enum PdfTextInputKind
{
    /// <summary>Text typed on the page (the Text tool).</summary>
    PageText,
    /// <summary>The text of a new sticky note (the Note tool).</summary>
    Note,
}

/// <summary>
/// The view asks the host for text: the host shows an editor at <see cref="Bounds"/> (or a dialog) and calls
/// <see cref="PdfViewController.CompleteTextInput"/> with the text, or with null when canceled.
/// </summary>
public sealed class PdfTextInputRequest(PdfTextInputKind kind, int pageIndex, PdfPoint point, ViewRect bounds, double fontSize) : EventArgs
{
    public PdfTextInputKind Kind { get; } = kind;
    public int PageIndex { get; } = pageIndex;
    /// <summary>Where the text goes (page space): the top-left corner of the text, or of the note.</summary>
    public PdfPoint Point { get; } = point;
    /// <summary>Where the editor is shown (view units).</summary>
    public ViewRect Bounds { get; } = bounds;
    /// <summary>The font size in view units at the current zoom (for an editor that looks like the result).</summary>
    public double FontSize { get; } = fontSize;
}

/// <summary>A result of a search.</summary>
public sealed record PdfSearchResult(int PageIndex, int Start, int Count, IReadOnlyList<PdfRect> Bounds);

public sealed partial class PdfViewController
{
    private sealed class EditAction(int page, string description, Func<PdfPage, string> apply)
    {
        public int Page { get; } = page;
        public string Description { get; } = description;
        public Func<PdfPage, string> Apply { get; } = apply;
        public string? Name { get; set; }
    }

    private readonly List<EditAction> _undo = new();
    private readonly List<EditAction> _redo = new();
    private readonly List<(int Page, PdfRect Area)> _pendingRedactions = new();
    private PdfRect? _dragRect;
    private PdfTextInputRequest? _textRequest;

    // ---- settings of the editing tools ----

    public PdfColor InkColor { get; set; } = PdfColor.Red;
    /// <summary>The width of ink strokes in points.</summary>
    public double InkWidth { get; set; } = 2;
    public PdfColor HighlightColor { get; set; } = PdfColor.Yellow;
    public PdfColor UnderlineColor { get; set; } = PdfColor.Green;
    public PdfColor StrikeOutColor { get; set; } = PdfColor.Red;
    public PdfColor TextColor { get; set; } = PdfColor.Blue;
    /// <summary>The font size of typed text in points.</summary>
    public double TextSize { get; set; } = 12;
    public PdfStampKind StampKind { get; set; } = PdfStampKind.Approved;
    /// <summary>The text of <see cref="PdfStampKind.Custom"/> stamps.</summary>
    public string CustomStampText { get; set; } = "STAMP";
    /// <summary>Writes the author and the date under the stamp's text.</summary>
    public bool StampWithDate { get; set; } = true;
    public PdfColor SignatureColor { get; set; } = PdfColor.FromRgb(23, 37, 84);
    /// <summary>The fill of applied redactions.</summary>
    public PdfColor RedactionColor { get; set; } = PdfColor.Black;
    /// <summary>The signature placed by the Signature tool (null: <see cref="SignatureRequested"/> asks the host).</summary>
    public PdfSignature? Signature { get; set; }
    /// <summary>The selected annotation can be deleted with Delete (default true).</summary>
    public bool AllowAnnotationDeletion { get; set; } = true;

    // ---- events ----

    /// <summary>The host asks the user for text (Text and Note tools).</summary>
    public event EventHandler<PdfTextInputRequest>? TextInputRequested;
    /// <summary>The Signature tool was used without a <see cref="Signature"/>: the host shows a signature pad, sets
    /// <see cref="Signature"/> and calls <see cref="PlaceSignature"/> with the point given here (page index, page point).</summary>
    public event EventHandler<(int PageIndex, PdfRect Area)>? SignatureRequested;
    /// <summary>An annotation was double-clicked: the host shows its text (and lets the user edit it).</summary>
    public event EventHandler<PdfAnnotation>? AnnotationActivated;
    public event EventHandler? SelectedAnnotationChanged;
    public event EventHandler? UndoChanged;
    public event EventHandler? PendingRedactionsChanged;
    /// <summary>An edit failed.</summary>
    public event EventHandler<Exception>? ErrorOccurred;

    // ---- annotations ----

    /// <summary>The annotation selected with the Select tool, or null.</summary>
    public PdfAnnotation? SelectedAnnotation
    {
        get => _selectedAnnotation;
        set
        {
            if (SameAnnotation(_selectedAnnotation, value))
                return;
            _selectedAnnotation = value;
            SelectedAnnotationChanged?.Invoke(this, EventArgs.Empty);
            RequestInvalidate();
        }
    }

    private static bool SameAnnotation(PdfAnnotation? a, PdfAnnotation? b) =>
        a == null ? b == null : b != null && a.PageIndex == b.PageIndex && a.Index == b.Index && a.Name == b.Name;

    /// <summary>Shows an annotation and selects it (the comments panel).</summary>
    public void ShowAnnotation(PdfAnnotation annotation)
    {
        EnsureVisible(annotation.PageIndex, annotation.Bounds);
        if (annotation.IsComment)
            SelectedAnnotation = annotation;
    }

    /// <summary>Removes the selected annotation.</summary>
    public void DeleteSelectedAnnotation()
    {
        if (_selectedAnnotation is not { } a || _document == null)
            return;
        try
        {
            _document.GetPage(a.PageIndex).RemoveAnnotation(a);
            // An annotation made in this session can come back with Undo... only through its own entry.
            _undo.RemoveAll(e => e.Page == a.PageIndex && e.Name == a.Name);
            UndoChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
        SelectedAnnotation = null;
    }

    /// <summary>Changes the text of an annotation (a comment).</summary>
    public void SetAnnotationContents(PdfAnnotation annotation, string contents)
    {
        if (_document == null)
            return;
        try
        {
            _document.GetPage(annotation.PageIndex).SetAnnotationContents(annotation, contents);
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
    }

    // ---- undo ----

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoDescription => _undo.Count > 0 ? _undo[^1].Description : null;
    public string? RedoDescription => _redo.Count > 0 ? _redo[^1].Description : null;

    private void Do(int page, string description, Func<PdfPage, string> apply)
    {
        if (_document == null)
            return;
        var action = new EditAction(page, description, apply);
        action.Name = apply(_document.GetPage(page));
        _undo.Add(action);
        _redo.Clear();
        UndoChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes the last annotation added (form field edits have their own undo: Ctrl+Z in the field).</summary>
    public void Undo()
    {
        if (_document == null || _undo.Count == 0)
            return;
        EditAction action = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        if (action.Name != null)
            _document.GetPage(action.Page).RemoveAnnotation(action.Name);
        _redo.Add(action);
        SelectedAnnotation = null;
        UndoChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        if (_document == null || _redo.Count == 0)
            return;
        EditAction action = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        try
        {
            action.Name = action.Apply(_document.GetPage(action.Page));
            _undo.Add(action);
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
        UndoChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- tools ----

    /// <summary>Marks the selected text (highlight, underline, strikeout); one annotation per page.</summary>
    public void ApplyMarkupToSelection(PdfMarkupKind kind)
    {
        if (_document == null || !HasSelection)
            return;
        PdfColor color = kind switch
        {
            PdfMarkupKind.Underline => UnderlineColor,
            PdfMarkupKind.StrikeOut or PdfMarkupKind.Squiggly => StrikeOutColor,
            _ => HighlightColor,
        };
        var ranges = new List<(int Page, int Start, int Count)>(SelectionRanges());
        try
        {
            foreach ((int page, int start, int count) in ranges)
            {
                IReadOnlyList<PdfRect> rects = _document.GetPage(page).GetTextRects(start, count);
                if (rects.Count == 0)
                    continue;
                Do(page, kind.ToString(), p => p.AddMarkup(rects, color, kind));
            }
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
        ClearSelection();
    }

    private void Click(int page, PdfPoint point)
    {
        if (_document == null)
            return;
        switch (_tool)
        {
            case PdfTool.Text:
            {
                double fontSize = TextSize * UnitsPerPoint;
                ViewPoint v = PageToView(page, point);
                _textRequest = new PdfTextInputRequest(PdfTextInputKind.PageText, page, point,
                    new ViewRect(v.X, v.Y, Math.Max(120, fontSize * 16), fontSize * 1.6), fontSize);
                TextInputRequested?.Invoke(this, _textRequest);
                break;
            }
            case PdfTool.Note:
            {
                ViewPoint v = PageToView(page, point);
                _textRequest = new PdfTextInputRequest(PdfTextInputKind.Note, page, point,
                    new ViewRect(v.X, v.Y, 240 * UnitsPerInch / 96, 120 * UnitsPerInch / 96), 12 * UnitsPerInch / 72);
                TextInputRequested?.Invoke(this, _textRequest);
                break;
            }
            case PdfTool.Stamp:
            {
                string text = StampKind == PdfStampKind.Custom ? CustomStampText : PdfPage.GetStampText(StampKind);
                PdfColor color = StampKind == PdfStampKind.Custom ? PdfColor.FromRgb(29, 78, 216) : PdfPage.GetStampColor(StampKind);
                string? detail = StampWithDate
                    ? $"{PdfPage.DefaultAuthor}, {DateTime.Now.ToString("g", CultureInfo.CurrentCulture)}"
                    : null;
                Do(page, "Stamp", p => p.AddStamp(point, text, color, detail));
                break;
            }
            case PdfTool.Signature:
            {
                PdfRect area = DefaultSignatureArea(point);
                if (Signature == null)
                    SignatureRequested?.Invoke(this, (page, area));
                else
                    PlaceSignature(page, area);
                break;
            }
        }
    }

    private PdfRect DefaultSignatureArea(PdfPoint center)
    {
        double ratio = Signature?.AspectRatio ?? 3;
        double h = 45, w = h * ratio;
        if (w > 220)
        {
            w = 220;
            h = w / ratio;
        }
        return new PdfRect(center.X - w / 2, center.Y - h / 2, center.X + w / 2, center.Y + h / 2);
    }

    private void FinishRect()
    {
        if (_downPage < 0 || _document == null)
            return;
        PdfRect? rect = _dragRect;
        if (_tool == PdfTool.Redact)
        {
            if (rect is PdfRect r && r.Width > 1 && r.Height > 1)
                AddRedaction(_downPage, r);
            else if (_document.GetPage(_downPage).GetNearestCharIndex(_downPagePoint) is int i && i >= 0
                && _document.GetPage(_downPage).GetCharBoxes()[i].Inflate(1).Contains(_downPagePoint))
            {
                // A click on a word marks the word.
                PdfPage page = _document.GetPage(_downPage);
                (int start, int count) = page.GetWordAt(i);
                foreach (PdfRect b in page.GetTextRects(start, count))
                    AddRedaction(_downPage, b.Inflate(0.5));
            }
            return;
        }
        if (_tool == PdfTool.Signature)
        {
            PdfRect area = rect is PdfRect r && r.Width > 10 && r.Height > 5 ? r : DefaultSignatureArea(_downPagePoint);
            if (Signature == null)
                SignatureRequested?.Invoke(this, (_downPage, area));
            else
                PlaceSignature(_downPage, area);
        }
    }

    /// <summary>Completes a <see cref="TextInputRequested"/> (null or empty: canceled).</summary>
    public void CompleteTextInput(PdfTextInputRequest request, string? text)
    {
        if (_textRequest != request)
            return;
        _textRequest = null;
        if (_document == null || string.IsNullOrWhiteSpace(text))
            return;
        try
        {
            if (request.Kind == PdfTextInputKind.Note)
                Do(request.PageIndex, "Note", p => p.AddNote(request.Point, text));
            else
            {
                PdfColor color = TextColor;
                double size = TextSize;
                Do(request.PageIndex, "Text", p => p.AddText(request.Point, text, size, color));
            }
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
    }

    /// <summary>Places <see cref="Signature"/> in an area of a page (keeping its proportions, centered).</summary>
    public void PlaceSignature(int pageIndex, PdfRect area)
    {
        if (_document == null || Signature is not { } sig)
            return;
        double ratio = sig.AspectRatio;
        double w = area.Width, h = area.Height;
        if (w / h > ratio)
            w = h * ratio;
        else
            h = w / ratio;
        double cx = (area.Left + area.Right) / 2, cy = (area.Bottom + area.Top) / 2;
        var box = new PdfRect(cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2);
        PdfColor color = SignatureColor;
        try
        {
            if (sig.Strokes != null)
                Do(pageIndex, "Signature", p => p.AddSignature(box, sig.Strokes, color, Math.Clamp(h / 30, 0.8, 2.5)));
            else
                Do(pageIndex, "Signature", p => p.AddTypedSignature(box, sig.Name!, color));
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
    }

    // ---- redaction ----

    /// <summary>The areas marked for redaction, not applied yet.</summary>
    public IReadOnlyList<(int PageIndex, PdfRect Area)> PendingRedactions => _pendingRedactions;

    public void AddRedaction(int pageIndex, PdfRect area)
    {
        _pendingRedactions.Add((pageIndex, area));
        PendingRedactionsChanged?.Invoke(this, EventArgs.Empty);
        RequestInvalidate();
    }

    /// <summary>Marks the selected text for redaction.</summary>
    public void MarkSelectionForRedaction()
    {
        if (_document == null || !HasSelection)
            return;
        foreach ((int page, int start, int count) in SelectionRanges())
        {
            foreach (PdfRect r in _document.GetPage(page).GetTextRects(start, count))
                _pendingRedactions.Add((page, r.Inflate(0.5)));
        }
        ClearSelection();
        PendingRedactionsChanged?.Invoke(this, EventArgs.Empty);
        RequestInvalidate();
    }

    public void ClearPendingRedactions()
    {
        if (_pendingRedactions.Count == 0)
            return;
        _pendingRedactions.Clear();
        PendingRedactionsChanged?.Invoke(this, EventArgs.Empty);
        RequestInvalidate();
    }

    /// <summary>
    /// Applies the marked redactions: the content under them is removed from the document for good (the host asks
    /// for a confirmation first). The undo history of the redacted pages is cleared.
    /// </summary>
    public int ApplyRedactions()
    {
        if (_document == null || _pendingRedactions.Count == 0)
            return 0;
        int changed = 0;
        var byPage = new SortedDictionary<int, List<PdfRect>>();
        foreach ((int page, PdfRect area) in _pendingRedactions)
        {
            if (!byPage.TryGetValue(page, out List<PdfRect>? list))
                byPage[page] = list = new List<PdfRect>();
            list.Add(area);
        }
        try
        {
            foreach (var pair in byPage)
            {
                changed += _document.GetPage(pair.Key).Redact(pair.Value, RedactionColor);
                _undo.RemoveAll(e => e.Page == pair.Key);
                _redo.RemoveAll(e => e.Page == pair.Key);
            }
        }
        catch (PdfException e)
        {
            ErrorOccurred?.Invoke(this, e);
        }
        _pendingRedactions.Clear();
        ClearSearch();
        ClearSelection();
        SelectedAnnotation = null;
        PendingRedactionsChanged?.Invoke(this, EventArgs.Empty);
        UndoChanged?.Invoke(this, EventArgs.Empty);
        return changed;
    }

    // ---- search ----

    private readonly List<PdfSearchResult> _searchResults = new();
    private int _searchIndex = -1;
    private CancellationTokenSource? _searchCancel;
    private string _searchText = string.Empty;

    /// <summary>The results of the last search.</summary>
    public IReadOnlyList<PdfSearchResult> SearchResults => _searchResults;

    /// <summary>The index of the current result in <see cref="SearchResults"/>, or -1.</summary>
    public int CurrentSearchIndex => _searchIndex;

    /// <summary>True while a search is running.</summary>
    public bool IsSearching => _searchCancel != null;

    public string SearchText => _searchText;

    /// <summary>The results changed (a page was searched, the current result moved, the search ended).</summary>
    public event EventHandler? SearchChanged;

    /// <summary>
    /// Searches the document (in the background, page by page); the first result from the current page on becomes
    /// the current one and is shown.
    /// </summary>
    public void Search(string text, bool matchCase = false, bool wholeWord = false)
    {
        ClearSearch();
        if (_document == null || string.IsNullOrEmpty(text))
            return;
        _searchText = text;
        var cancel = new CancellationTokenSource();
        _searchCancel = cancel;
        PdfDocument document = _document;
        int startPage = CurrentPageIndex;
        int pages = document.PageCount;
        SearchChanged?.Invoke(this, EventArgs.Empty);
        Task.Run(() =>
        {
            for (int i = 0; i < pages && !cancel.IsCancellationRequested; i++)
            {
                var found = new List<PdfSearchResult>();
                try
                {
                    PdfPage page = document.GetPage(i);
                    foreach ((int start, int count) in page.Find(text, matchCase, wholeWord))
                        found.Add(new PdfSearchResult(i, start, count, page.GetTextRects(start, count)));
                }
                catch (Exception e) when (e is PdfException or ObjectDisposedException)
                {
                    return;
                }
                if (found.Count == 0)
                    continue;
                _host.Post(() =>
                {
                    if (cancel.IsCancellationRequested)
                        return;
                    _searchResults.AddRange(found);
                    if (_searchIndex < 0 && found[0].PageIndex >= startPage)
                    {
                        _searchIndex = _searchResults.Count - found.Count;
                        ShowSearchResult();
                    }
                    SearchChanged?.Invoke(this, EventArgs.Empty);
                    RequestInvalidate();
                });
            }
            _host.Post(() =>
            {
                if (cancel.IsCancellationRequested)
                    return;
                _searchCancel = null;
                if (_searchIndex < 0 && _searchResults.Count > 0)
                {
                    _searchIndex = 0;
                    ShowSearchResult();
                }
                SearchChanged?.Invoke(this, EventArgs.Empty);
                RequestInvalidate();
            });
        });
    }

    public void FindNext()
    {
        if (_searchResults.Count == 0)
            return;
        _searchIndex = (_searchIndex + 1) % _searchResults.Count;
        ShowSearchResult();
        SearchChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FindPrevious()
    {
        if (_searchResults.Count == 0)
            return;
        _searchIndex = (_searchIndex - 1 + _searchResults.Count) % _searchResults.Count;
        ShowSearchResult();
        SearchChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Makes a result of <see cref="SearchResults"/> the current one and shows it (a click in a results list).</summary>
    public void ShowSearchResult(int index)
    {
        if (index < 0 || index >= _searchResults.Count)
            return;
        _searchIndex = index;
        ShowSearchResult();
        SearchChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearSearch()
    {
        _searchCancel?.Cancel();
        _searchCancel = null;
        bool had = _searchResults.Count > 0 || _searchText.Length > 0;
        _searchResults.Clear();
        _searchIndex = -1;
        _searchText = string.Empty;
        if (had)
        {
            SearchChanged?.Invoke(this, EventArgs.Empty);
            RequestInvalidate();
        }
    }

    private void ShowSearchResult()
    {
        if (_searchIndex < 0 || _searchIndex >= _searchResults.Count)
            return;
        PdfSearchResult r = _searchResults[_searchIndex];
        if (r.Bounds.Count == 0)
            return;
        PdfRect bounds = r.Bounds[0];
        foreach (PdfRect b in r.Bounds)
            bounds = bounds.Union(b);
        EnsureVisible(r.PageIndex, bounds);
        RequestInvalidate();
    }

    /// <summary>Scrolls (and turns pages) so that an area of a page is in view.</summary>
    public void EnsureVisible(int pageIndex, PdfRect area)
    {
        if (_document == null || pageIndex < 0 || pageIndex >= PageCount)
            return;
        if (!IsContinuous && RowOf(pageIndex) != RowOf(_currentPage))
            GoTo(new PdfDestination(pageIndex, null, null), keepHistory: false);
        EnsureLayout();
        ViewRect r = PageToView(pageIndex, area);
        double x = _scrollX, y = _scrollY;
        if (r.Top < 0 || r.Bottom > _viewport.Height)
            y = _scrollY + r.Top - _viewport.Height / 3;
        if (r.Left < 0 || r.Right > _viewport.Width)
            x = _scrollX + r.Left - _viewport.Width / 3;
        SetScroll(x, y);
    }
}
