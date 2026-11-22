// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using PdfEngine.Rendering;

namespace PdfEngine;

/// <summary>How the zoom is chosen.</summary>
public enum PdfZoomMode
{
    /// <summary>The <see cref="PdfViewController.Zoom"/> set by the user.</summary>
    Custom,
    /// <summary>The pages fill the width of the view.</summary>
    FitWidth,
    /// <summary>The current page (or spread) fits in the view.</summary>
    FitPage,
    /// <summary>100%: the pages at their printed size.</summary>
    ActualSize,
}

/// <summary>How pages are arranged.</summary>
public enum PdfPageLayout
{
    /// <summary>One page at a time.</summary>
    SinglePage,
    /// <summary>Pages one under the other, scrolled continuously.</summary>
    Continuous,
    /// <summary>Two pages side by side (a spread) at a time.</summary>
    TwoPage,
    /// <summary>Spreads one under the other, scrolled continuously.</summary>
    TwoPageContinuous,
}

/// <summary>A page to paint: where it is in the view, the tiles that cover its visible part, and a stretched preview.</summary>
public sealed class PdfPaintPage
{
    internal PdfPaintPage(int pageIndex, ViewRect bounds) { PageIndex = pageIndex; Bounds = bounds; }

    public int PageIndex { get; }

    /// <summary>The page in the view (view units).</summary>
    public ViewRect Bounds { get; }

    /// <summary>A small rendering of the whole page drawn stretched over <see cref="Bounds"/> first, or null.</summary>
    public PdfTile? Preview { get; internal set; }

    /// <summary>The tiles (drawn over the preview) and their place in the view.</summary>
    public List<(PdfTile Tile, ViewRect Bounds)> Tiles { get; } = new();

    /// <summary>True when every tile of the visible part is current.</summary>
    public bool IsComplete { get; internal set; }
}

/// <summary>
/// The view of a PDF document, independent of any UI framework: page layout, zoom, rotation, scrolling, rendering
/// (tiles on a background thread), navigation and history, text selection, search, links, form input and the editing
/// tools. A control hosts it (<see cref="IPdfViewHost"/>): it forwards the size, pointer, wheel and keyboard input,
/// draws <see cref="GetPaintPages"/> and <see cref="GetOverlays"/>, and shows the scroll bars from
/// <see cref="ExtentWidth"/>, <see cref="ExtentHeight"/>, <see cref="ScrollX"/> and <see cref="ScrollY"/>.
/// Every member must be used on the UI thread.
/// </summary>
public sealed partial class PdfViewController : IDisposable
{
    private const int TileSize = 512;
    private const double MinZoom = 0.05, MaxZoom = 32;

    private readonly IPdfViewHost _host;
    private readonly RenderScheduler _renderer;
    private PdfDocument? _document;
    private ViewRect[] _pageRects = [];
    private PdfSize[] _pageSizes = [];
    private int[] _pageVersions = [];
    private readonly Dictionary<int, PdfMatrix> _pageToView = new();
    private double _zoom = 1;
    private PdfZoomMode _zoomMode = PdfZoomMode.FitWidth;
    private PdfPageLayout _layout = PdfPageLayout.Continuous;
    private bool _coverPage = true;
    private int _rotation;
    private ViewSize _viewport;
    private double _scrollX, _scrollY;
    private double _extentWidth, _extentHeight;
    private int _currentPage;
    private bool _layoutValid;
    private bool _invalidatePosted;

    public PdfViewController(IPdfViewHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _renderer = new RenderScheduler(host);
        _renderer.TileRendered += tile =>
        {
            if (tile.Key.Kind == PdfTileKind.Thumbnail)
                ThumbnailRendered?.Invoke(this, tile.Key.PageIndex);
            else
                RequestInvalidate();
        };
    }

    // ---- settings of the host ----

    /// <summary>View units per inch: 96 for WPF (device independent pixels), the DPI for WinForms (pixels).</summary>
    public double UnitsPerInch { get; set; } = 96;

    /// <summary>Device pixels per view unit (WPF: DPI / 96; WinForms: 1). Tiles render at device resolution.</summary>
    public double DeviceScale
    {
        get => _deviceScale;
        set
        {
            if (Math.Abs(_deviceScale - value) < 1e-6 || value <= 0)
                return;
            _deviceScale = value;
            RequestInvalidate();
        }
    }
    private double _deviceScale = 1;

    /// <summary>The space around the pages and between them (view units at 96 units per inch).</summary>
    public double PageMargin { get; set; } = 12;
    public double PageGap { get; set; } = 10;

    private double Margin => PageMargin * UnitsPerInch / 96;
    private double Gap => PageGap * UnitsPerInch / 96;

    /// <summary>What the pages show: annotations and form fields (default), or neither.</summary>
    public PdfRenderFlags RenderFlags
    {
        get => _renderer.Flags;
        set
        {
            _renderer.Flags = value;
            _renderer.Clear();
            RequestInvalidate();
        }
    }

