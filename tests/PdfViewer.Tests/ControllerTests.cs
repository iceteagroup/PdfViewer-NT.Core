// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using PdfEngine;
using PdfEngine.Rendering;
using Xunit;

namespace PdfEngine.Tests;

/// <summary>A host without UI: posted actions run when the test pumps them.</summary>
internal sealed class TestHost : IPdfViewHost
{
    private readonly Queue<Action> _queue = new();
    private readonly int _thread = Environment.CurrentManagedThreadId;
    public int Invalidations;

    public void Post(Action action)
    {
        lock (_queue)
            _queue.Enqueue(action);
    }

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _thread;

    public void Invalidate() => Invalidations++;

    /// <summary>Runs posted actions until <paramref name="done"/> or the timeout.</summary>
    public void Pump(Func<bool> done, int timeoutMs = 10000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && watch.ElapsedMilliseconds < timeoutMs)
        {
            Action? a = null;
            lock (_queue)
                _queue.TryDequeue(out a);
            if (a != null)
                a();
            else
                Thread.Sleep(5);
        }
    }
}

public class ControllerTests
{
    private static (PdfViewController View, TestHost Host, PdfDocument Doc) Open(double width = 800, double height = 600)
    {
        var host = new TestHost();
        var view = new PdfViewController(host) { ViewportSize = new ViewSize(width, height) };
        PdfDocument doc = DocumentTests.OpenSample();
        view.Document = doc;
        return (view, host, doc);
    }

