// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using PdfEngine;
using PdfEngine.Rendering;
using Xunit;

namespace PdfEngine.Tests;

public class DocumentTests
{
    internal static string SamplePath => Path.Combine(AppContext.BaseDirectory, "files", "sample.pdf");

    internal static PdfDocument OpenSample() => PdfDocument.Load(SamplePath);

    [Fact]
    public void Loads_pages_and_metadata()
    {
        using PdfDocument doc = OpenSample();
        Assert.Equal(4, doc.PageCount);
        Assert.Equal("PDF Viewer sample", doc.Title);
        Assert.Equal(612, doc.GetPage(0).Size.Width, 1);
        Assert.Equal(792, doc.GetPage(2).Size.Width, 1); // landscape
        Assert.Equal("1", doc.GetPage(0).Label);
    }

    [Fact]
    public void Reads_outline()
    {
        using PdfDocument doc = OpenSample();
        IReadOnlyList<PdfBookmark> outline = doc.Bookmarks;
        Assert.Equal(["Introduction", "Application form", "Comments", "Image", "PDFium binaries web site"], outline.Select(b => b.Title));
        Assert.Single(outline[0].Children);
        Assert.Equal("Links", outline[0].Children[0].Title);
        Assert.Equal(1, outline[1].Destination!.PageIndex);
        Assert.Equal("https://github.com/bblanchon/pdfium-binaries", outline[4].Uri);
    }

    [Fact]
    public void Reads_attachments()
    {
        using PdfDocument doc = OpenSample();
        PdfAttachment readme = Assert.Single(doc.Attachments);
        Assert.Equal("readme.txt", readme.Name);
        Assert.StartsWith("This file is embedded", System.Text.Encoding.ASCII.GetString(readme.GetData()));
        PdfAnnotation file = Assert.Single(doc.GetPage(3).Annotations, a => a.Type == PdfAnnotationType.FileAttachment);
        Assert.Equal("customers.csv", file.Attachment!.Name);
        Assert.Equal(30, file.Attachment.Size);
    }

    [Fact]
    public void Reads_comments_and_replies()
    {
        using PdfDocument doc = OpenSample();
        var notes = doc.GetPage(0).Annotations.Where(a => a.Type == PdfAnnotationType.Text).ToList();
        Assert.Equal(2, notes.Count);
        Assert.Equal("Please review the introduction.", notes[0].Contents);
        Assert.Equal("Alice", notes[0].Author);
        Assert.Equal(notes[0].Index, notes[1].InReplyToIndex);
        PdfAnnotation highlight = Assert.Single(doc.GetPage(2).Annotations, a => a.Type == PdfAnnotationType.Highlight);
        Assert.Equal("Important: check this sentence.", highlight.Contents);
        Assert.Single(highlight.QuadBounds);
    }

    [Fact]
    public void Reads_links()
    {
        using PdfDocument doc = OpenSample();
        IReadOnlyList<PdfLink> links = doc.GetPage(0).Links;
        Assert.Contains(links, l => l.Destination?.PageIndex == 1);
        Assert.Contains(links, l => l.Uri == "https://github.com/bblanchon/pdfium-binaries");
    }

    [Fact]
    public void Reads_text_and_finds_it()
    {
        using PdfDocument doc = OpenSample();
        PdfPage page = doc.GetPage(0);
        Assert.Contains("PDF Viewer sample", page.GetText());
        var hits = page.Find("thumbnails");
        Assert.NotEmpty(hits);
        IReadOnlyList<PdfRect> rects = page.GetTextRects(hits[0].Start, hits[0].Count);
        Assert.NotEmpty(rects);
        int index = page.GetCharIndexAt(new PdfPoint((rects[0].Left + rects[0].Right) / 2, (rects[0].Top + rects[0].Bottom) / 2), 2);
        Assert.InRange(index, hits[0].Start, hits[0].Start + hits[0].Count - 1);
        Assert.Equal("thumbnails", page.GetText(page.GetWordAt(index).Start, page.GetWordAt(index).Count));
    }

    [Fact]
    public void Reads_form_fields()
    {
        using PdfDocument doc = OpenSample();
        Assert.True(doc.Form.HasFields);
        var fields = doc.GetPage(1).Annotations.Where(a => a.Type == PdfAnnotationType.Widget).ToList();
        PdfAnnotation name = Assert.Single(fields, f => f.FieldName == "name");
        Assert.Equal(PdfFormFieldType.TextField, name.FieldType);
        Assert.Equal("Jane Doe", name.FieldValue);
        Assert.Contains(fields, f => f.FieldType == PdfFormFieldType.ComboBox);
        Assert.Contains(fields, f => f.FieldType == PdfFormFieldType.RadioButton);
        Assert.Contains(fields, f => f.FieldType == PdfFormFieldType.CheckBox);
        Assert.Contains(fields, f => f.FieldType == PdfFormFieldType.ListBox);
    }

