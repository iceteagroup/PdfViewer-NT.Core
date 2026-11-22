// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using PdfEngine.Interop;

namespace PdfEngine;

/// <summary>The predefined stamps of the editing toolbar.</summary>
public enum PdfStampKind
{
    Approved, Rejected, Draft, Confidential, Final, Reviewed, ForComment, NotApproved, Void, Custom,
}

/// <summary>The kinds of text markup annotations.</summary>
public enum PdfMarkupKind
{
    Highlight = PdfAnnotationType.Highlight,
    Underline = PdfAnnotationType.Underline,
    StrikeOut = PdfAnnotationType.StrikeOut,
    Squiggly = PdfAnnotationType.Squiggly,
}

// Editing: annotations (markup, ink, notes, stamps, typed text, signatures), redaction and flattening. Each method
// changes the document in memory; PdfDocument.Save writes it. Annotations made here get a unique name (/NM) so that
// RemoveAnnotation can find them again (undo).
public sealed unsafe partial class PdfPage
{
    /// <summary>The author written into the annotations created by the editing methods (/T).</summary>
    public static string DefaultAuthor { get; set; } = Environment.UserName;

    /// <summary>Adds a text markup annotation (highlight, underline, strikeout, squiggly) over areas of text.</summary>
    /// <returns>The unique name of the annotation.</returns>
    public string AddMarkup(IReadOnlyList<PdfRect> areas, PdfColor color, PdfMarkupKind kind = PdfMarkupKind.Highlight, string? contents = null)
    {
        if (areas.Count == 0)
            throw new ArgumentException("No area to mark.", nameof(areas));
        return CreateAnnotation((PdfAnnotationType)kind, annot =>
        {
            PdfRect bounds = areas[0];
            foreach (PdfRect a in areas)
            {
                bounds = bounds.Union(a);
                // QuadPoints order used by every viewer: top-left, top-right, bottom-left, bottom-right.
                var quad = new FS_QUADPOINTSF
                {
                    X1 = (float)a.Left, Y1 = (float)a.Top, X2 = (float)a.Right, Y2 = (float)a.Top,
                    X3 = (float)a.Left, Y3 = (float)a.Bottom, X4 = (float)a.Right, Y4 = (float)a.Bottom,
                };
                PdfiumNative.FPDFAnnot_AppendAttachmentPoints(annot, quad);
            }
            SetRect(annot, bounds);
            SetColor(annot, color);
            if (!string.IsNullOrEmpty(contents))
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", contents);
        });
    }

