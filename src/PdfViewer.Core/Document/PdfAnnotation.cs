// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using PdfEngine.Interop;

namespace PdfEngine;

/// <summary>The annotation subtypes (PDF 32000-1 12.5.6; the values of PDFium's FPDF_ANNOT_*).</summary>
public enum PdfAnnotationType
{
    Unknown = 0, Text = 1, Link = 2, FreeText = 3, Line = 4, Square = 5, Circle = 6, Polygon = 7, PolyLine = 8,
    Highlight = 9, Underline = 10, Squiggly = 11, StrikeOut = 12, Stamp = 13, Caret = 14, Ink = 15, Popup = 16,
    FileAttachment = 17, Sound = 18, Movie = 19, Widget = 20, Screen = 21, PrinterMark = 22, TrapNet = 23,
    Watermark = 24, ThreeD = 25, RichMedia = 26, XfaWidget = 27, Redact = 28,
}

/// <summary>The kinds of form fields.</summary>
public enum PdfFormFieldType
{
    None = 0, PushButton = 1, CheckBox = 2, RadioButton = 3, ComboBox = 4, ListBox = 5, TextField = 6, Signature = 7,
}

/// <summary>A snapshot of an annotation of a page (comments, markup, stamps, form field widgets, links...).</summary>
public sealed unsafe class PdfAnnotation
{
    internal PdfAnnotation() { }

    public int PageIndex { get; private init; }

    /// <summary>The index of the annotation in the page's /Annots array when the snapshot was taken.</summary>
    public int Index { get; private init; }

    public PdfAnnotationType Type { get; private init; }

    /// <summary>The annotation rectangle (page space).</summary>
    public PdfRect Bounds { get; private init; }

    /// <summary>The text of the annotation (/Contents): the comment.</summary>
    public string Contents { get; private init; } = string.Empty;

    /// <summary>The author (/T).</summary>
    public string Author { get; private init; } = string.Empty;

    /// <summary>The subject (/Subj).</summary>
    public string Subject { get; private init; } = string.Empty;

    /// <summary>The unique name (/NM), or an empty string.</summary>
    public string Name { get; private init; } = string.Empty;

    /// <summary>The modification date (/M).</summary>
    public DateTime? ModificationDate { get; private init; }

    /// <summary>The color (/C), or null.</summary>
    public PdfColor? Color { get; private init; }

    /// <summary>The highlighted areas of a text markup annotation (page space), or empty.</summary>
    public IReadOnlyList<PdfRect> QuadBounds { get; private init; } = [];

    /// <summary>True when the annotation is hidden.</summary>
    public bool IsHidden { get; private init; }

    /// <summary>The index of the annotation this one replies to (/IRT), or -1.</summary>
    public int InReplyToIndex { get; private init; } = -1;

    /// <summary>The form field of a widget annotation.</summary>
    public string FieldName { get; private init; } = string.Empty;
    public PdfFormFieldType FieldType { get; private init; }
    public string FieldValue { get; private init; } = string.Empty;

    /// <summary>The file of a file attachment annotation, or null.</summary>
    public PdfAttachment? Attachment { get; private init; }

    /// <summary>True for annotations listed as comments: notes and markup with text, stamps, ink, shapes...</summary>
    public bool IsComment => Type switch
    {
        PdfAnnotationType.Link or PdfAnnotationType.Widget or PdfAnnotationType.Popup or PdfAnnotationType.XfaWidget
            or PdfAnnotationType.PrinterMark or PdfAnnotationType.TrapNet or PdfAnnotationType.Watermark
            or PdfAnnotationType.Unknown => false,
        _ => !IsHidden,
    };

    /// <summary>A short text describing the annotation type.</summary>
    public string TypeName => Type switch
    {
        PdfAnnotationType.Text => "Note",
        PdfAnnotationType.FreeText => "Text box",
        PdfAnnotationType.Square => "Rectangle",
        PdfAnnotationType.Circle => "Ellipse",
        PdfAnnotationType.PolyLine => "Polyline",
        PdfAnnotationType.StrikeOut => "Strikeout",
        PdfAnnotationType.Ink => "Drawing",
        PdfAnnotationType.FileAttachment => "File",
        PdfAnnotationType.Stamp when !string.IsNullOrEmpty(Subject) => Subject,
        _ => Type.ToString(),
    };

    public override string ToString() => $"{TypeName} (page {PageIndex + 1}): {Contents}";

