// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using PdfEngine.Interop;

namespace PdfEngine.Rendering;

/// <summary>Pixels rendered by PDFium: 32 bits per pixel, B, G, R, A in memory (opaque).</summary>
public sealed class PdfBitmap
{
    public PdfBitmap(int width, int height)
    {
        Width = width;
        Height = height;
        Stride = width * 4;
        Pixels = new byte[Stride * height];
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }

    /// <summary>The pixels, row by row from the top, B G R A.</summary>
    public byte[] Pixels { get; }

    /// <summary>The color of a pixel (for tests).</summary>
    public PdfColor GetPixel(int x, int y)
    {
        int i = y * Stride + x * 4;
        return PdfColor.FromArgb(Pixels[i + 3], Pixels[i + 2], Pixels[i + 1], Pixels[i]);
    }
}

/// <summary>What is drawn.</summary>
[Flags]
public enum PdfRenderFlags
{
    None = 0,
    /// <summary>Annotations (comments, stamps, markup).</summary>
    Annotations = 1,
    /// <summary>Form fields, through the form filler (their current values, the focused field, its caret).</summary>
    FormFields = 2,
    /// <summary>For printing (annotations without the Print flag are left out; text is not anti-aliased).</summary>
    Printing = 4,
    Grayscale = 8,
    Default = Annotations | FormFields,
}

/// <summary>Renders pages with PDFium.</summary>
public static unsafe class PdfRenderer
{
    /// <summary>The size in pixels of a page drawn at <paramref name="scale"/> (pixels per point) and a view rotation (quarter turns).</summary>
    public static (int Width, int Height) GetPixelSize(PdfPage page, double scale, int rotation)
    {
        PdfSize size = page.Size;
        int w = Math.Max(1, (int)Math.Round(size.Width * scale));
        int h = Math.Max(1, (int)Math.Round(size.Height * scale));
        return (rotation & 1) == 1 ? (h, w) : (w, h);
    }

    /// <summary>
    /// Renders a region of a page. The page is drawn at <paramref name="scale"/> pixels per point and rotated by
    /// <paramref name="rotation"/> quarter turns clockwise; (<paramref name="x"/>, <paramref name="y"/>) is the
    /// top-left corner of the region in that image.
    /// </summary>
    public static PdfBitmap Render(PdfPage page, double scale, int rotation, int x, int y, int width, int height,
        PdfRenderFlags flags = PdfRenderFlags.Default, PdfColor? background = null)
    {
        var bitmap = new PdfBitmap(Math.Max(1, width), Math.Max(1, height));
        RenderInto(page, bitmap, scale, rotation, x, y, flags, background ?? PdfColor.White);
        return bitmap;
    }

    /// <summary>Renders a whole page fitting in a box (thumbnails), keeping its proportions.</summary>
    public static PdfBitmap RenderThumbnail(PdfPage page, int maxWidth, int maxHeight, int rotation = 0)
    {
        PdfSize size = page.Size;
        double w = (rotation & 1) == 1 ? size.Height : size.Width;
        double h = (rotation & 1) == 1 ? size.Width : size.Height;
        double scale = Math.Min(maxWidth / w, maxHeight / h);
        (int pw, int ph) = GetPixelSize(page, scale, rotation);
        return Render(page, scale, rotation, 0, 0, pw, ph, PdfRenderFlags.Default);
    }

    internal static void RenderInto(PdfPage page, PdfBitmap target, double scale, int rotation, int x, int y, PdfRenderFlags flags, PdfColor background)
    {
        rotation &= 3;
        (int fullW, int fullH) = GetPixelSize(page, scale, rotation);
        int nativeFlags = 0;
        if (flags.HasFlag(PdfRenderFlags.Annotations))
            nativeFlags |= PdfiumConstants.FPDF_ANNOT;
        if (flags.HasFlag(PdfRenderFlags.Printing))
            nativeFlags |= PdfiumConstants.FPDF_PRINTING;
        if (flags.HasFlag(PdfRenderFlags.Grayscale))
            nativeFlags |= PdfiumConstants.FPDF_GRAYSCALE;
        fixed (byte* pixels = target.Pixels)
        {
            lock (PdfiumLibrary.Sync)
            {
                if (page.Document.IsDisposed)
                    return;
                IntPtr handle = page.Handle;
                IntPtr bitmap = PdfiumNative.FPDFBitmap_CreateEx(target.Width, target.Height, PdfiumConstants.FPDFBitmap_BGRA, pixels, target.Stride);
                if (bitmap == IntPtr.Zero)
                    throw new PdfException("PDFium could not create a bitmap.");
                try
                {
                    PdfiumNative.FPDFBitmap_FillRect(bitmap, 0, 0, target.Width, target.Height, background.ToArgb() | 0xFF000000);
                    PdfiumNative.FPDF_RenderPageBitmap(bitmap, handle, -x, -y, fullW, fullH, rotation, nativeFlags);
                    IntPtr form = page.Document.Form.Handle;
                    if (flags.HasFlag(PdfRenderFlags.FormFields) && form != IntPtr.Zero)
                        PdfiumNative.FPDF_FFLDraw(form, bitmap, handle, -x, -y, fullW, fullH, rotation, nativeFlags);
                }
                finally
                {
                    PdfiumNative.FPDFBitmap_Destroy(bitmap);
                }
            }
        }
    }
}