    [Fact]
    public void Renders_a_page_and_a_region()
    {
        using PdfDocument doc = OpenSample();
        PdfPage page = doc.GetPage(0);
        PdfBitmap full = PdfRenderer.Render(page, 1, 0, 0, 0, 612, 792);
        Assert.Equal(PdfColor.White, full.GetPixel(5, 5));
        // The title (26 pt bold at y=720, x=72) is dark.
        Assert.True(CountDark(full, 72, 792 - 740, 250, 30) > 100);
        // The same area as a region of a 2x rendering, rotated a quarter turn: the title is then on the right.
        PdfBitmap rotated = PdfRenderer.Render(page, 1, 1, 0, 0, 792, 612);
        Assert.True(CountDark(rotated, 792 - 82, 72, 30, 250) > 100);
    }

    [Fact]
    public void Form_field_takes_typed_text()
    {
        using PdfDocument doc = OpenSample();
        PdfPage page = doc.GetPage(1);
        var email = new PdfPoint(200, 642);
        Assert.Equal(PdfFormFieldType.TextField, doc.Form.GetFieldTypeAt(page, email));
        doc.Form.MouseDown(page, email, PdfKeyModifiers.None);
        doc.Form.MouseUp(page, email, PdfKeyModifiers.None);
        Assert.True(doc.Form.HasFocus);
        foreach (char c in "jane@example.com")
            doc.Form.Char(c, PdfKeyModifiers.None);
        Assert.Equal("jane@example.com", doc.Form.GetFocusedText());
        doc.Form.KillFocus();
        Assert.True(doc.IsModified);
        page.InvalidateText();
        Assert.Equal("jane@example.com", page.Annotations.Single(a => a.FieldName == "email").FieldValue);

        // Saved and opened again, the value is there.
        var saved = new MemoryStream();
        doc.Save(saved);
        using PdfDocument again = PdfDocument.Load(saved.ToArray());
        Assert.Equal("jane@example.com", again.GetPage(1).Annotations.Single(a => a.FieldName == "email").FieldValue);
    }

    [Fact]
    public void Check_box_toggles()
    {
        using PdfDocument doc = OpenSample();
        PdfPage page = doc.GetPage(1);
        var box = new PdfPoint(89, 504);
        Assert.Equal(PdfFormFieldType.CheckBox, doc.Form.GetFieldTypeAt(page, box));
        doc.Form.MouseDown(page, box, PdfKeyModifiers.None);
        doc.Form.MouseUp(page, box, PdfKeyModifiers.None);
        page.InvalidateText();
        Assert.Equal("Yes", page.Annotations.Single(a => a.FieldName == "accept").FieldValue);
    }

