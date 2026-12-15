# Architecture

The viewer has two layers: **PdfViewer.Core**, which does everything that does not depend on a UI framework, and a thin
**host control** per framework (`WinFormsNT.PdfViewer` in WinForms-NT.PdfViewer, `WpfNt.PdfViewer` in
WPF-NT.PdfViewer, `MauiNt.PdfViewer` in MAUI-NT.PdfViewer). PdfViewer.Core is this repository, PdfViewer-NT.Core: all
three viewer repositories have it as their
`core/` submodule, reference its project, and pack `PdfViewer.Core.dll` into their package.

```
 PdfViewer (the control)                 bar, tool rows, menus, sidebar, search and comments panels, dialogs
   └─ PdfPageView (host control)         size, scroll bars, input → controller; paints tiles and overlays
        └─ PdfViewController             layout, zoom, rotation, scrolling, navigation and history, selection,
             │                           search, links, form input, editing tools, undo, redaction marks
             ├─ RenderScheduler          background thread: renders tiles, previews and thumbnails; LRU cache
             └─ PdfDocument / PdfPage    PDFium: text, links, outline, attachments, annotations, forms, edits, save
                  └─ PdfiumNative        LibraryImport bindings, every call under PdfiumLibrary.Sync
```

## PDFium

The native library comes from the `bblanchon.PDFium.*` packages (github.com/bblanchon/pdfium-binaries, the build
without V8 and XFA; the version is in `build/PdfViewer.Pdfium.props`). PdfViewer.Core is one `net10.0` build for every
platform and references the desktop packages (`Win32`, `Linux`, `macOS`). A mobile application must get the package of
its platform instead: Android's runtime identifiers fall back to Linux ones, so the glibc `libpdfium.so` would otherwise
be packed into the APK. The viewer packages do it with a dependency group per platform (`net10.0`: the desktop packages;
`net10.0-android36.0`: `Android`; `net10.0-ios26.0`: `iOS`); the demos in the viewer repositories, which reference the
projects, with `build/PdfViewer.Pdfium.targets`. The iOS package keeps its framework one folder deeper than the iOS SDK
looks; `build/PdfViewer.Pdfium.iOS.targets` (in the viewer packages too) embeds the framework of the RID as a
`NativeReference`. `PdfiumLibrary` sets a `DllImport` resolver that finds the
library under the name each package gives it (`pdfium.dll`, `libpdfium.so`, `libpdfium.dylib`,
`pdfium.framework/pdfium`) or in `runtimes/<rid>/native` of portable builds; `PDFVIEWER_PDFIUM` or
`PdfiumLibrary.LibraryPath` names another one.

The bindings use `LibraryImport` and `UnmanagedCallersOnly` function pointers for the callbacks (form filler, saving),
so they work with NativeAOT and on iOS. PDFium's `unsigned long` is 32 bits on Windows and 64 bits elsewhere: the
bindings use `CULong`.

PDFium is not thread safe. Every call is made while holding `PdfiumLibrary.Sync`: tiles render on a background thread
while the UI thread handles input, and both take the lock.

## Document model

- `PdfDocument` copies the file into native memory (`FPDF_LoadMemDocument64`), so the file can be overwritten by a
  save. Pages are loaded on demand and unloaded past 48 (least recently used; never the page with the focused field).
- `PdfPage`: size, page labels, the transform from page space to display space (derived from `FPDF_PageToDevice`),
  text (characters, boxes, rectangles of ranges, words, lines, search), links (link annotations and web addresses in
  the text), annotations (`PdfAnnotation` snapshots: type, rectangle, contents, author, date, color, quad points,
  replies, form field name/type/value, attached file).
- `PdfForm` is PDFium's form fill environment: pointer and keyboard input go to it; it edits text fields, toggles
  check boxes and radio buttons, opens combo and list boxes, and draws them (`FPDF_FFLDraw`). Its callbacks become
  events (repaint an area, cursor, text field focus for on-screen keyboards, URI and go-to actions, named actions).
  Timers (caret blinking) run on `System.Threading.Timer` and are posted to the thread that opened the document.
