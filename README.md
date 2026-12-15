# PdfViewer-NT.Core

The PDF engine of the PDF viewer controls of [WinForms-NT](https://winforms-nt.org), [WPF-NT](https://wpf-nt.org) and
[MAUI-NT](https://maui-nt.org):
[PDFium](https://pdfium.googlesource.com/pdfium/) for .NET on Windows, macOS, Linux, Android and iOS, with no UI
framework. It is the `core/` submodule of all three viewer repositories:

- [WinForms-NT.PdfViewer](https://github.com/IceTeaGroup/WinForms-NT.PdfViewer): the `WinFormsNT.PdfViewer` control
- [WPF-NT.PdfViewer](https://github.com/IceTeaGroup/WPF-NT.PdfViewer): the `WpfNt.PdfViewer` control
- [MAUI-NT.PdfViewer](https://github.com/IceTeaGroup/MAUI-NT.PdfViewer): the `MauiNt.PdfViewer` control

![The WPF-NT viewer, drawn by PdfViewer.Core](docs/images/viewer.png)

There is no package of its own: each viewer package carries `PdfViewer.Core.dll`, and depends on the PDFium build of
each platform.

## What's inside

| | |
|---|---|
| **PDFium** | `LibraryImport` bindings, NativeAOT and iOS ready, every call under one lock; the native library comes from the `bblanchon.PDFium.*` packages |
| **Documents** | Pages, text and characters, links, outline, attachments, annotations and comments, page labels, signatures (read) |
| **Forms** | PDFium's form filling: text fields, check boxes, radio buttons, combo and list boxes, with keyboard and pointer input |
| **Editing** | Highlights, underline, strikeout, ink, typed text, notes, stamps, signatures, flattening, undo |
| **Redaction** | Removes text, images and annotations under the marked areas, and checks that nothing is left |
| **Rendering** | Pages and thumbnails to BGRA bitmaps; tiles rendered on a background thread with a cache |
| **View controller** | `PdfViewController`: the framework-neutral model of the viewers (layout, zoom, scrolling, selection, search, tools) and the description of their toolbar, theme, icons and texts |

```csharp
using PdfEngine;
using PdfEngine.Rendering;

using var document = PdfDocument.Load("document.pdf");
PdfPage page = document.GetPage(0);
string text = page.GetText();
PdfBitmap thumbnail = PdfRenderer.RenderThumbnail(page, 200, 200);
```

[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains how the engine and the viewers work;
[docs/EDITING.md](docs/EDITING.md) the editing tools and redaction.

## Building

.NET 10 SDK:

```shell
dotnet test PdfViewer-NT.Core.slnx     # the engine and the view controller, headless (34 tests)
```

## In the viewer repositories

The viewers clone this repository as `core/`:

```shell
git clone --recursive https://github.com/IceTeaGroup/WinForms-NT.PdfViewer
git submodule update --init            # in a checkout made without --recursive
```

Each viewer repository pins a commit of this one. To move it to the latest engine:

```shell
git submodule update --remote core && git add core && git commit -m "Update PdfViewer-NT.Core"
```

What the viewers use from here:

| Path | |
|---|---|
| `src/PdfViewer.Core` | The engine, referenced by the viewer project and packed into the viewer package |
| `build/PdfViewer.Pdfium.props` | The PDFium version, in one place |
| `build/PdfViewer.Pdfium.targets` | The PDFium build of the repositories' Android and iOS demos |
| `build/PdfViewer.Pdfium.iOS.targets` | Embeds the PDFium framework in iOS applications; the viewer packages carry it |
| `samples/files/sample.pdf` | The test document of the demos and tests, written by `tools/make-sample-pdf.py` |
| `docs` | Architecture and editing |

## Code of conduct

This project follows the [Contributor Covenant](CODE_OF_CONDUCT.md).

## License

MIT, Copyright (c) Ice Tea Group LLC: see [LICENSE.txt](LICENSE.txt). PDFium (BSD-3-Clause and Apache-2.0) and the
`bblanchon.PDFium` packages (Apache-2.0): see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Authors

Created by **Gianluca Pivato** ([Ice Tea Group](https://iceteagroup.com)), developed together with **Claude**
(Anthropic's AI model). See [AUTHORS.md](AUTHORS.md).

Copyright (c) Ice Tea Group LLC. MIT license ([LICENSE.txt](LICENSE.txt)).