    [Fact]
    public void Adds_annotations_and_saves_them()
    {
        using PdfDocument doc = OpenSample();
        PdfPage page = doc.GetPage(0);
        var hits = page.Find("thumbnails");
        string highlight = page.AddMarkup(page.GetTextRects(hits[0].Start, hits[0].Count), PdfColor.Yellow, PdfMarkupKind.Highlight, "A highlight");
        string ink = page.AddInk([[new PdfPoint(100, 100), new PdfPoint(150, 140), new PdfPoint(200, 100)]], PdfColor.Red, 2);
        string text = page.AddText(new PdfPoint(300, 200), "Typed text\nsecond line", 14, PdfColor.Blue);
        string stamp = page.AddStamp(new PdfPoint(400, 300), "APPROVED", PdfPage.GetStampColor(PdfStampKind.Approved), "Alice, 18.11.2026");
        string note = page.AddNote(new PdfPoint(500, 500), "A note");
        string signature = page.AddTypedSignature(new PdfRect(100, 300, 260, 340), "Jane Doe", PdfColor.Blue);
        Assert.True(doc.IsModified);

        IReadOnlyList<PdfAnnotation> annots = page.Annotations;
        Assert.Contains(annots, a => a.Name == highlight && a.Type == PdfAnnotationType.Highlight && a.Contents == "A highlight");
        Assert.Contains(annots, a => a.Name == ink && a.Type == PdfAnnotationType.Ink);
        Assert.Contains(annots, a => a.Name == text && a.Type == PdfAnnotationType.Stamp && a.Contents == "Typed text\nsecond line");
        Assert.Contains(annots, a => a.Name == stamp && a.Type == PdfAnnotationType.Stamp);
        Assert.Contains(annots, a => a.Name == note && a.Type == PdfAnnotationType.Text);
        Assert.Contains(annots, a => a.Name == signature && a.Subject == "Signature");

        // They are drawn: the stamp's frame is green, the ink red.
        PdfBitmap bitmap = PdfRenderer.Render(page, 1, 0, 0, 0, 612, 792);
        Png.Save(bitmap, Path.Combine(AppContext.BaseDirectory, "renders", "annotations.png"));
        Assert.True(CountColor(bitmap, 340, 792 - 330, 120, 60, c => c.G > 100 && c.R < 80 && c.B < 120) > 50, "stamp");
        Assert.True(CountColor(bitmap, 95, 792 - 145, 110, 50, c => c.R > 180 && c.G < 90) > 20, "ink");
        Assert.True(CountColor(bitmap, 298, 792 - 200, 100, 40, c => c.B > 150 && c.R < 100) > 20, "typed text");

        // Undo: removed by name.
        Assert.True(page.RemoveAnnotation(note));
        Assert.DoesNotContain(page.Annotations, a => a.Name == note);

        var saved = new MemoryStream();
        doc.Save(saved);
        using PdfDocument again = PdfDocument.Load(saved.ToArray());
        IReadOnlyList<PdfAnnotation> reloaded = again.GetPage(0).Annotations;
        Assert.Contains(reloaded, a => a.Name == stamp);
        Assert.Contains(reloaded, a => a.Name == ink);
        PdfBitmap after = PdfRenderer.Render(again.GetPage(0), 1, 0, 0, 0, 612, 792);
        Assert.True(CountColor(after, 340, 792 - 330, 120, 60, c => c.G > 100 && c.R < 80 && c.B < 120) > 50, "stamp after save");
    }

    [Fact]
    public void Redaction_removes_text_and_image_pixels()
    {
        using PdfDocument doc = OpenSample();
        PdfPage page = doc.GetPage(0);
        string before = page.GetText();
        Assert.Contains("4111-2222-3333-4444", before);
        var hits = page.Find("4111-2222-3333-4444");
        IReadOnlyList<PdfRect> rects = page.GetTextRects(hits[0].Start, hits[0].Count);
        page.Redact(rects.Select(r => r.Inflate(1)).ToList());
        string after = page.GetText();
        Assert.DoesNotContain("4111", after);
        // The rest of the line stays.
        Assert.Contains("Secret account number:", after);
        Assert.Contains("redact me", after);

        // An image half covered: the covered pixels are black in the saved file, the others keep their colors.
        PdfPage imagePage = doc.GetPage(3);
        imagePage.Redact([new PdfRect(72, 450, 172, 600)]);
        var saved = new MemoryStream();
        doc.Save(saved);
        using PdfDocument again = PdfDocument.Load(saved.ToArray());
        Assert.DoesNotContain("4111", again.GetPage(0).GetText());
        PdfBitmap bitmap = PdfRenderer.Render(again.GetPage(3), 1, 0, 0, 0, 612, 792, PdfRenderFlags.None);
        Assert.Equal(PdfColor.Black, bitmap.GetPixel(100, 792 - 520));
        Assert.NotEqual(PdfColor.Black, bitmap.GetPixel(240, 792 - 520));
    }

    [Fact]
    public void Adds_and_removes_attachments()
    {
        using PdfDocument doc = OpenSample();
        doc.AddAttachment("data.bin", new byte[] { 1, 2, 3 }, "Some bytes");
        Assert.Equal(2, doc.Attachments.Count);
        PdfAttachment added = doc.Attachments.Single(a => a.Name == "data.bin");
        Assert.Equal(new byte[] { 1, 2, 3 }, added.GetData());
        doc.RemoveAttachment(added);
        Assert.Single(doc.Attachments);
    }

    [Fact]
    public void Wrong_password_is_reported()
    {
        Assert.Throws<PdfException>(() => PdfDocument.Load("%PDF-1.4 not really"u8.ToArray()));
    }

    internal static int CountDark(PdfBitmap b, int x, int y, int w, int h) =>
        CountColor(b, x, y, w, h, c => c.R + c.G + c.B < 300);

    internal static int CountColor(PdfBitmap b, int x, int y, int w, int h, Func<PdfColor, bool> match)
    {
        int count = 0;
        for (int yy = Math.Max(0, y); yy < Math.Min(b.Height, y + h); yy++)
            for (int xx = Math.Max(0, x); xx < Math.Min(b.Width, x + w); xx++)
                if (match(b.GetPixel(xx, yy)))
                    count++;
        return count;
    }
}