    /// <summary>The memory the rendered tiles may use (bytes; default 256 MB).</summary>
    public long CacheBudget
    {
        get => _renderer.Budget;
        set => _renderer.Budget = value;
    }

    // ---- document ----

    /// <summary>The document shown, or null. The controller does not dispose it.</summary>
    public PdfDocument? Document
    {
        get => _document;
        set
        {
            if (_document == value)
                return;
            if (_document != null)
                Detach(_document);
            _document = value;
            _renderer.Document = value;
            _pageSizes = [];
            _pageVersions = value == null ? [] : new int[value.PageCount];
            _pageToView.Clear();
            _currentPage = 0;
            _scrollX = _scrollY = 0;
            ResetInteraction();
            _history.Clear();
            _historyIndex = -1;
            _undo.Clear();
            _redo.Clear();
            _pendingRedactions.Clear();
            ClearSearch();
            if (value != null)
            {
                Attach(value);
                _pageSizes = new PdfSize[value.PageCount];
                for (int i = 0; i < _pageSizes.Length; i++)
                    _pageSizes[i] = value.GetPageSize(i);
            }
            InvalidateLayout();
            DocumentChanged?.Invoke(this, EventArgs.Empty);
            CurrentPageChanged?.Invoke(this, EventArgs.Empty);
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            UndoChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int PageCount => _document?.PageCount ?? 0;

    private void Attach(PdfDocument document)
    {
        document.PageChanged += OnPageChanged;
        document.Form.Invalidated += OnFormInvalidated;
        document.Form.CursorChanged += OnFormCursor;
        document.Form.TextFieldFocusChanged += OnTextFieldFocus;
        document.Form.UriRequested += OnFormUri;
        document.Form.NavigationRequested += OnFormNavigation;
        document.Form.NamedActionRequested += OnFormNamedAction;
    }

    private void Detach(PdfDocument document)
    {
        document.PageChanged -= OnPageChanged;
        document.Form.Invalidated -= OnFormInvalidated;
        document.Form.CursorChanged -= OnFormCursor;
        document.Form.TextFieldFocusChanged -= OnTextFieldFocus;
        document.Form.UriRequested -= OnFormUri;
        document.Form.NavigationRequested -= OnFormNavigation;
        document.Form.NamedActionRequested -= OnFormNamedAction;
    }

    private void OnUiThread(Action action)
    {
        if (_host.CheckAccess())
            action();
        else
            _host.Post(action);
    }

    private void OnPageChanged(object? sender, PdfPageChangedEventArgs e) => OnUiThread(() =>
    {
        if (e.PageIndex < _pageVersions.Length)
            _pageVersions[e.PageIndex]++;
        _renderer.ClearPage(e.PageIndex, false);
        if (e.AnnotationsChanged)
            AnnotationsChanged?.Invoke(this, e.PageIndex);
        RequestInvalidate();
    });

    private void OnFormInvalidated(object? sender, PdfFormInvalidatedEventArgs e) => OnUiThread(() =>
    {
        if (e.PageIndex < 0)
        {
            for (int i = 0; i < _pageVersions.Length; i++)
                _pageVersions[i]++;
        }
        else if (e.PageIndex < _pageVersions.Length)
        {
            // The stale tiles stay drawn until the new ones arrive: no flicker while typing.
            _pageVersions[e.PageIndex]++;
        }
        RequestInvalidate();
    });

    // ---- events ----

    public event EventHandler? DocumentChanged;
    public event EventHandler? CurrentPageChanged;
    public event EventHandler? ZoomChanged;
    /// <summary>The scroll position or the extent changed: the host updates its scroll bars.</summary>
    public event EventHandler? ScrollChanged;
    public event EventHandler? LayoutChanged;
    public event EventHandler? RotationChanged;
    public event EventHandler? HistoryChanged;
    /// <summary>A thumbnail was rendered (the page index); <see cref="GetThumbnail"/> now returns it.</summary>
    public event EventHandler<int>? ThumbnailRendered;
    /// <summary>The annotations of a page changed (the page index): the comments list is refreshed.</summary>
    public event EventHandler<int>? AnnotationsChanged;

    // ---- zoom, layout, rotation ----

    /// <summary>The zoom: 1 shows the pages at their printed size.</summary>
    public double Zoom
    {
        get
        {
            EnsureLayout();
            return _zoom;
        }
        set => SetZoom(value, null);
    }

    public PdfZoomMode ZoomMode
    {
        get => _zoomMode;
        set
        {
            if (_zoomMode == value)
                return;
            _zoomMode = value;
            KeepPosition(() => InvalidateLayout());
            ZoomChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public PdfPageLayout Layout
    {
        get => _layout;
        set
        {
            if (_layout == value)
                return;
            KeepPosition(() =>
            {
                _layout = value;
                InvalidateLayout();
            });
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>In two-page layouts, the first page is alone (as the cover of a book). Default true.</summary>
    public bool ShowCoverPage
    {
        get => _coverPage;
        set
        {
            if (_coverPage == value)
                return;
            KeepPosition(() =>
            {
                _coverPage = value;
                InvalidateLayout();
            });
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The view rotation in degrees (0, 90, 180, 270), clockwise.</summary>
    public int Rotation
    {
        get => _rotation * 90;
        set
        {
            int r = ((value / 90) % 4 + 4) % 4;
            if (r == _rotation)
                return;
            KeepPosition(() =>
            {
                _rotation = r;
                InvalidateLayout();
            });
            RotationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RotateClockwise() => Rotation += 90;
    public void RotateCounterclockwise() => Rotation += 270;

    /// <summary>The zoom steps of ZoomIn and ZoomOut.</summary>
    public static IReadOnlyList<double> ZoomSteps { get; } =
        [0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5, 6.4, 8, 12, 16, 24, 32];

    public void ZoomIn(ViewPoint? anchor = null)
    {
        double z = Zoom;
        foreach (double step in ZoomSteps)
        {
            if (step > z * 1.01)
            {
                SetZoom(step, anchor);
                return;
            }
        }
    }

    public void ZoomOut(ViewPoint? anchor = null)
    {
        double z = Zoom;
        for (int i = ZoomSteps.Count - 1; i >= 0; i--)
        {
            if (ZoomSteps[i] < z * 0.99)
            {
                SetZoom(ZoomSteps[i], anchor);
                return;
            }
        }
    }

    /// <summary>Sets a custom zoom, keeping the point under <paramref name="anchor"/> (view units) in place.</summary>
    public void SetZoom(double zoom, ViewPoint? anchor)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        EnsureLayout();
        if (Math.Abs(zoom - _zoom) < 1e-6 && _zoomMode == PdfZoomMode.Custom)
            return;
        ViewPoint at = anchor ?? new ViewPoint(_viewport.Width / 2, _viewport.Height / 2);
        (int page, PdfPoint point)? hit = HitTestPage(at, nearest: true);
        _zoomMode = PdfZoomMode.Custom;
        _zoom = zoom;
        InvalidateLayout();
        EnsureLayout();
        if (hit is (int p, PdfPoint pt))
        {
            ViewPoint now = PageToView(p, pt);
            SetScroll(_scrollX + now.X - at.X, _scrollY + now.Y - at.Y);
        }
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Zooms by a factor around a point (pinch gestures, Ctrl+wheel).</summary>
    public void ZoomBy(double factor, ViewPoint anchor) => SetZoom(Zoom * factor, anchor);

    // ---- viewport and scrolling ----

    /// <summary>The size of the visible area (view units, without the scroll bars).</summary>
    public ViewSize ViewportSize
    {
        get => _viewport;
        set
        {
            if (Math.Abs(value.Width - _viewport.Width) < 0.01 && Math.Abs(value.Height - _viewport.Height) < 0.01)
                return;
            bool fit = _zoomMode != PdfZoomMode.Custom && _zoomMode != PdfZoomMode.ActualSize;
            bool shrinks = value.Height < _viewport.Height - 1;
            if (fit && _document != null && _layoutValid)
                KeepPosition(() => { _viewport = value; InvalidateLayout(); });
            else
            {
                _viewport = value;
                InvalidateLayout();
            }
            // The keyboard opened (the viewport shrank) while a field has the focus: keep the field in view.
            if (shrinks && _document?.Form.HasFocus == true)
                ShowFocusedField();
        }
    }

    public double ScrollX
    {
        get
        {
            EnsureLayout();
            return _scrollX;
        }
    }

    public double ScrollY
    {
        get
        {
            EnsureLayout();
            return _scrollY;
        }
    }

    /// <summary>The size of everything that can be scrolled to (view units).</summary>
    public double ExtentWidth
    {
        get
        {
            EnsureLayout();
            return _extentWidth;
        }
    }

    public double ExtentHeight
    {
        get
        {
            EnsureLayout();
            return _extentHeight;
        }
    }

    /// <summary>Scrolls to a position (clamped).</summary>
    public void SetScroll(double x, double y)
    {
        EnsureLayout();
        x = Math.Clamp(x, 0, Math.Max(0, _extentWidth - _viewport.Width));
        y = Math.Clamp(y, 0, Math.Max(0, _extentHeight - _viewport.Height));
        if (Math.Abs(x - _scrollX) < 0.01 && Math.Abs(y - _scrollY) < 0.01)
            return;
        _scrollX = x;
        _scrollY = y;
        _pageToView.Clear();
        UpdateCurrentPage();
        ScrollChanged?.Invoke(this, EventArgs.Empty);
        RequestInvalidate();
    }

    /// <summary>Scrolls by an amount (view units). In single page layouts, scrolling past the end turns the page.</summary>
    public void ScrollBy(double dx, double dy)
    {
        EnsureLayout();
        if (!IsContinuous && dy != 0)
        {
            double maxY = Math.Max(0, _extentHeight - _viewport.Height);
            if (dy > 0 && _scrollY >= maxY - 0.5 && NextRowFirstPage(1) is int next)
            {
                GoToPage(next, keepHistory: false);
                return;
            }
            if (dy < 0 && _scrollY <= 0.5 && NextRowFirstPage(-1) is int prev)
            {
                GoToPage(prev, keepHistory: false);
                SetScroll(_scrollX, double.MaxValue);
                return;
            }
        }
        SetScroll(_scrollX + dx, _scrollY + dy);
    }

    /// <summary>The scroll amount of an arrow key or a wheel line (view units).</summary>
    public double LineSize => 40 * UnitsPerInch / 96;

    private bool IsContinuous => _layout is PdfPageLayout.Continuous or PdfPageLayout.TwoPageContinuous;
    private bool IsTwoPage => _layout is PdfPageLayout.TwoPage or PdfPageLayout.TwoPageContinuous;

    // ---- pages and navigation ----

    /// <summary>The page at the top part of the view (zero based).</summary>
    public int CurrentPageIndex
    {
        get
        {
            EnsureLayout();
            return _currentPage;
        }
    }

    /// <summary>Shows a page at its top.</summary>
    public void GoToPage(int pageIndex) => GoToPage(pageIndex, keepHistory: true);

    private void GoToPage(int pageIndex, bool keepHistory)
    {
        if (_document == null || PageCount == 0)
            return;
        GoTo(new PdfDestination(Math.Clamp(pageIndex, 0, PageCount - 1), null, null), keepHistory);
    }

    public void NextPage()
    {
        if (NextRowFirstPage(1) is int p)
            GoToPage(p, keepHistory: false);
    }

    public void PreviousPage()
    {
        if (NextRowFirstPage(-1) is int p)
            GoToPage(p, keepHistory: false);
    }

    public void FirstPage() => GoToPage(0, keepHistory: true);
    public void LastPage() => GoToPage(PageCount - 1, keepHistory: true);

    private int? NextRowFirstPage(int direction)
    {
        if (PageCount == 0)
            return null;
        int row = RowOf(CurrentPageIndex) + direction;
        int rows = RowCount;
        if (row < 0 || row >= rows)
            return null;
        return RowFirstPage(row);
    }

    /// <summary>Goes to a destination (a page, a point on it, a zoom).</summary>
    public void GoTo(PdfDestination destination) => GoTo(destination, keepHistory: true);

    private void GoTo(PdfDestination destination, bool keepHistory)
    {
        if (_document == null || destination.PageIndex < 0 || destination.PageIndex >= PageCount)
            return;
        if (keepHistory)
            PushHistory();
        int page = destination.PageIndex;
        if (!IsContinuous && RowOf(page) != RowOf(_currentPage))
        {
            _currentPage = page;
            _document.Form.CurrentPageIndex = page;
            InvalidateLayout();
            CurrentPageChanged?.Invoke(this, EventArgs.Empty);
        }
        if (destination.Zoom is double z && z > 0 && z < 64)
        {
            _zoomMode = PdfZoomMode.Custom;
            _zoom = z;
            InvalidateLayout();
            ZoomChanged?.Invoke(this, EventArgs.Empty);
        }
        EnsureLayout();
        ViewRect rect = _pageRects[page];
        double x = _scrollX, y = rect.Y - Gap;
        if (destination.Location is PdfPoint loc)
        {
            PdfSize size = _pageSizes[page];
            var target = new PdfPoint(double.IsNaN(loc.X) ? 0 : loc.X, double.IsNaN(loc.Y) ? size.Height : loc.Y);
            ViewPoint v = PageToDocument(page, target);
            if (!double.IsNaN(loc.Y))
                y = v.Y - Gap;
            if (!double.IsNaN(loc.X) && _extentWidth > _viewport.Width)
                x = v.X - Gap;
        }
        SetScroll(x, y);
        if (keepHistory)
            PushHistory();
        UpdateCurrentPage();
    }

    private void UpdateCurrentPage()
    {
        if (_document == null || PageCount == 0 || _pageRects.Length == 0)
            return;
        int current = _currentPage;
        if (IsContinuous)
        {
            // The page at 30% of the view's height, or the nearest one.
            double y = _scrollY + _viewport.Height * 0.3 - OffsetY;
            double best = double.MaxValue;
            for (int i = 0; i < _pageRects.Length; i++)
            {
                ViewRect r = _pageRects[i];
                double d = y < r.Top ? r.Top - y : y > r.Bottom ? y - r.Bottom : 0;
                if (d < best - 0.5)
                {
                    best = d;
                    current = i;
                }
                if (d == 0)
                    break;
            }
        }
        if (current != _currentPage)
        {
            _currentPage = current;
            _document.Form.CurrentPageIndex = current;
            CurrentPageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ---- history ----

    private readonly List<(int Page, double OffsetInPage, double X)> _history = new();
    private int _historyIndex = -1;

    private void PushHistory()
    {
        if (_document == null || PageCount == 0)
            return;
        EnsureLayout();
        int page = _currentPage;
        var entry = (page, (_scrollY - _pageRects[page].Y) / Math.Max(1, _pageRects[page].Height), _scrollX);
        if (_historyIndex >= 0 && _historyIndex < _history.Count && _history[_historyIndex].Page == page
            && Math.Abs(_history[_historyIndex].OffsetInPage - entry.Item2) < 0.02)
            return;
        if (_historyIndex < _history.Count - 1)
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        _history.Add(entry);
        if (_history.Count > 100)
            _history.RemoveAt(0);
        _historyIndex = _history.Count - 1;
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool CanGoBack => _historyIndex > 0;
    public bool CanGoForward => _historyIndex >= 0 && _historyIndex < _history.Count - 1;

    public void GoBack()
    {
        if (!CanGoBack)
            return;
        PushHistory();
        _historyIndex = Math.Max(0, _historyIndex - 1);
        RestoreHistory();
    }

    public void GoForward()
    {
        if (!CanGoForward)
            return;
        _historyIndex++;
        RestoreHistory();
    }

    private void RestoreHistory()
    {
        (int page, double offset, double x) = _history[_historyIndex];
        GoTo(new PdfDestination(page, null, null), keepHistory: false);
        EnsureLayout();
        SetScroll(x, _pageRects[page].Y + offset * _pageRects[page].Height);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- layout ----

    private double UnitsPerPoint => _zoom * UnitsPerInch / 72;

    private void InvalidateLayout()
    {
        _layoutValid = false;
        _pageToView.Clear();
        RequestInvalidate();
    }

    private int RowCount
    {
        get
        {
            int n = PageCount;
            if (!IsTwoPage)
                return n;
            return _coverPage ? 1 + n / 2 : (n + 1) / 2;
        }
    }

    private int RowOf(int page) => !IsTwoPage ? page : _coverPage ? (page + 1) / 2 : page / 2;

    private int RowFirstPage(int row) => !IsTwoPage ? row : _coverPage ? Math.Max(0, row * 2 - 1) : row * 2;

    private (int First, int Count) RowPages(int row)
    {
        int first = RowFirstPage(row);
        if (!IsTwoPage)
            return (first, 1);
        if (_coverPage && row == 0)
            return (0, 1);
        return (first, Math.Min(2, PageCount - first));
    }

    /// <summary>The size of a page in the view at a given units-per-point (rotation applied).</summary>
    private (double W, double H) PageViewSize(int page, double unitsPerPoint)
    {
        PdfSize s = _pageSizes[page];
        return (_rotation & 1) == 1 ? (s.Height * unitsPerPoint, s.Width * unitsPerPoint) : (s.Width * unitsPerPoint, s.Height * unitsPerPoint);
    }

    private double ComputeFitZoom() => GetFitZoom(_zoomMode);

    /// <summary>
    /// The zoom a zoom mode gives now (fit width, fit page, actual size; the current zoom for Custom): zoom controls use
    /// it to snap to the fits.
    /// </summary>
    public double GetFitZoom(PdfZoomMode mode)
    {
        if (PageCount == 0 || _viewport.Width <= 0 || _viewport.Height <= 0)
            return _zoom;
        double perInch = UnitsPerInch / 72;
        switch (mode)
        {
            case PdfZoomMode.ActualSize:
                return 1;
            case PdfZoomMode.FitWidth:
            {
                // The widest row (continuous), or the current one, in points at zoom 1.
                double widest = 0;
                int from = IsContinuous ? 0 : RowOf(_currentPage), to = IsContinuous ? RowCount - 1 : from;
                for (int row = from; row <= to; row++)
                {
                    (int first, int count) = RowPages(row);
                    double w = 0;
                    for (int i = first; i < first + count; i++)
                        w += PageViewSize(i, 1).W;
                    widest = Math.Max(widest, w);
                }
                int gaps = IsTwoPage ? 1 : 0;
                double available = _viewport.Width - 2 * Margin - gaps * Gap;
                return Math.Clamp(available / Math.Max(1, widest) / perInch, MinZoom, MaxZoom);
            }
            case PdfZoomMode.FitPage:
            {
                (int first, int count) = RowPages(RowOf(_currentPage));
                double w = 0, h = 0;
                for (int i = first; i < first + count; i++)
                {
                    (double pw, double ph) = PageViewSize(i, 1);
                    w += pw;
                    h = Math.Max(h, ph);
                }
                double availableW = _viewport.Width - 2 * Margin - (count - 1) * Gap;
                double availableH = _viewport.Height - 2 * Margin;
                return Math.Clamp(Math.Min(availableW / Math.Max(1, w), availableH / Math.Max(1, h)) / perInch, MinZoom, MaxZoom);
            }
            default:
                return _zoom;
        }
    }

    private void EnsureLayout()
    {
        if (_layoutValid)
            return;
        _layoutValid = true;
        _pageToView.Clear();
        int n = PageCount;
        double oldZoom = _zoom;
        _zoom = ComputeFitZoom();
        _pageRects = new ViewRect[n];
        double upp = UnitsPerPoint;
        double y = Margin, maxWidth = 0;
        int fromRow = IsContinuous ? 0 : RowOf(Math.Clamp(_currentPage, 0, Math.Max(0, n - 1)));
        int toRow = IsContinuous ? RowCount - 1 : fromRow;
        var rows = new List<(int First, int Count, double Width, double Height, double Y)>();
        for (int row = fromRow; row <= toRow && n > 0; row++)
        {
            (int first, int count) = RowPages(row);
            double w = 0, h = 0;
            for (int i = first; i < first + count; i++)
            {
                (double pw, double ph) = PageViewSize(i, upp);
                w += pw;
                h = Math.Max(h, ph);
            }
            w += (count - 1) * Gap;
            // The cover (or a last single page) of a spread layout sits on the side it has in a book.
            rows.Add((first, count, w, h, y));
            maxWidth = Math.Max(maxWidth, w);
            y += h + Gap;
        }
        _extentWidth = maxWidth + 2 * Margin;
        _extentHeight = n == 0 ? 0 : y - Gap + Margin;
        foreach ((int first, int count, double w, double h, double rowY) in rows)
        {
            double x = Margin + (maxWidth - w) / 2;
            if (IsTwoPage && count == 1)
            {
                // Spread width of the widest row: the cover on the right half, an odd last page on the left half.
                (double pw, _) = PageViewSize(first, upp);
                bool right = _coverPage && first == 0;
                x = Margin + maxWidth / 2 + (right ? Gap / 2 : -Gap / 2 - pw);
                if (maxWidth < pw * 2)
                    x = Margin + (maxWidth - pw) / 2;
            }
            for (int i = first; i < first + count; i++)
            {
                (double pw, double ph) = PageViewSize(i, upp);
                _pageRects[i] = new ViewRect(x, rowY + (h - ph) / 2, pw, ph);
                x += pw + Gap;
            }
        }
        // Keep the scroll position valid.
        _scrollX = Math.Clamp(_scrollX, 0, Math.Max(0, _extentWidth - _viewport.Width));
        _scrollY = Math.Clamp(_scrollY, 0, Math.Max(0, _extentHeight - _viewport.Height));
        UpdateCurrentPage();
        ScrollChanged?.Invoke(this, EventArgs.Empty);
        if (Math.Abs(oldZoom - _zoom) > 1e-9)
            ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Runs a layout change keeping the current page and the place in it at the top of the view.</summary>
    private void KeepPosition(Action change)
    {
        if (_document == null || PageCount == 0)
        {
            change();
            return;
        }
        EnsureLayout();
        int page = _currentPage;
        ViewRect before = _pageRects[page];
        double relY = before.Height > 0 ? (_scrollY - before.Y) / before.Height : 0;
        double relX = _extentWidth > 0 ? (_scrollX + _viewport.Width / 2) / _extentWidth : 0.5;
        change();
        EnsureLayout();
        ViewRect after = _pageRects[page];
        SetScroll(relX * _extentWidth - _viewport.Width / 2, after.Y + relY * after.Height);
        if (_currentPage != page && !IsContinuous)
            _currentPage = page;
    }

    private double OffsetX => Math.Max(0, (_viewport.Width - _extentWidth) / 2);
    private double OffsetY => IsContinuous ? 0 : Math.Max(0, (_viewport.Height - _extentHeight) / 2);

    /// <summary>A page's rectangle in the view (view units), or empty when the page is not laid out.</summary>
    public ViewRect GetPageBounds(int pageIndex)
    {
        EnsureLayout();
        if (pageIndex < 0 || pageIndex >= _pageRects.Length || _pageRects[pageIndex].IsEmpty)
            return default;
        return _pageRects[pageIndex].Offset(OffsetX - _scrollX, OffsetY - _scrollY);
    }

    /// <summary>The pages visible in the view.</summary>
    public IEnumerable<int> GetVisiblePages()
    {
        EnsureLayout();
        var view = new ViewRect(0, 0, _viewport.Width, _viewport.Height);
        for (int i = 0; i < _pageRects.Length; i++)
        {
            ViewRect r = GetPageBounds(i);
            if (!r.IsEmpty && r.IntersectsWith(view))
                yield return i;
        }
    }

    // ---- coordinates ----

    private PdfMatrix GetPageToView(int page)
    {
        if (_pageToView.TryGetValue(page, out PdfMatrix m))
            return m;
        ViewRect r = GetPageBounds(page);
        PdfSize size = _pageSizes[page];
        double upp = UnitsPerPoint;
        PdfMatrix display = _document!.GetPage(page).PageToDisplay;
        PdfMatrix rotate = _rotation switch
        {
            1 => new PdfMatrix(0, 1, -1, 0, size.Height, 0),
            2 => new PdfMatrix(-1, 0, 0, -1, size.Width, size.Height),
            3 => new PdfMatrix(0, -1, 1, 0, 0, size.Width),
            _ => PdfMatrix.Identity,
        };
        m = display.Then(rotate).Then(new PdfMatrix(upp, 0, 0, upp, r.X, r.Y));
        _pageToView[page] = m;
        return m;
    }

    /// <summary>A point of a page in the view.</summary>
    public ViewPoint PageToView(int page, PdfPoint point)
    {
        EnsureLayout();
        (double x, double y) = GetPageToView(page).Transform(point.X, point.Y);
        return new ViewPoint(x, y);
    }

    private ViewPoint PageToDocument(int page, PdfPoint point)
    {
        ViewPoint v = PageToView(page, point);
        return new ViewPoint(v.X - OffsetX + _scrollX, v.Y - OffsetY + _scrollY);
    }

    /// <summary>A rectangle of a page in the view.</summary>
    public ViewRect PageToView(int page, PdfRect rect)
    {
        ViewPoint a = PageToView(page, new PdfPoint(rect.Left, rect.Bottom));
        ViewPoint b = PageToView(page, new PdfPoint(rect.Right, rect.Top));
        return ViewRect.FromPoints(a, b);
    }

    /// <summary>A point of the view on a page.</summary>
    public PdfPoint ViewToPage(int page, ViewPoint point)
    {
        EnsureLayout();
        (double x, double y) = GetPageToView(page).Invert().Transform(point.X, point.Y);
        return new PdfPoint(x, y);
    }

    /// <summary>A rectangle of the view on a page.</summary>
    public PdfRect ViewToPage(int page, ViewRect rect) =>
        PdfRect.FromPoints(ViewToPage(page, new ViewPoint(rect.Left, rect.Top)), ViewToPage(page, new ViewPoint(rect.Right, rect.Bottom)));

    /// <summary>The page under a point of the view and the point on it; with <paramref name="nearest"/>, the nearest page.</summary>
    public (int Page, PdfPoint Point)? HitTestPage(ViewPoint point, bool nearest = false)
    {
        EnsureLayout();
        if (_document == null)
            return null;
        int best = -1;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < _pageRects.Length; i++)
        {
            ViewRect r = GetPageBounds(i);
            if (r.IsEmpty)
                continue;
            if (r.Contains(point))
            {
                best = i;
                bestDistance = 0;
                break;
            }
            if (nearest)
            {
                double dx = point.X < r.Left ? r.Left - point.X : point.X > r.Right ? point.X - r.Right : 0;
                double dy = point.Y < r.Top ? r.Top - point.Y : point.Y > r.Bottom ? point.Y - r.Bottom : 0;
                double d = dx * dx + dy * dy;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }
        }
        if (best < 0)
            return null;
        return (best, ViewToPage(best, point));
    }

    // ---- painting ----

    private void RequestInvalidate()
    {
        if (_invalidatePosted)
            return;
        _invalidatePosted = true;
        _host.Invalidate();
    }

    /// <summary>
    /// The pages to paint, with their tiles. Called by the host's paint handler; asks for the missing tiles, which
    /// are rendered in the background (the host is invalidated when they arrive).
    /// </summary>
    public IReadOnlyList<PdfPaintPage> GetPaintPages()
    {
        _invalidatePosted = false;
        EnsureLayout();
        var result = new List<PdfPaintPage>();
        if (_document == null || _document.IsDisposed)
            return result;
        var view = new ViewRect(0, 0, _viewport.Width, _viewport.Height);
        double device = _deviceScale;
        double scale = UnitsPerPoint * device;
        int scaleKey = PdfTileKey.ToScaleKey(scale);
        _renderer.BeginRequests();
        int priority = 0;
        var visible = new List<int>(GetVisiblePages());
        foreach (int i in visible)
        {
            ViewRect bounds = GetPageBounds(i);
            var paint = new PdfPaintPage(i, bounds);
            int version = _pageVersions[i];
            PdfTileKey previewKey = PreviewKey(i);
            paint.Preview = _renderer.Get(previewKey);
            if (paint.Preview == null || paint.Preview.Version != version)
                _renderer.Request(previewKey, version, priority++);
            (int fullW, int fullH) = PdfRenderer.GetPixelSize(_document.GetPage(i), scale, _rotation);
            ViewRect visiblePart = bounds.Intersect(view);
            // Device pixels of the visible part, relative to the page's top-left corner.
            int x0 = Math.Max(0, (int)Math.Floor((visiblePart.Left - bounds.Left) * device / TileSize));
            int y0 = Math.Max(0, (int)Math.Floor((visiblePart.Top - bounds.Top) * device / TileSize));
            int x1 = (int)Math.Ceiling((visiblePart.Right - bounds.Left) * device / TileSize);
            int y1 = (int)Math.Ceiling((visiblePart.Bottom - bounds.Top) * device / TileSize);
            bool complete = true;
            for (int ty = y0; ty < y1; ty++)
            {
                for (int tx = x0; tx < x1; tx++)
                {
                    int px = tx * TileSize, py = ty * TileSize;
                    int w = Math.Min(TileSize, fullW - px), h = Math.Min(TileSize, fullH - py);
                    if (w <= 0 || h <= 0)
                        continue;
                    var key = new PdfTileKey(i, PdfTileKind.Tile, scaleKey, _rotation, px, py, w, h);
                    PdfTile? tile = _renderer.Get(key);
                    if (tile == null || tile.Version != version)
                    {
                        complete = false;
                        _renderer.Request(key, version, priority++);
                    }
                    if (tile != null)
                    {
                        // Tiles are placed on the page's bounds scaled to the exact page size in device pixels.
                        double sx = bounds.Width / fullW, sy = bounds.Height / fullH;
                        paint.Tiles.Add((tile, new ViewRect(bounds.X + px * sx, bounds.Y + py * sy, w * sx, h * sy)));
                    }
                }
            }
            paint.IsComplete = complete;
            result.Add(paint);
        }
        // The next pages' previews, so that scrolling shows something at once.
        if (visible.Count > 0)
        {
            int last = visible[^1], first = visible[0];
            for (int i = last + 1; i <= Math.Min(PageCount - 1, last + 2); i++)
                RequestPreview(i, ref priority);
            if (first > 0)
                RequestPreview(first - 1, ref priority);
        }
        RequestThumbnails(ref priority);
        _renderer.EndRequests();
        return result;
    }

    private void RequestPreview(int page, ref int priority)
    {
        PdfTileKey key = PreviewKey(page);
        PdfTile? t = _renderer.Get(key);
        if (t == null || t.Version != _pageVersions[page])
            _renderer.Request(key, _pageVersions[page], priority++);
    }

    private PdfTileKey PreviewKey(int page)
    {
        // Small enough to render quickly (about 400 pixels on the long side).
        PdfSize size = _pageSizes[page];
        double scale = 400 / Math.Max(size.Width, size.Height);
        (int w, int h) = PdfRenderer.GetPixelSize(_document!.GetPage(page), scale, _rotation);
        return new PdfTileKey(page, PdfTileKind.Preview, PdfTileKey.ToScaleKey(scale), _rotation, 0, 0, w, h);
    }

    // ---- thumbnails ----

    private readonly HashSet<int> _thumbnailRequests = new();
    private int _thumbnailSize = 160;

    /// <summary>
    /// The thumbnail of a page (device pixels, at most <paramref name="maxSize"/> on its long side), or null while it is
    /// being rendered (<see cref="ThumbnailRendered"/> is raised when it is ready).
    /// </summary>
    public PdfTile? GetThumbnail(int pageIndex, int maxSize)
    {
        if (_document == null || pageIndex < 0 || pageIndex >= PageCount)
            return null;
        _thumbnailSize = maxSize;
        PdfTileKey key = ThumbnailKey(pageIndex, maxSize);
        PdfTile? tile = _renderer.Get(key);
        if (tile == null || tile.Version != _pageVersions[pageIndex])
        {
            if (_thumbnailRequests.Add(pageIndex))
            {
                // Rendered after the view's tiles: the request list is renewed by the next paint.
                _renderer.Request(key, _pageVersions[pageIndex], int.MaxValue - 1000 + _thumbnailRequests.Count);
                _renderer.EndRequests();
                RequestInvalidate();
            }
        }
        else
        {
            _thumbnailRequests.Remove(pageIndex);
        }
        return tile;
    }

    private PdfTileKey ThumbnailKey(int page, int maxSize)
    {
        PdfSize size = _pageSizes[page];
        bool swap = (_rotation & 1) == 1;
        double w = swap ? size.Height : size.Width, h = swap ? size.Width : size.Height;
        double scale = maxSize / Math.Max(w, h);
        (int pw, int ph) = PdfRenderer.GetPixelSize(_document!.GetPage(page), scale, _rotation);
        return new PdfTileKey(page, PdfTileKind.Thumbnail, PdfTileKey.ToScaleKey(scale), _rotation, 0, 0, pw, ph);
    }

    private void RequestThumbnails(ref int priority)
    {
        foreach (int page in _thumbnailRequests)
        {
            if (page < PageCount)
                _renderer.Request(ThumbnailKey(page, _thumbnailSize), _pageVersions[page], 100000 + priority++);
        }
    }

    public void Dispose()
    {
        if (_document != null)
            Detach(_document);
        _renderer.Dispose();
    }
}
