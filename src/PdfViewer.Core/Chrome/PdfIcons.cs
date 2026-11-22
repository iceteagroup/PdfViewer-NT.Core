// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace PdfEngine;

/// <summary>The icons of the viewer's toolbars, menus and panels.</summary>
public enum PdfIcon
{
    Menu, Sidebar, FitWidth, FitPage, ZoomIn, ZoomOut, Hand, Select, Search, Comments,
    Previous, Next, Up, Down, ChevronDown, Back, Forward,
    Highlight, Underline, StrikeOut, Draw, Text, Note, Stamp, Signature, FormFields,
    Undo, Redo, Delete, RedactArea, RedactText, Apply, Close,
    Pages, Outline, Attachment, Open, Save, SaveAs, Print, Rotate, SinglePage, TwoPages, Properties, More, Add, Flatten,
}

/// <summary>How a layer of an icon is drawn.</summary>
public enum PdfIconPaint
{
    /// <summary>A stroke in the icon's color (the theme's foreground, or the accent when active).</summary>
    Stroke,
    /// <summary>A fill in the icon's color.</summary>
    Fill,
}

/// <summary>A path of an icon: SVG path data on a 24×24 grid, stroked or filled, in the icon's color or a fixed one.</summary>
public sealed record PdfIconLayer(string PathData, PdfIconPaint Paint = PdfIconPaint.Stroke, PdfColor? Color = null, double StrokeWidth = 1.75)
{
    private IReadOnlyList<PdfIconSegment>? _segments;

    /// <summary>The path as moves, lines, cubic curves and closes (arcs and quadratic curves converted).</summary>
    public IReadOnlyList<PdfIconSegment> Segments => _segments ??= PdfIconPath.Parse(PathData);
}

/// <summary>An icon: one or more layers on a 24×24 grid.</summary>
public sealed class PdfIconData
{
    public PdfIconData(params PdfIconLayer[] layers)
    {
        if (layers.Length == 0)
            throw new ArgumentException("An icon needs a layer.", nameof(layers));
        Layers = layers;
    }

    /// <summary>The grid size of the path data.</summary>
    public const double GridSize = 24;

    public IReadOnlyList<PdfIconLayer> Layers { get; }

    /// <summary>An icon from SVG path data on a 24×24 grid, stroked in the icon's color.</summary>
    public static PdfIconData FromSvgPath(string pathData, PdfIconPaint paint = PdfIconPaint.Stroke) =>
        new(new PdfIconLayer(pathData, paint));

    /// <summary>Checks that every layer parses (throws FormatException otherwise).</summary>
    public PdfIconData Validate()
    {
        foreach (PdfIconLayer layer in Layers)
            _ = layer.Segments;
        return this;
    }
}

/// <summary>
/// The icons a viewer shows: the built-in set, with any icon replaced by the application
/// (<c>viewer.Icons[PdfIcon.Save] = PdfIconData.FromSvgPath(...)</c>).
/// </summary>
public sealed class PdfIconSet
{
    private readonly Dictionary<PdfIcon, PdfIconData> _overrides = new();