    /// <summary>Adds an ink annotation (freehand drawing) with strokes in page space.</summary>
    public string AddInk(IReadOnlyList<IReadOnlyList<PdfPoint>> strokes, PdfColor color, double width, string? subject = null)
    {
        if (strokes.Count == 0)
            throw new ArgumentException("No stroke.", nameof(strokes));
        return CreateAnnotation(PdfAnnotationType.Ink, annot =>
        {
            PdfRect? bounds = null;
            foreach (IReadOnlyList<PdfPoint> stroke in strokes)
            {
                if (stroke.Count == 0)
                    continue;
                // A single point is drawn as a dot.
                int n = Math.Max(2, stroke.Count);
                var points = new FS_POINTF[n];
                for (int i = 0; i < n; i++)
                {
                    PdfPoint p = stroke[Math.Min(i, stroke.Count - 1)];
                    points[i] = new FS_POINTF((float)p.X, (float)(i == 1 && stroke.Count == 1 ? p.Y + 0.01 : p.Y));
                    var r = new PdfRect(p.X, p.Y, p.X, p.Y);
                    bounds = bounds is PdfRect b ? b.Union(r) : r;
                }
                fixed (FS_POINTF* pp = points)
                    PdfiumNative.FPDFAnnot_AddInkStroke(annot, pp, (nuint)n);
            }
            PdfiumNative.FPDFAnnot_SetBorder(annot, 0, 0, (float)width);
            SetRect(annot, (bounds ?? default).Inflate(width));
            SetColor(annot, color);
            if (!string.IsNullOrEmpty(subject))
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "Subj", subject);
        });
    }

    /// <summary>Adds a sticky note (a text annotation) with its top-left corner at a point.</summary>
    public string AddNote(PdfPoint topLeft, string contents, PdfColor? color = null)
    {
        return CreateAnnotation(PdfAnnotationType.Text, annot =>
        {
            SetRect(annot, new PdfRect(topLeft.X, topLeft.Y - 20, topLeft.X + 20, topLeft.Y));
            SetColor(annot, color ?? PdfColor.Yellow);
            PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", contents);
        });
    }

    /// <summary>
    /// Adds text typed on the page (a stamp annotation holding the text, so that it can be selected and removed;
    /// <see cref="Flatten"/> makes it page content). <paramref name="topLeft"/> is the top-left corner of the first line.
    /// </summary>
    public string AddText(PdfPoint topLeft, string text, double fontSize, PdfColor color, string font = "Helvetica")
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("No text.", nameof(text));
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        return CreateAnnotation(PdfAnnotationType.Stamp, annot =>
        {
            IntPtr doc = Document.Handle;
            var objects = new List<IntPtr>();
            double lineHeight = fontSize * 1.2;
            double maxWidth = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0)
                    continue;
                IntPtr obj = NewTextObject(doc, font, fontSize, lines[i], color, out double w);
                double baseline = topLeft.Y - fontSize * 0.95 - i * lineHeight;
                PdfiumNative.FPDFPageObj_Transform(obj, 1, 0, 0, 1, topLeft.X, baseline);
                objects.Add(obj);
                maxWidth = Math.Max(maxWidth, w);
            }
            var rect = new PdfRect(topLeft.X - 1, topLeft.Y - lines.Length * lineHeight - 1, topLeft.X + maxWidth + 1, topLeft.Y + 1);
            SetRect(annot, rect);
            foreach (IntPtr obj in objects)
                PdfiumNative.FPDFAnnot_AppendObject(annot, obj);
            PdfiumNative.FPDFAnnot_SetStringValue(annot, "Subj", "Text");
            PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", text);
            SetColor(annot, color);
        });
    }

    /// <summary>The text of a predefined stamp.</summary>
    public static string GetStampText(PdfStampKind kind) => kind switch
    {
        PdfStampKind.Approved => "APPROVED",
        PdfStampKind.Rejected => "REJECTED",
        PdfStampKind.Draft => "DRAFT",
        PdfStampKind.Confidential => "CONFIDENTIAL",
        PdfStampKind.Final => "FINAL",
        PdfStampKind.Reviewed => "REVIEWED",
        PdfStampKind.ForComment => "FOR COMMENT",
        PdfStampKind.NotApproved => "NOT APPROVED",
        PdfStampKind.Void => "VOID",
        _ => "STAMP",
    };

    /// <summary>The usual color of a predefined stamp.</summary>
    public static PdfColor GetStampColor(PdfStampKind kind) => kind switch
    {
        PdfStampKind.Approved or PdfStampKind.Final or PdfStampKind.Reviewed => PdfColor.FromRgb(21, 128, 61),
        PdfStampKind.Rejected or PdfStampKind.NotApproved or PdfStampKind.Void or PdfStampKind.Confidential => PdfColor.FromRgb(185, 28, 28),
        _ => PdfColor.FromRgb(29, 78, 216),
    };

    /// <summary>
    /// Adds a stamp: a framed text (and optionally a second line, as the author and date) centered on a point.
    /// <paramref name="scale"/> enlarges it (1: an 18 point title).
    /// </summary>
    public string AddStamp(PdfPoint center, string text, PdfColor color, string? detail = null, double scale = 1)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("No text.", nameof(text));
        return CreateAnnotation(PdfAnnotationType.Stamp, annot =>
        {
            IntPtr doc = Document.Handle;
            double size = 18 * scale, detailSize = 8 * scale, pad = 6 * scale, border = 2 * scale;
            IntPtr title = NewTextObject(doc, "Helvetica-Bold", size, text, color, out double titleWidth);
            IntPtr sub = IntPtr.Zero;
            double subWidth = 0;
            if (!string.IsNullOrEmpty(detail))
                sub = NewTextObject(doc, "Helvetica", detailSize, detail, color, out subWidth);
            double width = Math.Max(titleWidth, subWidth) + 2 * pad;
            double height = size * 0.75 + 2 * pad + (sub != IntPtr.Zero ? detailSize + pad * 0.5 : 0);
            var rect = new PdfRect(center.X - width / 2, center.Y - height / 2, center.X + width / 2, center.Y + height / 2);
            SetRect(annot, rect.Inflate(border));
            IntPtr frame = NewRoundedRect(rect, 4 * scale);
            PdfiumNative.FPDFPageObj_SetStrokeColor(frame, color.R, color.G, color.B, 255);
            PdfiumNative.FPDFPageObj_SetStrokeWidth(frame, (float)border);
            PdfiumNative.FPDFPageObj_SetFillColor(frame, color.R, color.G, color.B, 20);
            PdfiumNative.FPDFPath_SetDrawMode(frame, PdfiumConstants.FPDF_FILLMODE_WINDING, 1);
            PdfiumNative.FPDFAnnot_AppendObject(annot, frame);
            double titleBaseline = rect.Top - pad - size * 0.75;
            PdfiumNative.FPDFPageObj_Transform(title, 1, 0, 0, 1, center.X - titleWidth / 2, titleBaseline);
            PdfiumNative.FPDFAnnot_AppendObject(annot, title);
            if (sub != IntPtr.Zero)
            {
                PdfiumNative.FPDFPageObj_Transform(sub, 1, 0, 0, 1, center.X - subWidth / 2, rect.Bottom + pad);
                PdfiumNative.FPDFAnnot_AppendObject(annot, sub);
            }
            PdfiumNative.FPDFAnnot_SetStringValue(annot, "Subj", "Stamp");
            PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", string.IsNullOrEmpty(detail) ? text : text + " " + detail);
            SetColor(annot, color);
        });
    }

    /// <summary>
    /// Adds a handwritten signature: strokes in a unit box (x right, y down, 0 to 1) drawn
    /// into the rectangle <paramref name="area"/> (page space), as an ink annotation.
    /// </summary>
    public string AddSignature(PdfRect area, IReadOnlyList<IReadOnlyList<PdfPoint>> unitStrokes, PdfColor color, double width = 1.5)
    {
        var strokes = new List<IReadOnlyList<PdfPoint>>();
        foreach (IReadOnlyList<PdfPoint> s in unitStrokes)
        {
            var points = new List<PdfPoint>(s.Count);
            foreach (PdfPoint p in s)
                points.Add(new PdfPoint(area.Left + p.X * area.Width, area.Top - p.Y * area.Height));
            strokes.Add(points);
        }
        return AddInk(strokes, color, width, "Signature");
    }

    /// <summary>Adds a typed signature (a name in an italic font, over a line) in a rectangle (page space).</summary>
    public string AddTypedSignature(PdfRect area, string name, PdfColor color)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("No name.", nameof(name));
        return CreateAnnotation(PdfAnnotationType.Stamp, annot =>
        {
            IntPtr doc = Document.Handle;
            // The font size that fills the area's height, narrowed when the name is wider than the area.
            double size = area.Height * 0.7;
            IntPtr probe = NewTextObject(doc, "Times-BoldItalic", size, name, color, out double w);
            if (w > area.Width * 0.95)
            {
                PdfiumNative.FPDFPageObj_Destroy(probe);
                size *= area.Width * 0.95 / w;
                probe = NewTextObject(doc, "Times-BoldItalic", size, name, color, out w);
            }
            SetRect(annot, area);
            double baseline = area.Bottom + area.Height * 0.25;
            PdfiumNative.FPDFPageObj_Transform(probe, 1, 0, 0, 1, area.Left + (area.Width - w) / 2, baseline);
            PdfiumNative.FPDFAnnot_AppendObject(annot, probe);
            IntPtr line = PdfiumNative.FPDFPageObj_CreateNewPath((float)area.Left, (float)(area.Bottom + area.Height * 0.15));
            PdfiumNative.FPDFPath_LineTo(line, (float)area.Right, (float)(area.Bottom + area.Height * 0.15));
            PdfiumNative.FPDFPageObj_SetStrokeColor(line, 120, 120, 120, 255);
            PdfiumNative.FPDFPageObj_SetStrokeWidth(line, 0.5f);
            PdfiumNative.FPDFPath_SetDrawMode(line, PdfiumConstants.FPDF_FILLMODE_NONE, 1);
            PdfiumNative.FPDFAnnot_AppendObject(annot, line);
            PdfiumNative.FPDFAnnot_SetStringValue(annot, "Subj", "Signature");
            PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", name);
            SetColor(annot, color);
        });
    }

    /// <summary>Changes the text (/Contents) of an annotation.</summary>
    public void SetAnnotationContents(PdfAnnotation annotation, string contents)
    {
        lock (PdfiumLibrary.Sync)
        {
            IntPtr annot = OpenAnnotation(annotation);
            if (annot == IntPtr.Zero)
                throw new PdfException("The annotation no longer exists.");
            try
            {
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", contents);
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "M", PdfDate.Format(DateTime.Now));
            }
            finally
            {
                PdfiumNative.FPDFPage_CloseAnnot(annot);
            }
        }
        Document.OnPageChanged(Index, true);
    }

    /// <summary>Removes an annotation (found by its unique name, or by its index, type and rectangle).</summary>
    public bool RemoveAnnotation(PdfAnnotation annotation)
    {
        lock (PdfiumLibrary.Sync)
        {
            int index = FindAnnotationIndex(annotation.Name, annotation);
            if (index < 0 || PdfiumNative.FPDFPage_RemoveAnnot(Handle, index) == 0)
                return false;
        }
        Document.OnPageChanged(Index, true);
        return true;
    }

    /// <summary>Removes the annotation with a unique name (as returned by the Add methods).</summary>
    public bool RemoveAnnotation(string name)
    {
        lock (PdfiumLibrary.Sync)
        {
            int index = FindAnnotationIndex(name, null);
            if (index < 0 || PdfiumNative.FPDFPage_RemoveAnnot(Handle, index) == 0)
                return false;
        }
        Document.OnPageChanged(Index, true);
        return true;
    }

    /// <summary>Makes the annotations and form fields of the page part of its content (they can no longer be edited).</summary>
    public void Flatten(bool forPrint = false)
    {
        lock (PdfiumLibrary.Sync)
        {
            Document.Form.CommitFocusedField();
            PdfiumNative.FPDFPage_Flatten(Handle, forPrint ? PdfiumConstants.FLAT_PRINT : PdfiumConstants.FLAT_NORMALDISPLAY);
            Document.ReloadPage(this);
        }
        Document.OnPageChanged(Index, true);
    }

    // ---- redaction ----

    /// <summary>
    /// Redacts areas of the page: removes the text, images and graphics under them from the page content (text
    /// partly covered is cut at character boundaries; image pixels under the areas are blackened), removes the
    /// annotations they touch, and paints the areas with <paramref name="fill"/>. This cannot be undone.
    /// </summary>
    /// <returns>The number of page objects removed or changed.</returns>
    public int Redact(IReadOnlyList<PdfRect> areas, PdfColor? fill = null)
    {
        if (areas.Count == 0)
            return 0;
        PdfColor color = fill ?? PdfColor.Black;
        int changed = 0;
        lock (PdfiumLibrary.Sync)
        {
            Document.Form.CommitFocusedField();
            IntPtr page = Handle;
            IntPtr doc = Document.Handle;

            // Annotations (comments, links, form fields) touching an area.
            for (int i = PdfiumNative.FPDFPage_GetAnnotCount(page) - 1; i >= 0; i--)
            {
                IntPtr annot = PdfiumNative.FPDFPage_GetAnnot(page, i);
                if (annot == IntPtr.Zero)
                    continue;
                PdfiumNative.FPDFAnnot_GetRect(annot, out FS_RECTF r);
                PdfiumNative.FPDFPage_CloseAnnot(annot);
                var bounds = new PdfRect(Math.Min(r.Left, r.Right), Math.Min(r.Bottom, r.Top), Math.Max(r.Left, r.Right), Math.Max(r.Bottom, r.Top));
                if (Touches(areas, bounds) && PdfiumNative.FPDFPage_RemoveAnnot(page, i) != 0)
                    changed++;
            }

            // Text partly covered: the characters of each text object outside the areas, in runs, with their origin.
            IntPtr textPage = TextPage;
            int charCount = PdfiumNative.FPDFText_CountChars(textPage);
            var charsByObject = new Dictionary<IntPtr, List<int>>();
            for (int c = 0; c < charCount; c++)
            {
                IntPtr owner = PdfiumNative.FPDFText_GetTextObject(textPage, c);
                if (owner == IntPtr.Zero)
                    continue;
                if (!charsByObject.TryGetValue(owner, out List<int>? list))
                    charsByObject[owner] = list = new List<int>();
                list.Add(c);
            }

            var replacements = new List<IntPtr>();
            var toRemove = new List<IntPtr>();
            for (int i = PdfiumNative.FPDFPage_CountObjects(page) - 1; i >= 0; i--)
            {
                IntPtr obj = PdfiumNative.FPDFPage_GetObject(page, i);
                if (obj == IntPtr.Zero || PdfiumNative.FPDFPageObj_GetBounds(obj, out float l, out float b, out float rr, out float t) == 0)
                    continue;
                var bounds = new PdfRect(l, b, rr, t);
                if (!Touches(areas, bounds))
                    continue;
                int type = PdfiumNative.FPDFPageObj_GetType(obj);
                bool covered = Covers(areas, bounds);
                if (type == PdfiumConstants.FPDF_PAGEOBJ_TEXT && !covered)
                {
                    if (charsByObject.TryGetValue(obj, out List<int>? chars))
                        replacements.AddRange(SplitText(doc, textPage, obj, chars, areas));
                    covered = true; // the original goes; the kept runs replace it
                }
                else if (type == PdfiumConstants.FPDF_PAGEOBJ_IMAGE && !covered)
                {
                    if (BlackenImage(page, obj, areas, color))
                        changed++;
                    continue;
                }
                else if (type == PdfiumConstants.FPDF_PAGEOBJ_FORM && !covered)
                {
                    changed += RedactForm(obj, PdfMatrix.Identity, areas, 0);
                    continue;
                }
                if (covered)
                    toRemove.Add(obj);
            }
            // Removed after every text object was split: the text page refers to the objects.
            foreach (IntPtr obj in toRemove)
            {
                if (PdfiumNative.FPDFPage_RemoveObject(page, obj) != 0)
                {
                    PdfiumNative.FPDFPageObj_Destroy(obj);
                    changed++;
                }
            }
            foreach (IntPtr obj in replacements)
                PdfiumNative.FPDFPage_InsertObject(page, obj);

            // The redaction marks.
            foreach (PdfRect area in areas)
            {
                IntPtr rect = PdfiumNative.FPDFPageObj_CreateNewRect((float)area.Left, (float)area.Bottom, (float)area.Width, (float)area.Height);
                PdfiumNative.FPDFPageObj_SetFillColor(rect, color.R, color.G, color.B, 255);
                PdfiumNative.FPDFPath_SetDrawMode(rect, PdfiumConstants.FPDF_FILLMODE_WINDING, 0);
                PdfiumNative.FPDFPage_InsertObject(page, rect);
            }
            PdfiumNative.FPDFPage_GenerateContent(page);
            CloseTextPage();

            // Check: no character may remain under an area (text in form XObjects that could not be changed in
            // place). If some does, the form objects touching the area are removed whole.
            if (TextRemainsUnder(areas))
            {
                for (int i = PdfiumNative.FPDFPage_CountObjects(page) - 1; i >= 0; i--)
                {
                    IntPtr obj = PdfiumNative.FPDFPage_GetObject(page, i);
                    if (PdfiumNative.FPDFPageObj_GetType(obj) != PdfiumConstants.FPDF_PAGEOBJ_FORM)
                        continue;
                    PdfiumNative.FPDFPageObj_GetBounds(obj, out float l, out float b, out float rr, out float t);
                    if (Touches(areas, new PdfRect(l, b, rr, t)) && PdfiumNative.FPDFPage_RemoveObject(page, obj) != 0)
                    {
                        PdfiumNative.FPDFPageObj_Destroy(obj);
                        changed++;
                    }
                }
                PdfiumNative.FPDFPage_GenerateContent(page);
                CloseTextPage();
            }
            Document.ReloadPage(this);
        }
        Document.OnPageChanged(Index, true);
        return changed;
    }

    private bool TextRemainsUnder(IReadOnlyList<PdfRect> areas)
    {
        IntPtr tp = TextPage;
        int count = PdfiumNative.FPDFText_CountChars(tp);
        for (int c = 0; c < count; c++)
        {
            uint ch = PdfiumNative.FPDFText_GetUnicode(tp, c);
            if (ch is ' ' or '\r' or '\n' or 0xFFFE or 2)
                continue;
            if (PdfiumNative.FPDFText_GetCharBox(tp, c, out double l, out double r, out double b, out double t) == 0)
                continue;
            var box = new PdfRect(l, b, r, t);
            if (CenterIn(areas, box))
                return true;
        }
        return false;
    }

    private static bool Touches(IReadOnlyList<PdfRect> areas, PdfRect r)
    {
        foreach (PdfRect a in areas)
        {
            if (a.IntersectsWith(r))
                return true;
        }
        return false;
    }

    private static bool Covers(IReadOnlyList<PdfRect> areas, PdfRect r)
    {
        foreach (PdfRect a in areas)
        {
            if (a.Contains(r))
                return true;
        }
        return false;
    }

    private static bool CenterIn(IReadOnlyList<PdfRect> areas, PdfRect box)
    {
        var center = new PdfPoint((box.Left + box.Right) / 2, (box.Bottom + box.Top) / 2);
        foreach (PdfRect a in areas)
        {
            // A character is redacted when it overlaps an area by a third of its width.
            if (a.Contains(center) || (a.IntersectsWith(box) && a.Intersect(box).Width >= box.Width / 3 && a.Intersect(box).Height >= box.Height / 3))
                return true;
        }
        return false;
    }

    /// <summary>New text objects with the runs of characters of <paramref name="obj"/> outside the areas.</summary>
    private static List<IntPtr> SplitText(IntPtr doc, IntPtr textPage, IntPtr obj, List<int> chars, IReadOnlyList<PdfRect> areas)
    {
        var result = new List<IntPtr>();
        IntPtr font = PdfiumNative.FPDFTextObj_GetFont(obj);
        if (font == IntPtr.Zero || PdfiumNative.FPDFTextObj_GetFontSize(obj, out float fontSize) == 0)
            return result;
        PdfiumNative.FPDFPageObj_GetMatrix(obj, out FS_MATRIX m);
        PdfiumNative.FPDFPageObj_GetFillColor(obj, out uint fr, out uint fg, out uint fb, out uint fa);
        int renderMode = PdfiumNative.FPDFTextObj_GetTextRenderMode(obj);
        var run = new StringBuilder();
        int runStart = -1;
        void Flush()
        {
            if (run.Length > 0 && run.ToString().Trim().Length > 0)
            {
                IntPtr text = PdfiumNative.FPDFPageObj_CreateTextObj(doc, font, fontSize);
                if (text != IntPtr.Zero)
                {
                    if (PdfiumNative.FPDFText_SetText(text, run.ToString()) != 0
                        && PdfiumNative.FPDFText_GetCharOrigin(textPage, runStart, out double ox, out double oy) != 0)
                    {
                        PdfiumNative.FPDFPageObj_SetMatrix(text, new FS_MATRIX(m.A, m.B, m.C, m.D, (float)ox, (float)oy));
                        PdfiumNative.FPDFPageObj_SetFillColor(text, fr, fg, fb, fa);
                        if (renderMode >= 0)
                            PdfiumNative.FPDFTextObj_SetTextRenderMode(text, renderMode);
                        result.Add(text);
                    }
                    else
                    {
                        // The font cannot encode the text again: the run is dropped (redacting more, never less).
                        PdfiumNative.FPDFPageObj_Destroy(text);
                    }
                }
            }
            run.Clear();
            runStart = -1;
        }
        foreach (int c in chars)
        {
            uint ch = PdfiumNative.FPDFText_GetUnicode(textPage, c);
            bool redacted = PdfiumNative.FPDFText_GetCharBox(textPage, c, out double l, out double r, out double b, out double t) != 0
                && CenterIn(areas, new PdfRect(l, b, r, t));
            if (redacted || ch is '\r' or '\n' or 0)
            {
                Flush();
                continue;
            }
            if (runStart < 0)
                runStart = c;
            if (ch > 0xFFFF)
                run.Append(char.ConvertFromUtf32((int)ch));
            else
                run.Append((char)ch);
        }
        Flush();
        return result;
    }

    /// <summary>Paints the pixels of an image object under the areas.</summary>
    private static bool BlackenImage(IntPtr page, IntPtr image, IReadOnlyList<PdfRect> areas, PdfColor color)
    {
        IntPtr bitmap = PdfiumNative.FPDFImageObj_GetBitmap(image);
        if (bitmap == IntPtr.Zero)
            return false;
        try
        {
            int w = PdfiumNative.FPDFBitmap_GetWidth(bitmap), h = PdfiumNative.FPDFBitmap_GetHeight(bitmap);
            int stride = PdfiumNative.FPDFBitmap_GetStride(bitmap);
            int format = PdfiumNative.FPDFBitmap_GetFormat(bitmap);
            int bpp = format switch { 1 => 1, 2 => 3, 3 or 4 or 5 => 4, _ => 0 };
            byte* buffer = (byte*)PdfiumNative.FPDFBitmap_GetBuffer(bitmap);
            if (bpp == 0 || buffer == null || w <= 0 || h <= 0)
                return false;
            PdfiumNative.FPDFPageObj_GetMatrix(image, out FS_MATRIX fm);
            // Image space: the unit square, (0,0) the bottom-left corner of the image; rows are stored top first.
            var toUnit = new PdfMatrix(fm.A, fm.B, fm.C, fm.D, fm.E, fm.F).Invert();
            bool any = false;
            foreach (PdfRect area in areas)
            {
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                foreach ((double x, double y) in new[] { (area.Left, area.Bottom), (area.Right, area.Bottom), (area.Left, area.Top), (area.Right, area.Top) })
                {
                    (double u, double v) = toUnit.Transform(x, y);
                    double px = u * w, py = (1 - v) * h;
                    minX = Math.Min(minX, px); maxX = Math.Max(maxX, px);
                    minY = Math.Min(minY, py); maxY = Math.Max(maxY, py);
                }
                int x0 = Math.Clamp((int)Math.Floor(minX), 0, w), x1 = Math.Clamp((int)Math.Ceiling(maxX), 0, w);
                int y0 = Math.Clamp((int)Math.Floor(minY), 0, h), y1 = Math.Clamp((int)Math.Ceiling(maxY), 0, h);
                if (x1 <= x0 || y1 <= y0)
                    continue;
                any = true;
                byte gray = (byte)((color.R * 299 + color.G * 587 + color.B * 114) / 1000);
                for (int y = y0; y < y1; y++)
                {
                    byte* row = buffer + (long)y * stride;
                    for (int x = x0; x < x1; x++)
                    {
                        byte* px = row + x * bpp;
                        if (bpp == 1)
                        {
                            px[0] = gray;
                        }
                        else
                        {
                            px[0] = color.B; px[1] = color.G; px[2] = color.R;
                            if (bpp == 4)
                                px[3] = 255;
                        }
                    }
                }
            }
            if (!any)
                return false;
            IntPtr p = page;
            return PdfiumNative.FPDFImageObj_SetBitmap(&p, 1, image, bitmap) != 0;
        }
        finally
        {
            PdfiumNative.FPDFBitmap_Destroy(bitmap);
        }
    }

    /// <summary>Removes the objects of a form XObject under the areas (best effort; checked afterwards).</summary>
    private static int RedactForm(IntPtr form, PdfMatrix outer, IReadOnlyList<PdfRect> areas, int depth)
    {
        if (depth > 8)
            return 0;
        int changed = 0;
        PdfiumNative.FPDFPageObj_GetMatrix(form, out FS_MATRIX fm);
        PdfMatrix toPage = new PdfMatrix(fm.A, fm.B, fm.C, fm.D, fm.E, fm.F).Then(outer);
        for (int i = PdfiumNative.FPDFFormObj_CountObjects(form) - 1; i >= 0; i--)
        {
            IntPtr obj = PdfiumNative.FPDFFormObj_GetObject(form, new CULong((nuint)i));
            if (obj == IntPtr.Zero || PdfiumNative.FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0)
                continue;
            // Bounds in the form's space, mapped to page space.
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach ((double x, double y) in new[] { ((double)l, (double)b), (r, b), (l, t), (r, t) })
            {
                (double px, double py) = toPage.Transform(x, y);
                minX = Math.Min(minX, px); maxX = Math.Max(maxX, px);
                minY = Math.Min(minY, py); maxY = Math.Max(maxY, py);
            }
            var bounds = new PdfRect(minX, minY, maxX, maxY);
            if (!Touches(areas, bounds))
                continue;
            int type = PdfiumNative.FPDFPageObj_GetType(obj);
            if (type == PdfiumConstants.FPDF_PAGEOBJ_FORM && !Covers(areas, bounds))
            {
                changed += RedactForm(obj, toPage, areas, depth + 1);
                continue;
            }
            if (type == PdfiumConstants.FPDF_PAGEOBJ_TEXT || Covers(areas, bounds))
            {
                if (PdfiumNative.FPDFFormObj_RemoveObject(form, obj) != 0)
                {
                    PdfiumNative.FPDFPageObj_Destroy(obj);
                    changed++;
                }
            }
        }
        return changed;
    }

    // ---- helpers ----

    private string CreateAnnotation(PdfAnnotationType type, Action<IntPtr> fill)
    {
        string name = "pdfviewer-" + Guid.NewGuid().ToString("N");
        lock (PdfiumLibrary.Sync)
        {
            IntPtr annot = PdfiumNative.FPDFPage_CreateAnnot(Handle, (int)type);
            if (annot == IntPtr.Zero)
                throw new PdfException($"PDFium cannot create {type} annotations.");
            try
            {
                string now = PdfDate.Format(DateTime.Now);
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "NM", name);
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "T", DefaultAuthor);
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "M", now);
                PdfiumNative.FPDFAnnot_SetStringValue(annot, "CreationDate", now);
                PdfiumNative.FPDFAnnot_SetFlags(annot, PdfiumConstants.FPDF_ANNOT_FLAG_PRINT);
                fill(annot);
            }
            finally
            {
                PdfiumNative.FPDFPage_CloseAnnot(annot);
            }
        }
        Document.OnPageChanged(Index, true);
        return name;
    }

    /// <summary>Opens the annotation a snapshot describes (the caller closes it), or returns zero.</summary>
    private IntPtr OpenAnnotation(PdfAnnotation annotation)
    {
        int index = FindAnnotationIndex(annotation.Name, annotation);
        return index < 0 ? IntPtr.Zero : PdfiumNative.FPDFPage_GetAnnot(Handle, index);
    }

    private int FindAnnotationIndex(string? name, PdfAnnotation? snapshot)
    {
        IntPtr page = Handle;
        int count = PdfiumNative.FPDFPage_GetAnnotCount(page);
        if (!string.IsNullOrEmpty(name))
        {
            for (int i = 0; i < count; i++)
            {
                IntPtr annot = PdfiumNative.FPDFPage_GetAnnot(page, i);
                if (annot == IntPtr.Zero)
                    continue;
                string nm = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAnnot_GetStringValue(annot, "NM", (void*)b, l));
                PdfiumNative.FPDFPage_CloseAnnot(annot);
                if (nm == name)
                    return i;
            }
        }
        if (snapshot != null && snapshot.Index < count)
        {
            IntPtr annot = PdfiumNative.FPDFPage_GetAnnot(page, snapshot.Index);
            if (annot != IntPtr.Zero)
            {
                int subtype = PdfiumNative.FPDFAnnot_GetSubtype(annot);
                PdfiumNative.FPDFAnnot_GetRect(annot, out FS_RECTF r);
                PdfiumNative.FPDFPage_CloseAnnot(annot);
                if (subtype == (int)snapshot.Type && Math.Abs(Math.Min(r.Left, r.Right) - snapshot.Bounds.Left) < 0.5
                    && Math.Abs(Math.Min(r.Bottom, r.Top) - snapshot.Bounds.Bottom) < 0.5)
                    return snapshot.Index;
            }
        }
        return -1;
    }

    private static void SetRect(IntPtr annot, PdfRect r) =>
        PdfiumNative.FPDFAnnot_SetRect(annot, new FS_RECTF((float)r.Left, (float)r.Top, (float)r.Right, (float)r.Bottom));

    private static void SetColor(IntPtr annot, PdfColor c) =>
        PdfiumNative.FPDFAnnot_SetColor(annot, 0, c.R, c.G, c.B, c.A);

    private static IntPtr NewTextObject(IntPtr doc, string font, double size, string text, PdfColor color, out double width)
    {
        IntPtr obj = PdfiumNative.FPDFPageObj_NewTextObj(doc, font, (float)size);
        if (obj == IntPtr.Zero)
            throw new PdfException($"The font {font} is not available.");
        PdfiumNative.FPDFText_SetText(obj, text);
        PdfiumNative.FPDFPageObj_SetFillColor(obj, color.R, color.G, color.B, color.A);
        width = PdfiumNative.FPDFPageObj_GetBounds(obj, out float l, out _, out float r, out _) != 0 ? r - l : text.Length * size * 0.5;
        // The bounds start at the first glyph's left side bearing: keep the origin at 0.
        if (PdfiumNative.FPDFPageObj_GetBounds(obj, out float l2, out _, out _, out _) != 0)
            width += Math.Max(0, l2);
        return obj;
    }

    private static IntPtr NewRoundedRect(PdfRect r, double radius)
    {
        float k = (float)(radius * 0.5523);
        float rad = (float)radius;
        float left = (float)r.Left, right = (float)r.Right, top = (float)r.Top, bottom = (float)r.Bottom;
        IntPtr path = PdfiumNative.FPDFPageObj_CreateNewPath(left + rad, bottom);
        PdfiumNative.FPDFPath_LineTo(path, right - rad, bottom);
        PdfiumNative.FPDFPath_BezierTo(path, right - rad + k, bottom, right, bottom + rad - k, right, bottom + rad);
        PdfiumNative.FPDFPath_LineTo(path, right, top - rad);
        PdfiumNative.FPDFPath_BezierTo(path, right, top - rad + k, right - rad + k, top, right - rad, top);
        PdfiumNative.FPDFPath_LineTo(path, left + rad, top);
        PdfiumNative.FPDFPath_BezierTo(path, left + rad - k, top, left, top - rad + k, left, top - rad);
        PdfiumNative.FPDFPath_LineTo(path, left, bottom + rad);
        PdfiumNative.FPDFPath_BezierTo(path, left, bottom + rad - k, left + rad - k, bottom, left + rad, bottom);
        PdfiumNative.FPDFPath_Close(path);
        return path;
    }
}
