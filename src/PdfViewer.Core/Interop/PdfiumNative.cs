// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace PdfEngine.Interop;

/// <summary>
/// The PDFium functions the viewer uses (bblanchon/pdfium-binaries, the non-V8, non-XFA build). Every call must be
/// made while holding <see cref="PdfiumLibrary.Sync"/>: PDFium is not thread safe.
/// </summary>
internal static unsafe partial class PdfiumNative
{
    internal const string Lib = "pdfium";

    // fpdfview.h
    [LibraryImport(Lib)] internal static partial void FPDF_InitLibraryWithConfig(FPDF_LIBRARY_CONFIG* config);
    [LibraryImport(Lib)] internal static partial void FPDF_DestroyLibrary();
    [LibraryImport(Lib)] internal static partial IntPtr FPDF_LoadMemDocument64(void* data, nuint size, [MarshalAs(UnmanagedType.LPUTF8Str)] string? password);
    [LibraryImport(Lib)] internal static partial CULong FPDF_GetLastError();
    [LibraryImport(Lib)] internal static partial void FPDF_CloseDocument(IntPtr document);
    [LibraryImport(Lib)] internal static partial int FPDF_GetPageCount(IntPtr document);
    [LibraryImport(Lib)] internal static partial int FPDF_GetFileVersion(IntPtr document, out int version);
    [LibraryImport(Lib)] internal static partial CULong FPDF_GetDocPermissions(IntPtr document);
    [LibraryImport(Lib)] internal static partial int FPDF_GetPageSizeByIndexF(IntPtr document, int index, out FS_SIZEF size);
    [LibraryImport(Lib)] internal static partial IntPtr FPDF_LoadPage(IntPtr document, int index);
    [LibraryImport(Lib)] internal static partial void FPDF_ClosePage(IntPtr page);
    [LibraryImport(Lib)] internal static partial float FPDF_GetPageWidthF(IntPtr page);
    [LibraryImport(Lib)] internal static partial float FPDF_GetPageHeightF(IntPtr page);
    [LibraryImport(Lib)] internal static partial void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);
    [LibraryImport(Lib)] internal static partial int FPDF_PageToDevice(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, double pageX, double pageY, out int deviceX, out int deviceY);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFBitmap_CreateEx(int width, int height, int format, void* firstScan, int stride);
    [LibraryImport(Lib)] internal static partial int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
    [LibraryImport(Lib)] internal static partial void* FPDFBitmap_GetBuffer(IntPtr bitmap);
    [LibraryImport(Lib)] internal static partial int FPDFBitmap_GetWidth(IntPtr bitmap);
    [LibraryImport(Lib)] internal static partial int FPDFBitmap_GetHeight(IntPtr bitmap);
    [LibraryImport(Lib)] internal static partial int FPDFBitmap_GetStride(IntPtr bitmap);
    [LibraryImport(Lib)] internal static partial int FPDFBitmap_GetFormat(IntPtr bitmap);
    [LibraryImport(Lib)] internal static partial void FPDFBitmap_Destroy(IntPtr bitmap);

    // fpdf_doc.h
    [LibraryImport(Lib)] internal static partial IntPtr FPDFBookmark_GetFirstChild(IntPtr document, IntPtr bookmark);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFBookmark_GetNextSibling(IntPtr document, IntPtr bookmark);
    [LibraryImport(Lib)] internal static partial CULong FPDFBookmark_GetTitle(IntPtr bookmark, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial int FPDFBookmark_GetCount(IntPtr bookmark);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFBookmark_GetDest(IntPtr document, IntPtr bookmark);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFBookmark_GetAction(IntPtr bookmark);
    [LibraryImport(Lib)] internal static partial CULong FPDFAction_GetType(IntPtr action);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFAction_GetDest(IntPtr document, IntPtr action);
    [LibraryImport(Lib)] internal static partial CULong FPDFAction_GetURIPath(IntPtr document, IntPtr action, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial CULong FPDFAction_GetFilePath(IntPtr action, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial int FPDFDest_GetDestPageIndex(IntPtr document, IntPtr dest);
    [LibraryImport(Lib)] internal static partial int FPDFDest_GetLocationInPage(IntPtr dest, out int hasX, out int hasY, out int hasZoom, out float x, out float y, out float zoom);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFLink_GetLinkAtPoint(IntPtr page, double x, double y);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFLink_GetDest(IntPtr document, IntPtr link);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFLink_GetAction(IntPtr link);
    [LibraryImport(Lib)] internal static partial int FPDFLink_Enumerate(IntPtr page, ref int startPos, out IntPtr link);
    [LibraryImport(Lib)] internal static partial int FPDFLink_GetAnnotRect(IntPtr link, out FS_RECTF rect);
    [LibraryImport(Lib)] internal static partial CULong FPDF_GetMetaText(IntPtr document, [MarshalAs(UnmanagedType.LPUTF8Str)] string tag, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial CULong FPDF_GetPageLabel(IntPtr document, int index, void* buffer, CULong length);

    // fpdf_text.h
    [LibraryImport(Lib)] internal static partial IntPtr FPDFText_LoadPage(IntPtr page);
    [LibraryImport(Lib)] internal static partial void FPDFText_ClosePage(IntPtr textPage);
    [LibraryImport(Lib)] internal static partial int FPDFText_CountChars(IntPtr textPage);
    [LibraryImport(Lib)] internal static partial uint FPDFText_GetUnicode(IntPtr textPage, int index);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetCharBox(IntPtr textPage, int index, out double left, out double right, out double bottom, out double top);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetLooseCharBox(IntPtr textPage, int index, out FS_RECTF rect);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetCharOrigin(IntPtr textPage, int index, out double x, out double y);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetCharIndexAtPos(IntPtr textPage, double x, double y, double xTolerance, double yTolerance);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetText(IntPtr textPage, int start, int count, ushort* result);
    [LibraryImport(Lib)] internal static partial int FPDFText_CountRects(IntPtr textPage, int start, int count);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetRect(IntPtr textPage, int index, out double left, out double top, out double right, out double bottom);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFText_GetTextObject(IntPtr textPage, int index);
    [LibraryImport(Lib)] internal static partial double FPDFText_GetFontSize(IntPtr textPage, int index);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFText_FindStart(IntPtr textPage, [MarshalAs(UnmanagedType.LPWStr)] string what, CULong flags, int start);
    [LibraryImport(Lib)] internal static partial int FPDFText_FindNext(IntPtr search);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetSchResultIndex(IntPtr search);
    [LibraryImport(Lib)] internal static partial int FPDFText_GetSchCount(IntPtr search);
    [LibraryImport(Lib)] internal static partial void FPDFText_FindClose(IntPtr search);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFLink_LoadWebLinks(IntPtr textPage);
    [LibraryImport(Lib)] internal static partial int FPDFLink_CountWebLinks(IntPtr links);
    [LibraryImport(Lib)] internal static partial int FPDFLink_GetURL(IntPtr links, int index, ushort* buffer, int length);
    [LibraryImport(Lib)] internal static partial int FPDFLink_CountRects(IntPtr links, int index);
    [LibraryImport(Lib)] internal static partial int FPDFLink_GetRect(IntPtr links, int index, int rect, out double left, out double top, out double right, out double bottom);
    [LibraryImport(Lib)] internal static partial void FPDFLink_CloseWebLinks(IntPtr links);

    // fpdf_attachment.h
    [LibraryImport(Lib)] internal static partial int FPDFDoc_GetAttachmentCount(IntPtr document);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFDoc_GetAttachment(IntPtr document, int index);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFDoc_AddAttachment(IntPtr document, [MarshalAs(UnmanagedType.LPWStr)] string name);
    [LibraryImport(Lib)] internal static partial int FPDFDoc_DeleteAttachment(IntPtr document, int index);
    [LibraryImport(Lib)] internal static partial CULong FPDFAttachment_GetName(IntPtr attachment, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial CULong FPDFAttachment_GetStringValue(IntPtr attachment, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial int FPDFAttachment_SetStringValue(IntPtr attachment, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPWStr)] string value);
    [LibraryImport(Lib)] internal static partial CULong FPDFAttachment_GetDescription(IntPtr attachment, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial int FPDFAttachment_SetFile(IntPtr attachment, IntPtr document, void* contents, CULong length);
    [LibraryImport(Lib)] internal static partial int FPDFAttachment_GetFile(IntPtr attachment, void* buffer, CULong length, out CULong outLength);

    // fpdf_annot.h
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_IsSupportedSubtype(int subtype);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPage_CreateAnnot(IntPtr page, int subtype);
    [LibraryImport(Lib)] internal static partial int FPDFPage_GetAnnotCount(IntPtr page);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPage_GetAnnot(IntPtr page, int index);
    [LibraryImport(Lib)] internal static partial int FPDFPage_GetAnnotIndex(IntPtr page, IntPtr annot);
    [LibraryImport(Lib)] internal static partial void FPDFPage_CloseAnnot(IntPtr annot);
    [LibraryImport(Lib)] internal static partial int FPDFPage_RemoveAnnot(IntPtr page, int index);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_GetSubtype(IntPtr annot);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_AddInkStroke(IntPtr annot, FS_POINTF* points, nuint count);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_AppendObject(IntPtr annot, IntPtr obj);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_SetColor(IntPtr annot, int type, uint r, uint g, uint b, uint a);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_GetColor(IntPtr annot, int type, out uint r, out uint g, out uint b, out uint a);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_AppendAttachmentPoints(IntPtr annot, in FS_QUADPOINTSF quad);
    [LibraryImport(Lib)] internal static partial nuint FPDFAnnot_CountAttachmentPoints(IntPtr annot);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_GetAttachmentPoints(IntPtr annot, nuint index, out FS_QUADPOINTSF quad);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_SetRect(IntPtr annot, in FS_RECTF rect);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_GetRect(IntPtr annot, out FS_RECTF rect);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_SetBorder(IntPtr annot, float hRadius, float vRadius, float width);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_HasKey(IntPtr annot, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_SetStringValue(IntPtr annot, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPWStr)] string value);
    [LibraryImport(Lib)] internal static partial CULong FPDFAnnot_GetStringValue(IntPtr annot, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFAnnot_GetLinkedAnnot(IntPtr annot, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_GetFlags(IntPtr annot);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_SetFlags(IntPtr annot, int flags);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_GetFormFieldType(IntPtr form, IntPtr annot);
    [LibraryImport(Lib)] internal static partial CULong FPDFAnnot_GetFormFieldName(IntPtr form, IntPtr annot, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial CULong FPDFAnnot_GetFormFieldValue(IntPtr form, IntPtr annot, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_GetFormFieldFlags(IntPtr form, IntPtr annot);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_IsChecked(IntPtr form, IntPtr annot);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFAnnot_GetFileAttachment(IntPtr annot);
    [LibraryImport(Lib)] internal static partial int FPDFAnnot_SetAP(IntPtr annot, int mode, [MarshalAs(UnmanagedType.LPWStr)] string? value);

    // fpdf_edit.h
    [LibraryImport(Lib)] internal static partial IntPtr FPDF_CreateNewDocument();
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPage_New(IntPtr document, int index, double width, double height);
    [LibraryImport(Lib)] internal static partial void FPDFPage_Delete(IntPtr document, int index);
    [LibraryImport(Lib)] internal static partial int FPDFPage_GetRotation(IntPtr page);
    [LibraryImport(Lib)] internal static partial void FPDFPage_SetRotation(IntPtr page, int rotate);
    [LibraryImport(Lib)] internal static partial int FPDFPage_InsertObject(IntPtr page, IntPtr obj);
    [LibraryImport(Lib)] internal static partial int FPDFPage_RemoveObject(IntPtr page, IntPtr obj);
    [LibraryImport(Lib)] internal static partial int FPDFPage_CountObjects(IntPtr page);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPage_GetObject(IntPtr page, int index);
    [LibraryImport(Lib)] internal static partial int FPDFPage_GenerateContent(IntPtr page);
    [LibraryImport(Lib)] internal static partial void FPDFPageObj_Destroy(IntPtr obj);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_GetType(IntPtr obj);
    [LibraryImport(Lib)] internal static partial void FPDFPageObj_Transform(IntPtr obj, double a, double b, double c, double d, double e, double f);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_GetMatrix(IntPtr obj, out FS_MATRIX matrix);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_SetMatrix(IntPtr obj, in FS_MATRIX matrix);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_GetBounds(IntPtr obj, out float left, out float bottom, out float right, out float top);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_SetFillColor(IntPtr obj, uint r, uint g, uint b, uint a);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_SetStrokeColor(IntPtr obj, uint r, uint g, uint b, uint a);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_SetStrokeWidth(IntPtr obj, float width);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPageObj_CreateNewPath(float x, float y);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPageObj_CreateNewRect(float x, float y, float w, float h);
    [LibraryImport(Lib)] internal static partial int FPDFPath_MoveTo(IntPtr path, float x, float y);
    [LibraryImport(Lib)] internal static partial int FPDFPath_LineTo(IntPtr path, float x, float y);
    [LibraryImport(Lib)] internal static partial int FPDFPath_BezierTo(IntPtr path, float x1, float y1, float x2, float y2, float x3, float y3);
    [LibraryImport(Lib)] internal static partial int FPDFPath_Close(IntPtr path);
    [LibraryImport(Lib)] internal static partial int FPDFPath_SetDrawMode(IntPtr path, int fillMode, int stroke);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPageObj_NewTextObj(IntPtr document, [MarshalAs(UnmanagedType.LPUTF8Str)] string font, float size);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPageObj_CreateTextObj(IntPtr document, IntPtr font, float size);
    [LibraryImport(Lib)] internal static partial int FPDFText_SetText(IntPtr textObject, [MarshalAs(UnmanagedType.LPWStr)] string text);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFText_LoadStandardFont(IntPtr document, [MarshalAs(UnmanagedType.LPUTF8Str)] string font);
    [LibraryImport(Lib)] internal static partial void FPDFFont_Close(IntPtr font);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFTextObj_GetFont(IntPtr text);
    [LibraryImport(Lib)] internal static partial int FPDFTextObj_GetFontSize(IntPtr text, out float size);
    [LibraryImport(Lib)] internal static partial int FPDFTextObj_GetTextRenderMode(IntPtr text);
    [LibraryImport(Lib)] internal static partial int FPDFTextObj_SetTextRenderMode(IntPtr text, int mode);
    [LibraryImport(Lib)] internal static partial CULong FPDFTextObj_GetText(IntPtr text, IntPtr textPage, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFPageObj_NewImageObj(IntPtr document);
    [LibraryImport(Lib)] internal static partial int FPDFImageObj_SetMatrix(IntPtr image, double a, double b, double c, double d, double e, double f);
    [LibraryImport(Lib)] internal static partial int FPDFImageObj_SetBitmap(IntPtr* pages, int count, IntPtr image, IntPtr bitmap);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFImageObj_GetBitmap(IntPtr image);
    [LibraryImport(Lib)] internal static partial int FPDFPageObj_GetFillColor(IntPtr obj, out uint r, out uint g, out uint b, out uint a);

    [LibraryImport(Lib)] internal static partial int FPDFFormObj_CountObjects(IntPtr form);
    [LibraryImport(Lib)] internal static partial IntPtr FPDFFormObj_GetObject(IntPtr form, CULong index);
    [LibraryImport(Lib)] internal static partial int FPDFFormObj_RemoveObject(IntPtr form, IntPtr obj);

    // fpdf_flatten.h, fpdf_save.h, fpdf_signature.h
    [LibraryImport(Lib)] internal static partial int FPDFPage_Flatten(IntPtr page, int flag);
    [LibraryImport(Lib)] internal static partial int FPDF_SaveAsCopy(IntPtr document, FPDF_FILEWRITE* write, uint flags);
    [LibraryImport(Lib)] internal static partial int FPDF_GetSignatureCount(IntPtr document);
    [LibraryImport(Lib)] internal static partial IntPtr FPDF_GetSignatureObject(IntPtr document, int index);
    [LibraryImport(Lib)] internal static partial CULong FPDFSignatureObj_GetReason(IntPtr signature, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial CULong FPDFSignatureObj_GetTime(IntPtr signature, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial CULong FPDFSignatureObj_GetSubFilter(IntPtr signature, void* buffer, CULong length);

    // fpdf_formfill.h
    [LibraryImport(Lib)] internal static partial IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr document, FPDF_FORMFILLINFO* info);
    [LibraryImport(Lib)] internal static partial void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
    [LibraryImport(Lib)] internal static partial int FPDF_GetFormType(IntPtr document);
    [LibraryImport(Lib)] internal static partial void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);
    [LibraryImport(Lib)] internal static partial void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);
    [LibraryImport(Lib)] internal static partial void FORM_DoDocumentOpenAction(IntPtr form);
    [LibraryImport(Lib)] internal static partial void FORM_DoPageAAction(IntPtr page, IntPtr form, int type);
    [LibraryImport(Lib)] internal static partial int FORM_OnMouseMove(IntPtr form, IntPtr page, int modifier, double x, double y);
    [LibraryImport(Lib)] internal static partial int FORM_OnFocus(IntPtr form, IntPtr page, int modifier, double x, double y);
    [LibraryImport(Lib)] internal static partial int FORM_OnLButtonDown(IntPtr form, IntPtr page, int modifier, double x, double y);
    [LibraryImport(Lib)] internal static partial int FORM_OnLButtonUp(IntPtr form, IntPtr page, int modifier, double x, double y);
    [LibraryImport(Lib)] internal static partial int FORM_OnLButtonDoubleClick(IntPtr form, IntPtr page, int modifier, double x, double y);
    [LibraryImport(Lib)] internal static partial int FORM_OnKeyDown(IntPtr form, IntPtr page, int keyCode, int modifier);
    [LibraryImport(Lib)] internal static partial int FORM_OnKeyUp(IntPtr form, IntPtr page, int keyCode, int modifier);
    [LibraryImport(Lib)] internal static partial int FORM_OnChar(IntPtr form, IntPtr page, int ch, int modifier);
    [LibraryImport(Lib)] internal static partial CULong FORM_GetSelectedText(IntPtr form, IntPtr page, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial CULong FORM_GetFocusedText(IntPtr form, IntPtr page, void* buffer, CULong length);
    [LibraryImport(Lib)] internal static partial void FORM_ReplaceSelection(IntPtr form, IntPtr page, [MarshalAs(UnmanagedType.LPWStr)] string text);
    [LibraryImport(Lib)] internal static partial int FORM_SelectAllText(IntPtr form, IntPtr page);
    [LibraryImport(Lib)] internal static partial int FORM_Undo(IntPtr form, IntPtr page);
    [LibraryImport(Lib)] internal static partial int FORM_Redo(IntPtr form, IntPtr page);
    [LibraryImport(Lib)] internal static partial int FORM_ForceToKillFocus(IntPtr form);
    [LibraryImport(Lib)] internal static partial int FORM_GetFocusedAnnot(IntPtr form, out int pageIndex, out IntPtr annot);
    [LibraryImport(Lib)] internal static partial int FPDFPage_HasFormFieldAtPoint(IntPtr form, IntPtr page, double x, double y);
    [LibraryImport(Lib)] internal static partial void FPDF_SetFormFieldHighlightColor(IntPtr form, int fieldType, CULong color);
    [LibraryImport(Lib)] internal static partial void FPDF_SetFormFieldHighlightAlpha(IntPtr form, byte alpha);
    [LibraryImport(Lib)] internal static partial void FPDF_RemoveFormFieldHighlight(IntPtr form);
    [LibraryImport(Lib)] internal static partial void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);
}
