// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using PdfEngine.Interop;

namespace PdfEngine;

/// <summary>
/// A page of a <see cref="PdfDocument"/>: its geometry, text, links and annotations. The page is loaded on demand;
/// the object stays valid while the document is open.
/// </summary>
public sealed unsafe partial class PdfPage
{
    private IntPtr _textPage;
    private PdfMatrix? _pageToDisplay;
    private PdfSize? _size;
    private List<PdfLink>? _links;
    private IReadOnlyList<PdfAnnotation>? _annotations;
    private PdfRect[]? _charBoxes;
    private string? _text;

    internal PdfPage(PdfDocument document, int index)
    {
        Document = document;
        Index = index;
    }

    public PdfDocument Document { get; }

    /// <summary>The zero-based page index.</summary>
    public int Index { get; }

    internal IntPtr LoadedHandle;
    internal LinkedListNode<PdfPage>? Node;

    /// <summary>The page handle (loads the page); call under the PDFium lock.</summary>
    internal IntPtr Handle => Document.LoadPage(this);

    /// <summary>The size of the page in points (with the page's own /Rotate applied).</summary>
    public PdfSize Size => _size ??= Document.GetPageSize(Index);

    /// <summary>The page label (as "iv"), or the page number when the document defines no labels.</summary>
    public string Label
    {
        get
        {
            string label = Document.GetPageLabel(Index);
            return string.IsNullOrEmpty(label) ? (Index + 1).ToString(System.Globalization.CultureInfo.CurrentCulture) : label;
        }
    }

    /// <summary>
    /// The transform from page space (PDF points, y up, origin of the MediaBox) to display space: points from the
    /// top-left corner of the page as displayed without view rotation (y down), the page's /Rotate applied.
    /// </summary>
    public PdfMatrix PageToDisplay
    {
        get
        {
            if (_pageToDisplay is PdfMatrix m)
                return m;
            lock (PdfiumLibrary.Sync)
            {
                IntPtr page = Handle;
                const int k = 100;
                PdfSize size = Size;
                int w = (int)Math.Ceiling(size.Width * k), h = (int)Math.Ceiling(size.Height * k);
                PdfiumNative.FPDF_PageToDevice(page, 0, 0, w, h, 0, 0, 0, out int x0, out int y0);
                PdfiumNative.FPDF_PageToDevice(page, 0, 0, w, h, 0, 100, 0, out int x1, out int y1);
                PdfiumNative.FPDF_PageToDevice(page, 0, 0, w, h, 0, 0, 100, out int x2, out int y2);
                m = new PdfMatrix(
                    (x1 - x0) / (100.0 * k), (y1 - y0) / (100.0 * k),
                    (x2 - x0) / (100.0 * k), (y2 - y0) / (100.0 * k),
                    x0 / (double)k, y0 / (double)k);
                // Snap the linear part to the exact values (0, 1 or -1): the page rotation is a multiple of 90°.
                m = new PdfMatrix(Math.Round(m.A), Math.Round(m.B), Math.Round(m.C), Math.Round(m.D), m.E, m.F);
                _pageToDisplay = m;
                return m;
            }
        }
    }

    // ---- text ----

    internal IntPtr TextPage
    {
        get
        {
            if (_textPage == IntPtr.Zero)
                _textPage = PdfiumNative.FPDFText_LoadPage(Handle);
            return _textPage;
        }
    }

    internal void CloseTextPage()
    {
        if (_textPage != IntPtr.Zero)
        {
            PdfiumNative.FPDFText_ClosePage(_textPage);
            _textPage = IntPtr.Zero;
        }
    }

    internal void InvalidateText()
    {
        lock (PdfiumLibrary.Sync)
        {
            CloseTextPage();
            _links = null;
            _annotations = null;
            _charBoxes = null;
            _text = null;
        }
    }

    /// <summary>Forgets the cached annotation list (after a form or annotation change).</summary>
    internal void InvalidateAnnotations() => _annotations = null;

    /// <summary>The number of characters of the page's text.</summary>
    public int CharCount
    {
        get
        {
            lock (PdfiumLibrary.Sync)
                return Math.Max(0, PdfiumNative.FPDFText_CountChars(TextPage));
        }
    }