    internal static IReadOnlyList<PdfAnnotation> ReadAll(PdfPage page)
    {
        var list = new List<PdfAnnotation>();
        IntPtr handle = page.Handle;
        IntPtr form = page.Document.Form.Handle;
        int count = PdfiumNative.FPDFPage_GetAnnotCount(handle);
        for (int i = 0; i < count; i++)
        {
            IntPtr annot = PdfiumNative.FPDFPage_GetAnnot(handle, i);
            if (annot == IntPtr.Zero)
                continue;
            try
            {
                list.Add(Read(page, handle, form, annot, i));
            }
            finally
            {
                PdfiumNative.FPDFPage_CloseAnnot(annot);
            }
        }
        return list;
    }

    private static PdfAnnotation Read(PdfPage page, IntPtr pageHandle, IntPtr form, IntPtr annot, int index)
    {
        var type = (PdfAnnotationType)PdfiumNative.FPDFAnnot_GetSubtype(annot);
        PdfiumNative.FPDFAnnot_GetRect(annot, out FS_RECTF r);
        string Get(string key) => PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAnnot_GetStringValue(annot, key, (void*)b, l));
        PdfColor? color = null;
        if (PdfiumNative.FPDFAnnot_HasKey(annot, "C") != 0 && PdfiumNative.FPDFAnnot_GetColor(annot, 0, out uint cr, out uint cg, out uint cb, out uint ca) != 0)
            color = PdfColor.FromArgb((byte)ca, (byte)cr, (byte)cg, (byte)cb);
        var quads = new List<PdfRect>();
        nuint quadCount = PdfiumNative.FPDFAnnot_CountAttachmentPoints(annot);
        for (nuint q = 0; q < quadCount && q < 10000; q++)
        {
            if (PdfiumNative.FPDFAnnot_GetAttachmentPoints(annot, q, out FS_QUADPOINTSF p) != 0)
            {
                double l = Math.Min(Math.Min(p.X1, p.X2), Math.Min(p.X3, p.X4));
                double rr = Math.Max(Math.Max(p.X1, p.X2), Math.Max(p.X3, p.X4));
                double b = Math.Min(Math.Min(p.Y1, p.Y2), Math.Min(p.Y3, p.Y4));
                double t = Math.Max(Math.Max(p.Y1, p.Y2), Math.Max(p.Y3, p.Y4));
                quads.Add(new PdfRect(l, b, rr, t));
            }
        }
        int replyTo = -1;
        if (PdfiumNative.FPDFAnnot_HasKey(annot, "IRT") != 0)
        {
            IntPtr parent = PdfiumNative.FPDFAnnot_GetLinkedAnnot(annot, "IRT");
            if (parent != IntPtr.Zero)
            {
                replyTo = PdfiumNative.FPDFPage_GetAnnotIndex(pageHandle, parent);
                PdfiumNative.FPDFPage_CloseAnnot(parent);
            }
        }
        string fieldName = string.Empty, fieldValue = string.Empty;
        var fieldType = PdfFormFieldType.None;
        if (type == PdfAnnotationType.Widget && form != IntPtr.Zero)
        {
            fieldType = (PdfFormFieldType)Math.Max(0, PdfiumNative.FPDFAnnot_GetFormFieldType(form, annot));
            fieldName = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAnnot_GetFormFieldName(form, annot, (void*)b, l));
            fieldValue = PdfiumLibrary.GetUtf16((b, l) => PdfiumNative.FPDFAnnot_GetFormFieldValue(form, annot, (void*)b, l));
        }
        PdfAttachment? attachment = null;
        if (type == PdfAnnotationType.FileAttachment)
        {
            IntPtr file = PdfiumNative.FPDFAnnot_GetFileAttachment(annot);
            if (file != IntPtr.Zero)
                attachment = PdfAttachment.Read(file, index, page.Index);
        }
        int flags = PdfiumNative.FPDFAnnot_GetFlags(annot);
        return new PdfAnnotation
        {
            PageIndex = page.Index,
            Index = index,
            Type = type,
            Bounds = new PdfRect(Math.Min(r.Left, r.Right), Math.Min(r.Bottom, r.Top), Math.Max(r.Left, r.Right), Math.Max(r.Bottom, r.Top)),
            Contents = Get("Contents"),
            Author = Get("T"),
            Subject = Get("Subj"),
            Name = Get("NM"),
            ModificationDate = PdfDate.Parse(Get("M")),
            Color = color,
            QuadBounds = quads,
            IsHidden = (flags & PdfiumConstants.FPDF_ANNOT_FLAG_HIDDEN) != 0,
            InReplyToIndex = replyTo,
            FieldName = fieldName,
            FieldType = fieldType,
            FieldValue = fieldValue,
            Attachment = attachment,
        };
    }
}
