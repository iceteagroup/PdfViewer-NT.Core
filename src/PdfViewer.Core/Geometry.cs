// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;

namespace PdfEngine;

/// <summary>A point in PDF page space (points, 1/72 inch; y grows upwards).</summary>
public readonly record struct PdfPoint(double X, double Y);

/// <summary>A rectangle in PDF page space (points; y grows upwards, so <see cref="Top"/> &gt;= <see cref="Bottom"/>).</summary>
public readonly record struct PdfRect(double Left, double Bottom, double Right, double Top)
{
    public double Width => Right - Left;
    public double Height => Top - Bottom;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>A normalized rectangle from two corners in any order.</summary>
    public static PdfRect FromPoints(PdfPoint a, PdfPoint b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    public bool Contains(PdfPoint p) => p.X >= Left && p.X <= Right && p.Y >= Bottom && p.Y <= Top;

    public bool IntersectsWith(PdfRect r) => r.Left < Right && r.Right > Left && r.Bottom < Top && r.Top > Bottom;

    public bool Contains(PdfRect r) => r.Left >= Left && r.Right <= Right && r.Bottom >= Bottom && r.Top <= Top;

    public PdfRect Intersect(PdfRect r) =>
        new(Math.Max(Left, r.Left), Math.Max(Bottom, r.Bottom), Math.Min(Right, r.Right), Math.Min(Top, r.Top));

    public PdfRect Union(PdfRect r) =>
        new(Math.Min(Left, r.Left), Math.Min(Bottom, r.Bottom), Math.Max(Right, r.Right), Math.Max(Top, r.Top));

    public PdfRect Inflate(double d) => new(Left - d, Bottom - d, Right + d, Top + d);
}

/// <summary>A point in view space (device independent pixels; y grows downwards).</summary>
public readonly record struct ViewPoint(double X, double Y)
{
    public static ViewPoint operator +(ViewPoint a, ViewPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static ViewPoint operator -(ViewPoint a, ViewPoint b) => new(a.X - b.X, a.Y - b.Y);
    public double DistanceTo(ViewPoint p) => Math.Sqrt((X - p.X) * (X - p.X) + (Y - p.Y) * (Y - p.Y));
}

/// <summary>A size in view space (device independent pixels).</summary>
public readonly record struct ViewSize(double Width, double Height);

/// <summary>A rectangle in view space (device independent pixels; y grows downwards).</summary>
public readonly record struct ViewRect(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public ViewPoint Center => new(X + Width / 2, Y + Height / 2);

    public static ViewRect FromLTRB(double left, double top, double right, double bottom) =>
        new(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top));

    public static ViewRect FromPoints(ViewPoint a, ViewPoint b) => FromLTRB(a.X, a.Y, b.X, b.Y);

    public bool Contains(ViewPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public bool IntersectsWith(ViewRect r) => r.X < Right && r.Right > X && r.Y < Bottom && r.Bottom > Y;

    public ViewRect Intersect(ViewRect r)
    {
        double l = Math.Max(X, r.X), t = Math.Max(Y, r.Y), rr = Math.Min(Right, r.Right), b = Math.Min(Bottom, r.Bottom);
        return rr <= l || b <= t ? default : new ViewRect(l, t, rr - l, b - t);
    }

    public ViewRect Offset(double dx, double dy) => new(X + dx, Y + dy, Width, Height);

    public ViewRect Inflate(double d) => new(X - d, Y - d, Width + 2 * d, Height + 2 * d);
}

/// <summary>An ARGB color.</summary>
public readonly record struct PdfColor(byte A, byte R, byte G, byte B)
{
    public static PdfColor FromRgb(byte r, byte g, byte b) => new(255, r, g, b);
    public static PdfColor FromArgb(byte a, byte r, byte g, byte b) => new(a, r, g, b);
    public PdfColor WithAlpha(byte a) => new(a, R, G, B);

    public static readonly PdfColor Black = FromRgb(0, 0, 0);
    public static readonly PdfColor White = FromRgb(255, 255, 255);
    public static readonly PdfColor Red = FromRgb(220, 38, 38);
    public static readonly PdfColor Blue = FromRgb(37, 99, 235);
    public static readonly PdfColor Green = FromRgb(22, 163, 74);
    public static readonly PdfColor Yellow = FromRgb(255, 221, 0);

    /// <summary>The color as 0xAARRGGBB.</summary>
    public uint ToArgb() => (uint)(A << 24 | R << 16 | G << 8 | B);

    public static PdfColor FromArgb(uint argb) => new((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

/// <summary>An affine transform (x' = A·x + C·y + E, y' = B·x + D·y + F), as in PDF.</summary>
public readonly record struct PdfMatrix(double A, double B, double C, double D, double E, double F)
{
    public static readonly PdfMatrix Identity = new(1, 0, 0, 1, 0, 0);

    public (double X, double Y) Transform(double x, double y) => (A * x + C * y + E, B * x + D * y + F);

    /// <summary>This transform followed by <paramref name="m"/>.</summary>
    public PdfMatrix Then(PdfMatrix m) => new(
        A * m.A + B * m.C, A * m.B + B * m.D,
        C * m.A + D * m.C, C * m.B + D * m.D,
        E * m.A + F * m.C + m.E, E * m.B + F * m.D + m.F);

    public PdfMatrix Invert()
    {
        double det = A * D - B * C;
        if (Math.Abs(det) < 1e-12)
            return Identity;
        double ia = D / det, ib = -B / det, ic = -C / det, id = A / det;
        return new PdfMatrix(ia, ib, ic, id, -(E * ia + F * ic), -(E * ib + F * id));
    }
}