    [Fact]
    public void Fit_width_lays_pages_out_continuously()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            Assert.Equal(PdfZoomMode.FitWidth, view.ZoomMode);
            // The widest page (landscape, 792 pt) fills 800 - 2 * 12 units.
            Assert.Equal((800 - 24) / (792 * 96 / 72.0), view.Zoom, 3);
            ViewRect p0 = view.GetPageBounds(0), p1 = view.GetPageBounds(1);
            Assert.Equal(12, p0.Y, 3);
            Assert.Equal(p0.Bottom + 10, p1.Y, 3);
            Assert.True(view.ExtentHeight > 3.5 * p0.Height);
            Assert.Equal(0, view.CurrentPageIndex);
        }
    }

    [Fact]
    public void Coordinates_round_trip_with_rotation()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            foreach (int rotation in new[] { 0, 90, 180, 270 })
            {
                view.Rotation = rotation;
                var p = new PdfPoint(100, 700);
                ViewPoint v = view.PageToView(0, p);
                PdfPoint back = view.ViewToPage(0, v);
                Assert.Equal(p.X, back.X, 3);
                Assert.Equal(p.Y, back.Y, 3);
                Assert.True(view.GetPageBounds(0).Inflate(1).Contains(v), $"rotation {rotation}");
            }
            // At 0°, the top-left corner of the page is the top-left corner of its bounds.
            view.Rotation = 0;
            ViewPoint corner = view.PageToView(0, new PdfPoint(0, 792));
            Assert.Equal(view.GetPageBounds(0).X, corner.X, 3);
            Assert.Equal(view.GetPageBounds(0).Y, corner.Y, 3);
            // At 90°, it is the top-right corner.
            view.Rotation = 90;
            corner = view.PageToView(0, new PdfPoint(0, 792));
            Assert.Equal(view.GetPageBounds(0).Right, corner.X, 3);
            Assert.Equal(view.GetPageBounds(0).Y, corner.Y, 3);
        }
    }

    [Fact]
    public void Navigation_and_history()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            view.GoToPage(2);
            Assert.Equal(2, view.CurrentPageIndex);
            view.GoToPage(3);
            Assert.Equal(3, view.CurrentPageIndex);
            Assert.True(view.CanGoBack);
            view.GoBack();
            Assert.Equal(2, view.CurrentPageIndex);
            view.GoForward();
            Assert.Equal(3, view.CurrentPageIndex);
            view.Layout = PdfPageLayout.SinglePage;
            Assert.Equal(3, view.CurrentPageIndex);
            Assert.True(view.GetPageBounds(2).IsEmpty);
            view.PreviousPage();
            Assert.Equal(2, view.CurrentPageIndex);
            Assert.False(view.GetPageBounds(2).IsEmpty);
        }
    }

    [Fact]
    public void Two_page_layout_puts_the_cover_alone()
    {
        (PdfViewController view, _, PdfDocument doc) = Open(1200, 800);
        using (doc)
        using (view)
        {
            view.Layout = PdfPageLayout.TwoPageContinuous;
            ViewRect p0 = view.GetPageBounds(0), p1 = view.GetPageBounds(1), p2 = view.GetPageBounds(2);
            Assert.True(p1.Y > p0.Bottom);
            Assert.True(p2.X > p1.Right - 1);
            Assert.True(p0.X > p1.X + 1, "the cover is on the right half");
        }
    }

    [Fact]
    public void Renders_tiles_in_the_background()
    {
        (PdfViewController view, TestHost host, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            IReadOnlyList<PdfPaintPage> pages = view.GetPaintPages();
            Assert.NotEmpty(pages);
            Assert.False(pages[0].IsComplete);
            host.Pump(() => view.GetPaintPages().All(p => p.IsComplete));
            pages = view.GetPaintPages();
            Assert.All(pages, p => Assert.True(p.IsComplete));
            PdfPaintPage first = pages[0];
            Assert.NotNull(first.Preview);
            Assert.NotEmpty(first.Tiles);
            // The tiles cover the visible part of the page.
            double covered = first.Tiles.Sum(t => t.Bounds.Intersect(new ViewRect(0, 0, 800, 600)).Width * t.Bounds.Intersect(new ViewRect(0, 0, 800, 600)).Height);
            ViewRect visible = first.Bounds.Intersect(new ViewRect(0, 0, 800, 600));
            Assert.Equal(visible.Width * visible.Height, covered, 0);
        }
    }

    [Fact]
    public void Selects_text_by_dragging_and_copies_it()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            PdfPage page = doc.GetPage(0);
            var hit = page.Find("PDFium renders this page")[0];
            IReadOnlyList<PdfRect> rects = page.GetTextRects(hit.Start, hit.Count);
            PdfRect r = rects[0];
            ViewPoint from = view.PageToView(0, new PdfPoint(r.Left + 0.5, (r.Top + r.Bottom) / 2));
            ViewPoint to = view.PageToView(0, new PdfPoint(r.Right - 0.5, (r.Top + r.Bottom) / 2));
            view.PointerDown(from, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerMove(to, PdfKeyModifiers.None, true);
            view.PointerUp(to, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.True(view.HasSelection);
            Assert.Equal("PDFium renders this page", view.Copy());
            Assert.Contains(view.GetOverlays(), o => o.Kind == PdfOverlayKind.Fill);

            // Double click: a word.
            view.PointerDown(from, PdfPointerButton.Left, PdfKeyModifiers.None, clickCount: 2);
            view.PointerUp(from, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.Equal("PDFium", view.SelectedText);
        }
    }

    [Fact]
    public void Highlight_tool_marks_the_dragged_text_and_undo_removes_it()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            PdfPage page = doc.GetPage(0);
            var hit = page.Find("PDFium renders")[0];
            PdfRect r = page.GetTextRects(hit.Start, hit.Count)[0];
            int before = page.Annotations.Count;
            view.Tool = PdfTool.Highlight;
            ViewPoint from = view.PageToView(0, new PdfPoint(r.Left + 0.5, (r.Top + r.Bottom) / 2));
            ViewPoint to = view.PageToView(0, new PdfPoint(r.Right - 0.5, (r.Top + r.Bottom) / 2));
            view.PointerDown(from, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerMove(to, PdfKeyModifiers.None, true);
            view.PointerUp(to, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.Equal(before + 1, page.Annotations.Count);
            Assert.Equal(PdfAnnotationType.Highlight, page.Annotations[^1].Type);
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal(before, page.Annotations.Count);
            view.Redo();
            Assert.Equal(before + 1, page.Annotations.Count);
        }
    }

    [Fact]
    public void Ink_stamp_note_and_signature_tools()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            PdfPage page = doc.GetPage(0);
            int before = page.Annotations.Count;
            view.Tool = PdfTool.Ink;
            ViewRect b = view.GetPageBounds(0);
            var p1 = new ViewPoint(b.X + 100, b.Y + 400);
            view.PointerDown(p1, PdfPointerButton.Left, PdfKeyModifiers.None);
            for (int i = 1; i <= 10; i++)
                view.PointerMove(new ViewPoint(p1.X + i * 10, p1.Y + (i % 2) * 10), PdfKeyModifiers.None, true);
            Assert.Contains(view.GetOverlays(), o => o.Kind == PdfOverlayKind.Polyline);
            view.PointerUp(new ViewPoint(p1.X + 100, p1.Y), PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.Equal(PdfAnnotationType.Ink, page.Annotations[^1].Type);

            view.Tool = PdfTool.Stamp;
            view.StampKind = PdfStampKind.Draft;
            var p2 = new ViewPoint(b.X + 300, b.Y + 500);
            view.PointerDown(p2, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerUp(p2, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.Equal(PdfAnnotationType.Stamp, page.Annotations[^1].Type);
            Assert.StartsWith("DRAFT", page.Annotations[^1].Contents);

            view.Tool = PdfTool.Note;
            PdfTextInputRequest? request = null;
            view.TextInputRequested += (_, r) => request = r;
            view.PointerDown(p2, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerUp(p2, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.NotNull(request);
            Assert.Equal(PdfTextInputKind.Note, request!.Kind);
            view.CompleteTextInput(request, "Looks good");
            Assert.Equal("Looks good", page.Annotations[^1].Contents);

            view.Tool = PdfTool.Signature;
            (int, PdfRect)? asked = null;
            view.SignatureRequested += (_, a) => asked = a;
            view.PointerDown(p1, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerUp(p1, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.NotNull(asked);
            view.Signature = PdfSignature.FromStrokes([[new PdfPoint(0, 10), new PdfPoint(20, 0), new PdfPoint(40, 10)]]);
            view.PlaceSignature(asked!.Value.Item1, asked.Value.Item2);
            Assert.Equal("Signature", page.Annotations[^1].Subject);
            Assert.Equal(before + 4, page.Annotations.Count);
        }
    }

    [Fact]
    public void Redact_tool_marks_and_applies()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            PdfPage page = doc.GetPage(0);
            var hit = page.Find("4111-2222-3333-4444")[0];
            PdfRect r = page.GetTextRects(hit.Start, hit.Count)[0].Inflate(1);
            view.Tool = PdfTool.Redact;
            ViewRect v = view.PageToView(0, r);
            view.PointerDown(new ViewPoint(v.Left, v.Top), PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerMove(new ViewPoint(v.Right, v.Bottom), PdfKeyModifiers.None, true);
            view.PointerUp(new ViewPoint(v.Right, v.Bottom), PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.Single(view.PendingRedactions);
            Assert.Contains("4111", page.GetText());
            view.ApplyRedactions();
            Assert.Empty(view.PendingRedactions);
            Assert.DoesNotContain("4111", page.GetText());
        }
    }

    [Fact]
    public void Search_finds_results_and_moves_through_them()
    {
        (PdfViewController view, TestHost host, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            view.Search("viewer");
            host.Pump(() => !view.IsSearching);
            Assert.True(view.SearchResults.Count >= 4);
            Assert.Equal(0, view.CurrentSearchIndex);
            view.FindNext();
            Assert.Equal(1, view.CurrentSearchIndex);
            view.FindPrevious();
            view.FindPrevious();
            Assert.Equal(view.SearchResults.Count - 1, view.CurrentSearchIndex);
            Assert.Equal(view.SearchResults[^1].PageIndex, view.CurrentPageIndex);
        }
    }

    [Fact]
    public void Form_field_gets_keyboard_input_through_the_view()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            view.GoToPage(1);
            ViewPoint field = view.PageToView(1, new PdfPoint(200, 642));
            view.PointerDown(field, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerUp(field, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.True(view.IsTextFieldFocused);
            foreach (char c in "hi")
                Assert.True(view.Char(c, PdfKeyModifiers.None));
            Assert.True(view.KeyDown(0x41, PdfKeyModifiers.Control));
            Assert.Equal("hi", view.Copy());
            Assert.True(view.KeyDown(0x1B, PdfKeyModifiers.None));
            Assert.False(view.IsFormFieldFocused);
        }
    }

    [Fact]
    public void Links_navigate_inside_the_document()
    {
        (PdfViewController view, _, PdfDocument doc) = Open();
        using (doc)
        using (view)
        {
            PdfLink link = doc.GetPage(0).Links.First(l => l.Destination != null);
            ViewPoint at = view.PageToView(0, new PdfPoint((link.Bounds.Left + link.Bounds.Right) / 2, (link.Bounds.Top + link.Bounds.Bottom) / 2));
            Assert.Equal(PdfCursor.Arrow, view.Cursor);
            view.PointerMove(at, PdfKeyModifiers.None);
            Assert.Equal(PdfCursor.Hand, view.Cursor);
            view.PointerDown(at, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerUp(at, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.Equal(1, view.CurrentPageIndex);

            string? opened = null;
            view.LinkClicked += (_, e) => opened = e.Uri;
            view.GoToPage(0);
            PdfLink web = doc.GetPage(0).Links.First(l => l.Uri != null);
            at = view.PageToView(0, new PdfPoint((web.Bounds.Left + web.Bounds.Right) / 2, (web.Bounds.Top + web.Bounds.Bottom) / 2));
            view.PointerDown(at, PdfPointerButton.Left, PdfKeyModifiers.None);
            view.PointerUp(at, PdfPointerButton.Left, PdfKeyModifiers.None);
            Assert.Equal("https://github.com/bblanchon/pdfium-binaries", opened);
        }
    }
}

public class KeyboardTests
{
    [Fact]
    public void Focused_field_stays_visible_when_the_viewport_shrinks()
    {
        var host = new TestHost();
        using var view = new PdfViewController(host) { ViewportSize = new ViewSize(400, 800) };
        using PdfDocument doc = DocumentTests.OpenSample();
        view.Document = doc;
        view.GoToPage(1);
        // The comments field, low on the form page.
        ViewPoint field = view.PageToView(1, new PdfPoint(300, 340));
        view.PointerDown(field, PdfPointerButton.Left, PdfKeyModifiers.None);
        view.PointerUp(field, PdfPointerButton.Left, PdfKeyModifiers.None);
        Assert.True(view.IsTextFieldFocused);
        // An on-screen keyboard takes the lower half.
        view.ViewportSize = new ViewSize(400, 150);
        PdfRect bounds = doc.Form.FocusedFieldBounds!.Value;
        ViewRect shown = view.PageToView(1, bounds);
        Assert.True(shown.Top >= 0 && shown.Bottom <= 150 + 1, $"field top at {shown.Top}");
    }

    [Fact]
    public void Text_input_and_backspace_reach_the_focused_field()
    {
        var host = new TestHost();
        using var view = new PdfViewController(host) { ViewportSize = new ViewSize(800, 600) };
        using PdfDocument doc = DocumentTests.OpenSample();
        view.Document = doc;
        view.GoToPage(1);
        ViewPoint field = view.PageToView(1, new PdfPoint(200, 642));
        view.PointerDown(field, PdfPointerButton.Left, PdfKeyModifiers.None);
        view.PointerUp(field, PdfPointerButton.Left, PdfKeyModifiers.None);
        Assert.True(view.InputText("jane@exampl"));
        Assert.True(view.InputText("e.com"));
        Assert.Equal("jane@example.com", doc.Form.GetFocusedText());
        // The on-screen keyboard's backspace (a character for PDFium).
        view.Char('\b', PdfKeyModifiers.None);
        view.Char('\b', PdfKeyModifiers.None);
        Assert.Equal("jane@example.c", doc.Form.GetFocusedText());
    }

    [Fact]
    public void Backspace_key_deletes_once_with_or_without_a_character()
    {
        var host = new TestHost();
        using var view = new PdfViewController(host) { ViewportSize = new ViewSize(800, 600) };
        using PdfDocument doc = DocumentTests.OpenSample();
        view.Document = doc;
        view.GoToPage(1);
        ViewPoint field = view.PageToView(1, new PdfPoint(200, 642));
        view.PointerDown(field, PdfPointerButton.Left, PdfKeyModifiers.None);
        view.PointerUp(field, PdfPointerButton.Left, PdfKeyModifiers.None);
        view.InputText("abcd");
        // WPF: the key alone.
        view.KeyDown(0x08, PdfKeyModifiers.None);
        Assert.Equal("abc", doc.Form.GetFocusedText());
        // WinForms: the key, then the character of KeyPress.
        view.KeyDown(0x08, PdfKeyModifiers.None);
        view.Char('\b', PdfKeyModifiers.None);
        Assert.Equal("ab", doc.Form.GetFocusedText());
        // An on-screen keyboard: the character alone, also right after a key alone (WPF's Backspace key, then the
        // keyboard's): not skipped once other input came between.
        view.KeyDown(0x08, PdfKeyModifiers.None);
        Assert.Equal("a", doc.Form.GetFocusedText());
        view.InputText("xy");
        view.Char('\b', PdfKeyModifiers.None);
        Assert.Equal("ax", doc.Form.GetFocusedText());
    }
}

public class ChromeTests
{
    [Fact]
    public void Every_built_in_icon_parses_inside_its_grid()
    {
        foreach (PdfIcon icon in Enum.GetValues<PdfIcon>())
        {
            PdfIconData data = PdfIconSet.Default(icon);
            foreach (PdfIconLayer layer in data.Layers)
            {
                Assert.NotEmpty(layer.Segments);
                Assert.Equal(PdfIconSegmentKind.Move, layer.Segments[0].Kind);
                foreach (PdfIconSegment s in layer.Segments)
                {
                    Assert.InRange(s.X3, 0, 24);
                    Assert.InRange(s.Y3, 0, 24);
                }
            }
        }
    }

    [Fact]
    public void Path_parser_handles_relative_commands_compact_arc_flags_and_arcs()
    {
        // "a1.5 1.5 0 013 0": the flags written without separators, as SVG minifiers do.
        var segments = PdfIconPath.Parse("M8 6.5a1.5 1.5 0 013 0v2h-1z");
        Assert.Equal(PdfIconSegmentKind.Move, segments[0].Kind);
        Assert.Contains(segments, s => s.Kind == PdfIconSegmentKind.Cubic);
        PdfIconSegment arcEnd = segments[segments.Count - 4];
        Assert.Equal(11, arcEnd.X3, 6);
        Assert.Equal(6.5, arcEnd.Y3, 6);
        Assert.Equal(PdfIconSegmentKind.Close, segments[^1].Kind);
        // A half circle of radius 1.5 bulges up to y = 5.
        double minY = segments.Where(s => s.Kind == PdfIconSegmentKind.Cubic).Min(s => Math.Min(s.Y1, s.Y2));
        Assert.InRange(minY, 4.8, 5.1);
        Assert.Throws<FormatException>(() => PdfIconPath.Parse("M1 2 L"));
        Assert.Throws<FormatException>(() => PdfIconPath.Parse("1 2"));
    }

    [Fact]
    public void Icons_and_strings_can_be_replaced()
    {
        var icons = new PdfIconSet();
        int changed = 0;
        icons.Changed += (_, _) => changed++;
        var custom = PdfIconData.FromSvgPath("M4 12h16");
        icons[PdfIcon.Save] = custom;
        Assert.Same(custom, icons[PdfIcon.Save]);
        icons.Reset(PdfIcon.Save);
        Assert.Same(PdfIconSet.Default(PdfIcon.Save), icons[PdfIcon.Save]);
        Assert.Equal(2, changed);
        Assert.Throws<FormatException>(() => icons[PdfIcon.Print] = PdfIconData.FromSvgPath("M1"));

        var strings = new PdfViewerStrings();
        Assert.Equal("Annotate", strings["Mode.Annotate"]);
        strings["Mode.Annotate"] = "Kommentieren";
        Assert.Equal("Kommentieren", strings["Mode.Annotate"]);
        Assert.Equal("Own text", strings.Get("Dialog.Unknown", "Own text"));
    }

    [Fact]
    public void Mode_and_tool_follow_each_other()
    {
        using var view = new PdfViewController(new TestHost());
        Assert.Equal(PdfViewerMode.View, view.Mode);
        view.Mode = PdfViewerMode.Redact;
        Assert.Equal(PdfTool.Redact, view.Tool);
        view.Mode = PdfViewerMode.Annotate;
        Assert.Equal(PdfTool.Select, view.Tool);
        view.Tool = PdfTool.Signature;
        Assert.Equal(PdfViewerMode.FillAndSign, view.Mode);
        view.Tool = PdfTool.Text; // in Fill & Sign too: the mode stays
        Assert.Equal(PdfViewerMode.FillAndSign, view.Mode);
        view.Tool = PdfTool.Ink;
        Assert.Equal(PdfViewerMode.Annotate, view.Mode);
        view.Mode = PdfViewerMode.View;
        Assert.Equal(PdfTool.Select, view.Tool);
    }

    [Fact]
    public void Toolbar_options_report_changes()
    {
        var options = new PdfToolbarOptions();
        int changed = 0;
        options.Changed += (_, _) => changed++;
        Assert.True(options.HasModes);
        options.Modes = PdfModes.None;
        Assert.False(options.HasModes);
        options.Features &= ~PdfFeatures.Print;
        Assert.False(options.Has(PdfFeatures.Print));
        Assert.True(options.Has(PdfFeatures.Search));
        options.AddMode("review", "Review", null, PdfToolbarItem.ForTool(PdfTool.Highlight));
        Assert.True(options.HasModes);
        options.Items.Add(new PdfToolbarItem { Id = "send", Text = "Send", Icon = PdfIconData.FromSvgPath("M4 12h16") });
        Assert.Equal(4, changed);
    }
}