- `PdfPage.Editing` makes annotations and changes content (see [EDITING.md](EDITING.md)); `PdfDocument.Save` writes
  everything with `FPDF_SaveAsCopy` (full or incremental).

## Rendering

The view draws pages from **tiles** of 512×512 device pixels, rendered on a background thread (`RenderScheduler`) at
the exact zoom and device resolution, so text stays sharp at any zoom and only the visible part of a page is rendered.
While tiles are missing, a **preview** of the whole page (about 400 pixels) is drawn stretched; previews of the pages
next to the view are rendered ahead, so scrolling does not show blank pages.

Each page has a content version, incremented when a form field or an annotation changes. Tiles of an older version stay
on screen until the new ones arrive (no flicker while typing in a field). Requests are renewed at each paint (most
visible first; tiles that scrolled away are not rendered). The cache keeps 256 MB of tiles by default
(`PdfViewController.CacheBudget`). Hosts turn the BGRA pixels into their own image once (`PdfTile.GetHostImage`); the
pixels are then released.

## View controller

`PdfViewController` is used on the UI thread. Hosts give it:

- `UnitsPerInch` (WPF: 96 device-independent units; WinForms: the control's DPI) and `DeviceScale` (device pixels per
  unit), so that zoom 100% is the printed size and tiles match the screen's pixels;
- `ViewportSize`, and the scroll position from their scroll bars (`SetScroll`, `ScrollChanged`, `ExtentWidth`...);
- pointer input (`PointerDown/Move/Up` with click count and pointer kind), wheel, keys (Windows virtual-key codes:
  WinForms `Keys`, WPF `KeyInterop.VirtualKeyFromKey`) and characters.

It gives back `GetPaintPages()` (page rectangles, previews, tiles), `GetOverlays()` (selection, search results,
redaction marks, the selected annotation, ink being drawn, a dragged rectangle), `Cursor`, and events for what the host
shows: the current page, zoom, layout, history, thumbnails, comments, links to open, text to ask for (Text and Note
tools), the signature pad, double-clicked annotations, errors.

Layouts: single page, continuous, two pages, two pages continuous (with or without a cover page). Zoom modes: custom,
fit width, fit page, actual size. View rotation in quarter turns. Back and forward history of jumps (links, outline,
page numbers).

Touch: with the Select tool, touch drags scroll (mouse drags select text); hosts turn pinch gestures into `ZoomBy`.

## Chrome

The bar, the tool rows, the menus and the panels are described in PdfViewer.Core, so that all three controls offer the same
viewer: `PdfToolbarOptions` (modes, tools, features, tab style, application items and modes), `PdfViewerTheme` (the
colors, light and dark presets), `PdfIconSet` (vector icons as SVG path data on a 24-unit grid, parsed into
`PdfIconSegment`s), `PdfViewerStrings` (the texts by key) and the controller's `Mode`, which follows the tool (a tool of
another mode switches the mode). Each raises `Changed`. The WinForms control draws them in `Chrome/`: `ChromeBar`
(owner-drawn items in three zones: buttons, tabs, the zoom control, chips, swatches; scrolls sideways when too
narrow), `ChromeList` (rows of any height: search results, comments, attachments), `ChromeField` and
`ChromeMenuRenderer` (menus in the theme); icons become `GraphicsPath`s at the screen's scale. `PdfViewer` builds the
bar and the tool row from the options and rebuilds them on `Changed`, on a mode change and when the width crosses the
phone layout's 600 logical pixels.

## Tests

`tests/PdfViewer.Tests` runs the engine and the controller without UI (a fake host) on `samples/files/sample.pdf`,
which `tools/make-sample-pdf.py` writes: outline, links, an AcroForm (text, multi-line, combo, list, check box, radio
buttons), an embedded file, a file attachment annotation, notes with a reply, a highlight, a text box, an image.