    /// <summary>An icon (the application's replacement, or the built-in one).</summary>
    public PdfIconData this[PdfIcon icon]
    {
        get => _overrides.TryGetValue(icon, out PdfIconData? data) ? data : Default(icon);
        set
        {
            _overrides[icon] = value?.Validate() ?? throw new ArgumentNullException(nameof(value));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Restores the built-in icon.</summary>
    public void Reset(PdfIcon icon)
    {
        if (_overrides.Remove(icon))
            Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>An icon was replaced: the toolbars redraw.</summary>
    public event EventHandler? Changed;

    private static readonly Dictionary<PdfIcon, PdfIconData> s_default = Build();

    /// <summary>The built-in icon.</summary>
    public static PdfIconData Default(PdfIcon icon) => s_default[icon];

    private static PdfIconLayer S(string d) => new(d);

    private static Dictionary<PdfIcon, PdfIconData> Build()
    {
        // Line icons on a 24-unit grid: 1.75 strokes with round caps and joins, 20 units of artwork, 2 of margin.
        var d = new Dictionary<PdfIcon, PdfIconData>
        {
            [PdfIcon.Menu] = new(S("M4 7h16M4 12h16M4 17h16")),
            [PdfIcon.Sidebar] = new(S("M5.5 4.5h13a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2v-11a2 2 0 0 1 2-2zM9.5 4.5v15")),
            [PdfIcon.FitWidth] = new(S("M4 5v14M20 5v14M7.5 12h9M10 9l-2.5 3 2.5 3M14 9l2.5 3-2.5 3")),
            [PdfIcon.FitPage] = new(S("M4 9V5.5A1.5 1.5 0 0 1 5.5 4H9M15 4h3.5A1.5 1.5 0 0 1 20 5.5V9M20 15v3.5a1.5 1.5 0 0 1-1.5 1.5H15M9 20H5.5A1.5 1.5 0 0 1 4 18.5V15")),
            [PdfIcon.ZoomIn] = new(S("M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0zM8.5 12h7M12 8.5v7")),
            [PdfIcon.ZoomOut] = new(S("M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0zM8.5 12h7")),
            [PdfIcon.Hand] = new(S("M8 13V6.5a1.5 1.5 0 0 1 3 0V12M11 11V5a1.5 1.5 0 0 1 3 0v6M14 11V6.5a1.5 1.5 0 0 1 3 0V14a6 6 0 0 1-6 6h-.6a6 6 0 0 1-4.8-2.4L3.8 14a1.5 1.5 0 0 1 2.4-1.8L8 14.5")),
            [PdfIcon.Select] = new(S("M5 4l13 6.5-5.6 1.6L10.8 18zM12.4 12.1l5 5")),
            [PdfIcon.Search] = new(S("M4.5 11a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0-13 0zM20 20l-4.2-4.2")),
            [PdfIcon.Comments] = new(S("M6.5 4.5h11a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H11L7 20v-3.5h-.5a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2zM8.5 9h7M8.5 12H13")),
            [PdfIcon.Previous] = new(S("M15 6l-6 6 6 6")),
            [PdfIcon.Next] = new(S("M9 6l6 6-6 6")),
            [PdfIcon.Up] = new(S("M6 15l6-6 6 6")),
            [PdfIcon.Down] = new(S("M6 9l6 6 6-6")),
            [PdfIcon.ChevronDown] = new(S("M8 10l4 4 4-4")),
            [PdfIcon.Back] = new(S("M20 12H5M10 6l-6 6 6 6")),
            [PdfIcon.Forward] = new(S("M4 12h15M14 6l6 6-6 6")),
            [PdfIcon.Highlight] = new(S("M9 15l-2 3h6l-1-2M9 15l7.5-9.5a1.6 1.6 0 0 1 2.5 2L11.5 17z"), new PdfIconLayer("M4 21h16", PdfIconPaint.Stroke, PdfColor.FromRgb(245, 196, 0), 3)),
            [PdfIcon.Underline] = new(S("M7 4.5v6a5 5 0 0 0 10 0v-6M5.5 20h13")),
            [PdfIcon.StrikeOut] = new(S("M16.5 7.5A4 3.5 0 0 0 12 5c-2.5 0-4 1.3-4 3 0 1.5 1 2.4 3 3M4.5 12.5h15M8 16.5c.7 1.6 2.2 2.5 4 2.5 2.5 0 4.3-1.3 4.3-3.2 0-.8-.3-1.5-.8-2")),
            [PdfIcon.Draw] = new(S("M4 20c3-1 4-3.5 7-3.5s3 2 6 1.5M14.5 5.5l3 3L10 16l-3.5.5.5-3.5z")),
            [PdfIcon.Text] = new(S("M5.5 6.5V5h13v1.5M12 5v14M9.5 19h5")),
            [PdfIcon.Note] = new(S("M5 4.5h14v10l-5 5H5zM14 19.5v-5h5M8.5 9h7M8.5 12h4")),
            [PdfIcon.Stamp] = new(S("M9 13V9.5a3 3 0 1 1 6 0V13M4.5 13h15v4h-15zM6.5 20.5h11")),
            [PdfIcon.Signature] = new(S("M3.5 16.5c2-4 3.5-9 5.5-9 2.5 0-1 9 1.5 9 1.6 0 2.4-3.5 3.8-3.5 1 0 .9 2.5 2.2 2.5 1 0 1.6-1 2.5-1.5M3.5 20.5h17")),
            [PdfIcon.FormFields] = new(S("M5.5 7h13a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2zM7 10v4")),
            [PdfIcon.Undo] = new(S("M9 7L5 11l4 4M5 11h9a5 5 0 0 1 0 10h-3")),
            [PdfIcon.Redo] = new(S("M15 7l4 4-4 4M19 11h-9a5 5 0 0 0 0 10h3")),
            [PdfIcon.Delete] = new(S("M4.5 7h15M9.5 7V4.5h5V7M6.5 7l1 13h9l1-13M10.5 11v5.5M13.5 11v5.5")),
            [PdfIcon.RedactArea] = new(S("M5 6.5h14a1.5 1.5 0 0 1 1.5 1.5v8a1.5 1.5 0 0 1-1.5 1.5H5A1.5 1.5 0 0 1 3.5 16V8A1.5 1.5 0 0 1 5 6.5zM7 10.5h10M7 13.5h6")),
            [PdfIcon.RedactText] = new(S("M4 6.5h16M4 11.5h16M4 16.5h9"), new PdfIconLayer("M10 9.5h7a1 1 0 0 1 1 1v2a1 1 0 0 1-1 1h-7a1 1 0 0 1-1-1v-2a1 1 0 0 1 1-1z", PdfIconPaint.Fill)),
            [PdfIcon.Apply] = new(S("M5 12.5l4.5 4.5L19 7.5")),
            [PdfIcon.Close] = new(S("M6 6l12 12M18 6L6 18")),
            [PdfIcon.Pages] = new(S("M5.5 4h4a1 1 0 0 1 1 1v5.5a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1zM14.5 4h4a1 1 0 0 1 1 1v5.5a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1zM5.5 13.5h4a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1zM14.5 13.5h4a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1z")),
            [PdfIcon.Outline] = new(S("M9 6h11M12 12h8M12 18h8M4.5 6h.01M7.5 12h.01M7.5 18h.01")),
            [PdfIcon.Attachment] = new(S("M19 11.5l-7.4 7.4a4.5 4.5 0 0 1-6.4-6.4l7.8-7.8a3 3 0 0 1 4.2 4.2l-7.6 7.6a1.5 1.5 0 0 1-2.1-2.1l6.9-6.9")),
            [PdfIcon.Open] = new(S("M4 7.5a2 2 0 0 1 2-2h3.5l2 2H18a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2z")),
            [PdfIcon.Save] = new(S("M12 4v11M7.5 10.5L12 15l4.5-4.5M5 19.5h14")),
            [PdfIcon.SaveAs] = new(S("M10 4v9M6 9.5l4 4 4-4M4 19.5h9M16 20.5l.5-2.5 4-4 2 2-4 4z")),
            [PdfIcon.Print] = new(S("M7 9V4.5h10V9M7 17H5a1.5 1.5 0 0 1-1.5-1.5v-5A1.5 1.5 0 0 1 5 9h14a1.5 1.5 0 0 1 1.5 1.5v5A1.5 1.5 0 0 1 19 17h-2M7 14h10v6H7z")),
            [PdfIcon.Rotate] = new(S("M19 12a7 7 0 1 1-2.1-5M19 4.5V9h-4.5")),
            [PdfIcon.SinglePage] = new(S("M7.5 4h9a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1h-9a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z")),
            [PdfIcon.TwoPages] = new(S("M4.5 5h5.5a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H4.5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1zM14 5h5.5a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H14a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z")),
            [PdfIcon.Properties] = new(S("M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0zM12 11v5M12 8h.01")),
            [PdfIcon.More] = new(new PdfIconLayer("M6 12h.01M12 12h.01M18 12h.01", PdfIconPaint.Stroke, null, 3)),
            [PdfIcon.Add] = new(S("M12 5v14M5 12h14")),
            [PdfIcon.Flatten] = new(S("M12 3.5l8 4.5-8 4.5-8-4.5zM4 12l8 4.5 8-4.5M4 16l8 4.5 8-4.5")),
        };
        foreach (PdfIcon icon in Enum.GetValues<PdfIcon>())
        {
            if (!d.ContainsKey(icon))
                throw new InvalidOperationException($"No built-in icon for {icon}.");
        }
        return d;
    }
}

/// <summary>A segment of an icon path.</summary>
public enum PdfIconSegmentKind
{
    /// <summary>Starts a figure at (X3, Y3).</summary>
    Move,
    /// <summary>A line to (X3, Y3).</summary>
    Line,
    /// <summary>A cubic Bézier curve with control points (X1, Y1), (X2, Y2) to (X3, Y3).</summary>
    Cubic,
    /// <summary>Closes the figure.</summary>
    Close,
}

/// <summary>A segment of an icon path, in grid units.</summary>
public readonly record struct PdfIconSegment(PdfIconSegmentKind Kind, double X1, double Y1, double X2, double Y2, double X3, double Y3);

/// <summary>Parses SVG path data into moves, lines, cubic curves and closes.</summary>
public static class PdfIconPath
{
    /// <summary>Parses SVG path data (M L H V C S Q T A Z, absolute and relative).</summary>
    /// <exception cref="FormatException">The data is not valid path data.</exception>
    public static IReadOnlyList<PdfIconSegment> Parse(string data)
    {
        var result = new List<PdfIconSegment>();
        var s = new Scanner(data);
        double cx = 0, cy = 0, startX = 0, startY = 0;
        double lastCtrlX = 0, lastCtrlY = 0;
        char last = ' ';
        char command = ' ';
        while (s.SkipSeparators())
        {
            if (char.IsLetter(s.Peek))
                command = s.Next();
            else if (command == ' ')
                throw new FormatException($"Path data must start with a command: \"{data}\".");
            else if (command is 'M')
                command = 'L';
            else if (command is 'm')
                command = 'l';
            bool rel = char.IsLower(command);
            double ox = rel ? cx : 0, oy = rel ? cy : 0;
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    cx = ox + s.Number(); cy = oy + s.Number();
                    startX = cx; startY = cy;
                    result.Add(new(PdfIconSegmentKind.Move, 0, 0, 0, 0, cx, cy));
                    break;
                case 'L':
                    cx = ox + s.Number(); cy = oy + s.Number();
                    result.Add(new(PdfIconSegmentKind.Line, 0, 0, 0, 0, cx, cy));
                    break;
                case 'H':
                    cx = ox + s.Number();
                    result.Add(new(PdfIconSegmentKind.Line, 0, 0, 0, 0, cx, cy));
                    break;
                case 'V':
                    cy = oy + s.Number();
                    result.Add(new(PdfIconSegmentKind.Line, 0, 0, 0, 0, cx, cy));
                    break;
                case 'C':
                {
                    double x1 = ox + s.Number(), y1 = oy + s.Number(), x2 = ox + s.Number(), y2 = oy + s.Number();
                    cx = ox + s.Number(); cy = oy + s.Number();
                    result.Add(new(PdfIconSegmentKind.Cubic, x1, y1, x2, y2, cx, cy));
                    lastCtrlX = x2; lastCtrlY = y2;
                    break;
                }
                case 'S':
                {
                    bool smooth = char.ToUpperInvariant(last) is 'C' or 'S';
                    double x1 = smooth ? 2 * cx - lastCtrlX : cx, y1 = smooth ? 2 * cy - lastCtrlY : cy;
                    double x2 = ox + s.Number(), y2 = oy + s.Number();
                    cx = ox + s.Number(); cy = oy + s.Number();
                    result.Add(new(PdfIconSegmentKind.Cubic, x1, y1, x2, y2, cx, cy));
                    lastCtrlX = x2; lastCtrlY = y2;
                    break;
                }
                case 'Q':
                {
                    double qx = ox + s.Number(), qy = oy + s.Number();
                    double ex = ox + s.Number(), ey = oy + s.Number();
                    AddQuadratic(result, cx, cy, qx, qy, ex, ey);
                    lastCtrlX = qx; lastCtrlY = qy;
                    cx = ex; cy = ey;
                    break;
                }
                case 'T':
                {
                    bool smooth = char.ToUpperInvariant(last) is 'Q' or 'T';
                    double qx = smooth ? 2 * cx - lastCtrlX : cx, qy = smooth ? 2 * cy - lastCtrlY : cy;
                    double ex = ox + s.Number(), ey = oy + s.Number();
                    AddQuadratic(result, cx, cy, qx, qy, ex, ey);
                    lastCtrlX = qx; lastCtrlY = qy;
                    cx = ex; cy = ey;
                    break;
                }
                case 'A':
                {
                    double rx = s.Number(), ry = s.Number(), rotation = s.Number();
                    bool large = s.Flag(), sweep = s.Flag();
                    double ex = ox + s.Number(), ey = oy + s.Number();
                    AddArc(result, cx, cy, rx, ry, rotation, large, sweep, ex, ey);
                    cx = ex; cy = ey;
                    break;
                }
                case 'Z':
                    result.Add(new(PdfIconSegmentKind.Close, 0, 0, 0, 0, startX, startY));
                    cx = startX; cy = startY;
                    break;
                default:
                    throw new FormatException($"Unknown path command '{command}' in \"{data}\".");
            }
            last = command;
        }
        return result;
    }

    private static void AddQuadratic(List<PdfIconSegment> result, double x0, double y0, double qx, double qy, double x, double y) =>
        result.Add(new(PdfIconSegmentKind.Cubic, x0 + 2.0 / 3 * (qx - x0), y0 + 2.0 / 3 * (qy - y0), x + 2.0 / 3 * (qx - x), y + 2.0 / 3 * (qy - y), x, y));

    // SVG arc to cubic Béziers (SVG 1.1 implementation notes, F.6.5 and F.6.6).
    private static void AddArc(List<PdfIconSegment> result, double x1, double y1, double rx, double ry, double angle, bool large, bool sweep, double x2, double y2)
    {
        if (x1 == x2 && y1 == y2)
            return;
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        if (rx == 0 || ry == 0)
        {
            result.Add(new(PdfIconSegmentKind.Line, 0, 0, 0, 0, x2, y2));
            return;
        }
        double phi = angle * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
        double dx = (x1 - x2) / 2, dy = (y1 - y2) / 2;
        double x1p = cos * dx + sin * dy, y1p = -sin * dx + cos * dy;
        double lambda = x1p * x1p / (rx * rx) + y1p * y1p / (ry * ry);
        if (lambda > 1)
        {
            rx *= Math.Sqrt(lambda);
            ry *= Math.Sqrt(lambda);
        }
        double num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
        double den = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
        double coef = Math.Sqrt(Math.Max(0, num / den)) * (large == sweep ? -1 : 1);
        double cxp = coef * rx * y1p / ry, cyp = -coef * ry * x1p / rx;
        double ccx = cos * cxp - sin * cyp + (x1 + x2) / 2, ccy = sin * cxp + cos * cyp + (y1 + y2) / 2;
        static double Angle(double ux, double uy, double vx, double vy)
        {
            double a = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
            return a;
        }
        double theta1 = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
        double delta = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
        if (!sweep && delta > 0)
            delta -= 2 * Math.PI;
        else if (sweep && delta < 0)
            delta += 2 * Math.PI;
        int parts = (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2));
        double step = delta / parts;
        double t = 4.0 / 3 * Math.Tan(step / 4);
        for (int i = 0; i < parts; i++)
        {
            double a1 = theta1 + i * step, a2 = a1 + step;
            double cos1 = Math.Cos(a1), sin1 = Math.Sin(a1), cos2 = Math.Cos(a2), sin2 = Math.Sin(a2);
            (double, double) Map(double x, double y) => (cos * rx * x - sin * ry * y + ccx, sin * rx * x + cos * ry * y + ccy);
            (double c1x, double c1y) = Map(cos1 - t * sin1, sin1 + t * cos1);
            (double c2x, double c2y) = Map(cos2 + t * sin2, sin2 - t * cos2);
            (double ex, double ey) = i == parts - 1 ? (x2, y2) : Map(cos2, sin2);
            result.Add(new(PdfIconSegmentKind.Cubic, c1x, c1y, c2x, c2y, ex, ey));
        }
    }

    private ref struct Scanner(string text)
    {
        private int _pos;
        private readonly string _text = text;

        public char Peek => _text[_pos];

        public char Next() => _text[_pos++];

        /// <summary>Skips spaces and commas; false at the end.</summary>
        public bool SkipSeparators()
        {
            while (_pos < _text.Length && (char.IsWhiteSpace(_text[_pos]) || _text[_pos] == ','))
                _pos++;
            return _pos < _text.Length;
        }

        public double Number()
        {
            if (!SkipSeparators())
                throw new FormatException($"A number is missing at the end of \"{_text}\".");
            int start = _pos;
            if (_text[_pos] is '+' or '-')
                _pos++;
            bool digits = false, dot = false;
            while (_pos < _text.Length)
            {
                char c = _text[_pos];
                if (char.IsAsciiDigit(c))
                {
                    digits = true;
                    _pos++;
                }
                else if (c == '.' && !dot)
                {
                    dot = true;
                    _pos++;
                }
                else
                {
                    break;
                }
            }
            if (digits && _pos < _text.Length && _text[_pos] is 'e' or 'E')
            {
                int save = _pos++;
                if (_pos < _text.Length && _text[_pos] is '+' or '-')
                    _pos++;
                if (_pos < _text.Length && char.IsAsciiDigit(_text[_pos]))
                {
                    while (_pos < _text.Length && char.IsAsciiDigit(_text[_pos]))
                        _pos++;
                }
                else
                {
                    _pos = save;
                }
            }
            if (!digits)
                throw new FormatException($"A number was expected at {start} in \"{_text}\".");
            return double.Parse(_text.AsSpan(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>An arc flag: a single 0 or 1 (flags may be written without separators, as "013").</summary>
        public bool Flag()
        {
            if (!SkipSeparators() || _text[_pos] is not ('0' or '1'))
                throw new FormatException($"An arc flag (0 or 1) was expected at {_pos} in \"{_text}\".");
            return _text[_pos++] == '1';
        }
    }
}