    /// <summary>The text of a range of characters.</summary>
    public string GetText(int start, int count)
    {
        lock (PdfiumLibrary.Sync)
        {
            IntPtr tp = TextPage;
            int total = PdfiumNative.FPDFText_CountChars(tp);
            start = Math.Clamp(start, 0, Math.Max(0, total));
            count = Math.Clamp(count, 0, total - start);
            if (count == 0)
                return string.Empty;
            var buffer = new ushort[count + 1];
            int written;
            fixed (ushort* p = buffer)
                written = PdfiumNative.FPDFText_GetText(tp, start, count, p);
            var chars = new char[Math.Max(0, written - 1)];
            for (int i = 0; i < chars.Length; i++)
                chars[i] = (char)buffer[i];
            return new string(chars);
        }
    }

    /// <summary>The whole text of the page (one character per text index).</summary>
    public string GetText() => _text ??= GetText(0, int.MaxValue);

    /// <summary>The boxes of every character (page space; empty for generated characters such as line ends).</summary>
    public IReadOnlyList<PdfRect> GetCharBoxes()
    {
        PdfRect[]? boxes = _charBoxes;
        if (boxes != null)
            return boxes;
        lock (PdfiumLibrary.Sync)
        {
            IntPtr tp = TextPage;
            int count = Math.Max(0, PdfiumNative.FPDFText_CountChars(tp));
            boxes = new PdfRect[count];
            for (int i = 0; i < count; i++)
            {
                uint ch = PdfiumNative.FPDFText_GetUnicode(tp, i);
                if (ch is '\r' or '\n')
                    continue;
                if (PdfiumNative.FPDFText_GetLooseCharBox(tp, i, out FS_RECTF r) != 0)
                    boxes[i] = new PdfRect(Math.Min(r.Left, r.Right), Math.Min(r.Bottom, r.Top), Math.Max(r.Left, r.Right), Math.Max(r.Bottom, r.Top));
            }
            return _charBoxes = boxes;
        }
    }

