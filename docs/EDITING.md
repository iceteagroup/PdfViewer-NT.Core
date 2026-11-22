# Editing

The editing tools are in the tool rows of the modes Annotate, Fill & Sign and Redact (the tabs of the bar;
`Toolbar.Modes` chooses them, `AllowEditing = false` removes them). The tools are `PdfTool` values of the view
controller; each one makes standard PDF annotations or content with PDFium, which any PDF reader shows. Changes stay in
memory until the document is saved.

| Tool | What it makes | How |
|---|---|---|
| Highlight, Underline, Strikeout | `Highlight`, `Underline`, `StrikeOut` annotations with QuadPoints over the text | Drag over text (or select text first, then pick the tool). PDFium generates the appearance. |
| Draw (ink) | An `Ink` annotation per stroke | Drag on a page. Color and thickness in the tool row. |
| Text | A `Stamp` annotation holding text objects (Helvetica), one per line | Click, type in the inline editor, confirm. A stamp rather than `FreeText` because PDFium cannot generate `FreeText` appearances; every reader shows the stamp's appearance. Flattening makes it page content. |
| Note | A `Text` annotation (sticky note) with its contents | Click, type the comment. Listed in the Comments panel. |
| Stamp | A `Stamp` annotation: a framed title (APPROVED, DRAFT, CONFIDENTIAL..., or a custom text) with the author and date | Pick the stamp, click on the page. |
| Signature | Drawn: an `Ink` annotation (subject "Signature"). Typed: a `Stamp` with the name in Times Bold Italic over a line | The first use opens the signature pad (draw with mouse, pen or finger, or type the name); then click (default size) or drag a rectangle. The signature is kept for the session. |
| Redact | Marks first; **Apply** removes the content for good | Drag rectangles, click words, or mark the selected text. Apply asks for confirmation. |

Every annotation made by the tools gets a unique name (`/NM`), the author (`PdfPage.DefaultAuthor`, the user name by
default), creation and modification dates and the Print flag. **Undo/Redo** (Ctrl+Z, Ctrl+Y) remove and remake them.
The selected annotation (Select tool) is deleted with Delete; the Comments panel edits and deletes comments too.

## Redaction

Marking an area changes nothing in the document. **Apply** (`PdfPage.Redact`) then, for each marked area:

1. removes the annotations touching it (comments, links, form field widgets);
2. removes the text objects inside it; text objects partly inside are rebuilt from the characters outside the area
   (same font, size, color and matrix); a character counts as inside when its center, or a third of it, is;
3. paints the pixels of images under the area (the image is re-encoded), and removes images, paths and form XObjects
   entirely inside; in form XObjects partly inside, the text objects touching the area are removed;
4. paints the area (`RedactionColor`, black) and regenerates the page content;
5. checks that no character is left under any area; if one is (text PDFium could not change in place), the form
   XObjects touching the area are removed whole.

Limits: vector graphics partly under an area stay (covered by the box); a text run whose font cannot encode its
characters again is dropped whole (more is removed, never less); metadata and bookmark titles are not changed. Save
the redacted document as a new file and check it.

## Not done (planned)

- **Digital signatures** (certificates, PAdES): PDFium reads signatures (`PdfDocument.GetSignatures`) but cannot make
  them. Plan: write a signature field and widget, save incrementally with a `/ByteRange` and `/Contents` placeholder,
  compute the CMS signature with `System.Security.Cryptography.Pkcs.SignedCms` over the byte ranges, write it into the
  placeholder. The visual signature of the Signature tool becomes the widget's appearance.
- Moving and resizing annotations after they are placed; editing typed text in place (it is deleted and typed again).
- Shapes (rectangle, ellipse, arrow, line) and bordered FreeText boxes.
- Page operations: insert, delete, rotate and reorder pages (PDFium has `FPDFPage_New`, `FPDFPage_Delete`,
  `FPDFPage_SetRotation`, `FPDF_ImportPages`).
- Writing replies to comments (replies are shown, not written).