    /// <summary>
    /// The character nearest to a point (for text selection): the character under it, else the nearest one on the
    /// same line, else the nearest one. Returns -1 when the page has no text.
    /// </summary>
    public int GetNearestCharIndex(PdfPoint point)
    {
        IReadOnlyList<PdfRect> boxes = GetCharBoxes();
        int best = -1;
        double bestScore = double.MaxValue;
        for (int i = 0; i < boxes.Count; i++)
        {
            PdfRect b = boxes[i];
            if (b.IsEmpty)
                continue;
            if (b.Contains(point))
                return i;
            double dx = point.X < b.Left ? b.Left - point.X : point.X > b.Right ? point.X - b.Right : 0;
            double dy = point.Y < b.Bottom ? b.Bottom - point.Y : point.Y > b.Top ? point.Y - b.Top : 0;
            // Lines first: a vertical distance counts much more than a horizontal one.
            double score = dy * 10 + dx;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        if (best >= 0 && point.X > boxes[best].Right && best + 1 < boxes.Count)
        {
            // Right of the last character of a line: the selection ends after it.
            return best;
        }
        return best;
    }

    /// <summary>The character at a point of the page (within the tolerance, in points), or -1.</summary>
    public int GetCharIndexAt(PdfPoint point, double tolerance)
    {
        lock (PdfiumLibrary.Sync)
            return PdfiumNative.FPDFText_GetCharIndexAtPos(TextPage, point.X, point.Y, tolerance, tolerance);
    }

    /// <summary>The bounding box of a character (page space).</summary>
    public PdfRect GetCharBox(int index)
    {
        lock (PdfiumLibrary.Sync)
        {
            if (PdfiumNative.FPDFText_GetLooseCharBox(TextPage, index, out FS_RECTF r) != 0)
                return new PdfRect(Math.Min(r.Left, r.Right), Math.Min(r.Bottom, r.Top), Math.Max(r.Left, r.Right), Math.Max(r.Bottom, r.Top));
            return PdfiumNative.FPDFText_GetCharBox(TextPage, index, out double l, out double rr, out double b, out double t) != 0
                ? new PdfRect(l, b, rr, t) : default;
        }
    }

    /// <summary>The rectangles (one per line or run, page space) covering a range of characters.</summary>
    public IReadOnlyList<PdfRect> GetTextRects(int start, int count)
    {
        var list = new List<PdfRect>();
        if (count <= 0)
            return list;
        lock (PdfiumLibrary.Sync)
        {
            IntPtr tp = TextPage;
            int n = PdfiumNative.FPDFText_CountRects(tp, start, count);
            for (int i = 0; i < n; i++)
            {
                if (PdfiumNative.FPDFText_GetRect(tp, i, out double l, out double t, out double r, out double b) != 0)
                    list.Add(new PdfRect(Math.Min(l, r), Math.Min(b, t), Math.Max(l, r), Math.Max(b, t)));
            }
        }
        return list;
    }

    /// <summary>Finds the occurrences of a text on the page: (first character, character count) pairs.</summary>
    public IReadOnlyList<(int Start, int Count)> Find(string text, bool matchCase = false, bool wholeWord = false)
    {
        var results = new List<(int, int)>();
        if (string.IsNullOrEmpty(text))
            return results;
        lock (PdfiumLibrary.Sync)
        {
            ulong flags = (matchCase ? (ulong)PdfiumConstants.FPDF_MATCHCASE : 0) | (wholeWord ? (ulong)PdfiumConstants.FPDF_MATCHWHOLEWORD : 0);
            IntPtr search = PdfiumNative.FPDFText_FindStart(TextPage, text, new CULong((nuint)flags), 0);
            if (search == IntPtr.Zero)
                return results;
            try
            {
                while (PdfiumNative.FPDFText_FindNext(search) != 0)
                    results.Add((PdfiumNative.FPDFText_GetSchResultIndex(search), PdfiumNative.FPDFText_GetSchCount(search)));
            }
            finally
            {
                PdfiumNative.FPDFText_FindClose(search);
            }
        }
        return results;
    }

    /// <summary>The word around a character: (first character, character count).</summary>
    public (int Start, int Count) GetWordAt(int index)
    {
        string text = GetText();
        if (index < 0 || index >= text.Length)
            return (index, 0);
        static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '\'' || c == '-';
        if (!IsWord(text[index]))
            return (index, 1);
        int start = index, end = index;
        while (start > 0 && IsWord(text[start - 1]))
            start--;
        while (end < text.Length - 1 && IsWord(text[end + 1]))
            end++;
        return (start, end - start + 1);
    }

    /// <summary>The line around a character: (first character, character count).</summary>
    public (int Start, int Count) GetLineAt(int index)
    {
        string text = GetText();
        if (index < 0 || index >= text.Length)
            return (index, 0);
        int start = index, end = index;
        while (start > 0 && text[start - 1] != '\n' && text[start - 1] != '\r')
            start--;
        while (end < text.Length - 1 && text[end + 1] != '\r' && text[end + 1] != '\n')
            end++;
        return (start, end - start + 1);
    }

    // ---- links ----

    /// <summary>The links of the page: link annotations, and the web addresses found in its text.</summary>
    public IReadOnlyList<PdfLink> Links
    {
        get
        {
            if (_links != null)
                return _links;
            var links = new List<PdfLink>();
            lock (PdfiumLibrary.Sync)
            {
                IntPtr page = Handle;
                IntPtr doc = Document.Handle;
                int pos = 0;
                while (PdfiumNative.FPDFLink_Enumerate(page, ref pos, out IntPtr link) != 0)
                {
                    if (PdfiumNative.FPDFLink_GetAnnotRect(link, out FS_RECTF r) == 0)
                        continue;
                    var bounds = new PdfRect(Math.Min(r.Left, r.Right), Math.Min(r.Bottom, r.Top), Math.Max(r.Left, r.Right), Math.Max(r.Bottom, r.Top));
                    IntPtr dest = PdfiumNative.FPDFLink_GetDest(doc, link);
                    IntPtr action = PdfiumNative.FPDFLink_GetAction(link);
                    PdfDestination? target = dest != IntPtr.Zero ? PdfDestination.Read(doc, dest) : null;
                    string? uri = null, file = null;
                    if (target == null && action != IntPtr.Zero)
                        ReadAction(doc, action, out target, out uri, out file);
                    if (target != null || uri != null || file != null)
                        links.Add(new PdfLink(bounds, target, uri, file));
                }
                // URLs written as text (no link annotation).
                IntPtr web = PdfiumNative.FPDFLink_LoadWebLinks(TextPage);
                if (web != IntPtr.Zero)
                {
                    try
                    {
                        int count = PdfiumNative.FPDFLink_CountWebLinks(web);
                        for (int i = 0; i < count; i++)
                        {
                            int len = PdfiumNative.FPDFLink_GetURL(web, i, null, 0);
                            if (len <= 1)
                                continue;
                            var buffer = new ushort[len];
                            fixed (ushort* p = buffer)
                                PdfiumNative.FPDFLink_GetURL(web, i, p, len);
                            var sb = new StringBuilder(len);
                            for (int c = 0; c < len - 1; c++)
                                sb.Append((char)buffer[c]);
                            string url = sb.ToString();
                            int rects = PdfiumNative.FPDFLink_CountRects(web, i);
                            for (int k = 0; k < rects; k++)
                            {
                                if (PdfiumNative.FPDFLink_GetRect(web, i, k, out double l, out double t, out double rr, out double b) == 0)
                                    continue;
                                var bounds = new PdfRect(Math.Min(l, rr), Math.Min(b, t), Math.Max(l, rr), Math.Max(b, t));
                                if (!links.Exists(x => x.Bounds.IntersectsWith(bounds)))
                                    links.Add(new PdfLink(bounds, null, url, null));
                            }
                        }
                    }
                    finally
                    {
                        PdfiumNative.FPDFLink_CloseWebLinks(web);
                    }
                }
            }
            return _links = links;
        }
    }

    internal static void ReadAction(IntPtr doc, IntPtr action, out PdfDestination? target, out string? uri, out string? file)
    {
        target = null;
        uri = null;
        file = null;
        switch ((int)PdfiumNative.FPDFAction_GetType(action).Value)
        {
            case PdfiumConstants.PDFACTION_GOTO:
                IntPtr dest = PdfiumNative.FPDFAction_GetDest(doc, action);
                if (dest != IntPtr.Zero)
                    target = PdfDestination.Read(doc, dest);
                break;
            case PdfiumConstants.PDFACTION_URI:
                uri = PdfiumLibrary.GetAscii((b, l) => PdfiumNative.FPDFAction_GetURIPath(doc, action, (void*)b, l));
                break;
            case PdfiumConstants.PDFACTION_LAUNCH:
            case PdfiumConstants.PDFACTION_REMOTEGOTO:
                file = PdfiumLibrary.GetAscii((b, l) => PdfiumNative.FPDFAction_GetFilePath(action, (void*)b, l));
                break;
        }
    }

    /// <summary>The link at a point of the page, or null.</summary>
    public PdfLink? GetLinkAt(PdfPoint point)
    {
        PdfLink? found = null;
        foreach (PdfLink link in Links)
        {
            if (link.Bounds.Contains(point))
                found = link;
        }
        return found;
    }

    // ---- annotations ----

    /// <summary>The annotations of the page (a snapshot; refreshed after changes).</summary>
    public IReadOnlyList<PdfAnnotation> Annotations
    {
        get
        {
            IReadOnlyList<PdfAnnotation>? list = _annotations;
            if (list != null)
                return list;
            lock (PdfiumLibrary.Sync)
                return _annotations = PdfAnnotation.ReadAll(this);
        }
    }

    /// <summary>The topmost annotation (not a link or a form field) at a point, or null.</summary>
    public PdfAnnotation? GetAnnotationAt(PdfPoint point)
    {
        IReadOnlyList<PdfAnnotation> list = Annotations;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            PdfAnnotation a = list[i];
            if (a.Type is PdfAnnotationType.Link or PdfAnnotationType.Widget or PdfAnnotationType.Popup || a.IsHidden)
                continue;
            if (a.Bounds.Inflate(2).Contains(point))
                return a;
        }
        return null;
    }

    public override string ToString() => $"Page {Index + 1}";
}

/// <summary>A link of a page: a destination in the document, a web address or a file.</summary>
public sealed record PdfLink(PdfRect Bounds, PdfDestination? Destination, string? Uri, string? FilePath);

/// <summary>A place in the document: a page, and optionally a point on it and a zoom.</summary>
public sealed record PdfDestination(int PageIndex, PdfPoint? Location, double? Zoom)
{
    internal static PdfDestination? Read(IntPtr doc, IntPtr dest)
    {
        int index = PdfiumNative.FPDFDest_GetDestPageIndex(doc, dest);
        if (index < 0)
            return null;
        PdfPoint? location = null;
        double? zoom = null;
        if (PdfiumNative.FPDFDest_GetLocationInPage(dest, out int hasX, out int hasY, out int hasZoom, out float x, out float y, out float z) != 0)
        {
            if (hasX != 0 || hasY != 0)
                location = new PdfPoint(hasX != 0 ? x : double.NaN, hasY != 0 ? y : double.NaN);
            if (hasZoom != 0 && z > 0)
                zoom = z;
        }
        return new PdfDestination(index, location, zoom);
    }
}
