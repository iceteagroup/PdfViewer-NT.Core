#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
#
# Writes samples/files/sample.pdf: a small document exercising the viewer (no dependency but Python 3).
#   - 4 pages of text, one landscape, one with an image
#   - an outline (nested), internal links and a web link
#   - an AcroForm: text fields (one multi-line), a check box, radio buttons, a combo box, a list box
#   - an embedded file (EmbeddedFiles) and a file attachment annotation
#   - comments: a sticky note with a reply, a highlight with a comment, a free text note
import sys, zlib, os

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "samples", "files", "sample.pdf")
objs = {}
def obj(n, body):
    objs[n] = body if isinstance(body, bytes) else body.encode("latin-1")
def stream(n, data, extra=""):
    if isinstance(data, str):
        data = data.encode("latin-1")
    comp = zlib.compress(data)
    objs[n] = (f"<< /Length {len(comp)} /Filter /FlateDecode {extra}>>\nstream\n").encode() + comp + b"\nendstream"
def esc(s):
    return s.replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)")

LOREM = ("PDFium renders this page. The viewer shows thumbnails, the outline, attachments and comments in its sidebar. "
         "Text can be selected, copied and searched. The editing toolbar adds highlights, drawings, typed text, stamps, "
         "signatures and redactions; the document is then saved with the changes.").split()

def para(lines_y, words, x=72, size=11, width=80):
    out, line, y = [], "", lines_y
    for w in words:
        if len(line) + len(w) + 1 > width:
            out.append(f"BT /F1 {size} Tf {x} {y} Td ({esc(line)}) Tj ET")
            y -= size * 1.5; line = w
        else:
            line = (line + " " + w).strip()
    if line:
        out.append(f"BT /F1 {size} Tf {x} {y} Td ({esc(line)}) Tj ET")
        y -= size * 1.5
    return "\n".join(out), y

# Objects: 1 catalog, 2 pages, 3 font Helvetica, 4 font Helvetica-Bold, 5 AcroForm, 6 outlines root
# pages 10.., contents 20.., annots 40.., outline items 60.., form fields 80.., files 100..
F, FB = 3, 4
page_ids = [10, 11, 12, 13]
content_ids = [20, 21, 22, 23]
sizes = [(612, 792), (612, 792), (792, 612), (612, 792)]

# Page 1: title, intro, links
c1, y = para(640, LOREM * 2)
c1 = (f"BT /F2 26 Tf 72 720 Td (PDF Viewer sample) Tj ET\n"
      f"BT /F1 12 Tf 72 690 Td (WinForms-NT and WPF-NT, on PDFium) Tj ET\n" + c1 +
      f"\nBT /F2 14 Tf 72 {y-20} Td (Links) Tj ET\n"
      f"0 0 1 rg BT /F1 12 Tf 72 {y-44} Td (Go to the form on page 2) Tj ET\n"
      f"BT /F1 12 Tf 72 {y-64} Td (Visit https://github.com/bblanchon/pdfium-binaries) Tj ET 0 g\n"
      f"BT /F1 12 Tf 72 {y-90} Td (Secret account number: 4111-2222-3333-4444 \\(redact me\\)) Tj ET\n")
link_y = y - 44
stream(20, c1)

# Page 2: form
c2 = ("BT /F2 20 Tf 72 720 Td (Application form) Tj ET\n"
      "BT /F1 11 Tf 72 680 Td (Name) Tj ET\n"
      "BT /F1 11 Tf 72 640 Td (E-mail) Tj ET\n"
      "BT /F1 11 Tf 72 600 Td (Country) Tj ET\n"
      "BT /F1 11 Tf 72 560 Td (Plan) Tj ET\n"
      "BT /F1 11 Tf 100 540 Td (Basic) Tj ET BT /F1 11 Tf 200 540 Td (Pro) Tj ET BT /F1 11 Tf 300 540 Td (Enterprise) Tj ET\n"
      "BT /F1 11 Tf 100 500 Td (I accept the terms) Tj ET\n"
      "BT /F1 11 Tf 72 470 Td (Interests) Tj ET\n"
      "BT /F1 11 Tf 72 380 Td (Comments) Tj ET\n")
stream(21, c2)

# Page 3 (landscape): text with a highlight
c3, _ = para(520, LOREM * 3, width=110)
c3 = "BT /F2 20 Tf 72 560 Td (A landscape page with comments) Tj ET\n" + c3
stream(22, c3)

# Page 4: an image and text
c4, _ = para(400, LOREM, width=80)
c4 = ("BT /F2 20 Tf 72 720 Td (An image) Tj ET\nq 200 0 0 150 72 450 cm /Im1 Do Q\n" + c4)
stream(23, c4)
# a 4x3 RGB image
pix = bytes([230,57,70, 241,250,238, 168,218,220, 69,123,157,
             29,53,87, 230,57,70, 241,250,238, 168,218,220,
             69,123,157, 29,53,87, 230,57,70, 241,250,238])
stream(30, pix, "/Type /XObject /Subtype /Image /Width 4 /Height 3 /ColorSpace /DeviceRGB /BitsPerComponent 8 ")

obj(F, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")
obj(FB, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>")

# Annotations
annots = {0: [], 1: [], 2: [], 3: []}
# page 1 links
obj(40, f"<< /Type /Annot /Subtype /Link /Rect [70 {link_y-4} 220 {link_y+12}] /Border [0 0 0] /Dest [{page_ids[1]} 0 R /XYZ 0 792 0] >>"); annots[0].append(40)
obj(41, f"<< /Type /Annot /Subtype /Link /Rect [100 {link_y-24} 360 {link_y-8}] /Border [0 0 0] /A << /S /URI /URI (https://github.com/bblanchon/pdfium-binaries) >> >>"); annots[0].append(41)
# page 1 sticky note + reply + popup
obj(42, "<< /Type /Annot /Subtype /Text /Rect [540 700 560 720] /Contents (Please review the introduction.) /T (Alice) /M (D:20261110093000+01'00') /NM (note-1) /C [1 0.85 0] /Name /Comment /F 4 >>"); annots[0].append(42)
obj(43, "<< /Type /Annot /Subtype /Text /Rect [540 676 560 696] /Contents (Done, I rewrote the second sentence.) /T (Bob) /M (D:20261111141500+01'00') /NM (note-2) /IRT 42 0 R /C [1 0.85 0] /F 4 >>"); annots[0].append(43)
# page 3 highlight with comment
obj(44, "<< /Type /Annot /Subtype /Highlight /Rect [70 515 330 534] /QuadPoints [72 532 328 532 72 517 328 517] /C [1 1 0] /Contents (Important: check this sentence.) /T (Alice) /M (D:20261112100000+01'00') /F 4 >>"); annots[2].append(44)
# page 3 free text
obj(45, "<< /Type /Annot /Subtype /FreeText /Rect [500 80 740 130] /Contents (A text box comment on the landscape page.) /DA (0 0 1 rg /Helv 12 Tf) /T (Carol) /M (D:20261113120000+01'00') /F 4 >>"); annots[2].append(45)
# page 4 file attachment annotation
att = b"Name,Plan\nAlice,Pro\nBob,Basic\n"
stream(101, att, f"/Type /EmbeddedFile /Subtype /text#2Fcsv /Params << /Size {len(att)} /ModDate (D:20261101120000Z) >> ")
obj(102, "<< /Type /Filespec /F (customers.csv) /UF (customers.csv) /Desc (Customer list) /EF << /F 101 0 R >> >>")
obj(46, "<< /Type /Annot /Subtype /FileAttachment /Rect [300 600 316 620] /FS 102 0 R /Contents (The customer list as CSV.) /T (Alice) /Name /PushPin /F 4 >>"); annots[3].append(46)
# document attachment
readme = b"This file is embedded in sample.pdf.\nThe viewer lists it in the Attachments panel and can save it.\n"
stream(103, readme, f"/Type /EmbeddedFile /Subtype /text#2Fplain /Params << /Size {len(readme)} /CreationDate (D:20261101120000Z) /ModDate (D:20261102120000Z) >> ")
obj(104, "<< /Type /Filespec /F (readme.txt) /UF (readme.txt) /Desc (A note about the sample) /EF << /F 103 0 R >> >>")

# Form fields on page 2
P2 = page_ids[1]
def widget(n, rect, extra):
    obj(n, f"<< /Type /Annot /Subtype /Widget /Rect [{rect}] /P {P2} 0 R /F 4 /MK << /BC [0.4 0.4 0.4] /BG [1 1 1] >> {extra} >>")
    annots[1].append(n)
widget(80, "150 672 400 692", "/FT /Tx /T (name) /V (Jane Doe) /DA (/Helv 11 Tf 0 g)")
widget(81, "150 632 400 652", "/FT /Tx /T (email) /DA (/Helv 11 Tf 0 g)")
widget(82, "150 592 300 612", "/FT /Ch /Ff 131072 /T (country) /Opt [(Germany) (Italy) (Switzerland) (United States)] /V (Italy) /DA (/Helv 11 Tf 0 g)")
# radio group: parent 83, kids 84-86
obj(83, "<< /FT /Btn /Ff 49152 /T (plan) /V /Pro /Kids [84 0 R 85 0 R 86 0 R] >>")
for n, x, name in [(84, 82, "Basic"), (85, 182, "Pro"), (86, 282, "Enterprise")]:
    on = "/AS /" + (name if name == "Pro" else "Off")
    obj(n, f"<< /Type /Annot /Subtype /Widget /Parent 83 0 R /Rect [{x} 537 {x+14} 551] /P {P2} 0 R /F 4 /MK << /BC [0.4 0.4 0.4] /BG [1 1 1] /CA (l) >> {on} /AP << /N << /{name} 90 0 R /Off 91 0 R >> >> >>")
    annots[1].append(n)
stream(90, "0 g 10 7 m 10 8.66 8.66 10 7 10 c 5.34 10 4 8.66 4 7 c 4 5.34 5.34 4 7 4 c 8.66 4 10 5.34 10 7 c f", "/Type /XObject /Subtype /Form /BBox [0 0 14 14] ")
stream(91, "", "/Type /XObject /Subtype /Form /BBox [0 0 14 14] ")
stream(92, "0 g 3 7 m 6 4 l 11 11 l 10 12 l 6 6 l 4 8 l f", "/Type /XObject /Subtype /Form /BBox [0 0 14 14] ")
widget(87, "82 497 96 511", "/FT /Btn /T (accept) /V /Off /AS /Off /AP << /N << /Yes 92 0 R /Off 91 0 R >> >> /MK << /BC [0.4 0.4 0.4] /BG [1 1 1] /CA (4) >>")
widget(88, "150 400 400 480", "/FT /Ch /Ff 2097152 /T (interests) /Opt [(Design) (Development) (Documents) (Printing) (Security)] /DA (/Helv 11 Tf 0 g)")
widget(89, "150 300 500 390", "/FT /Tx /Ff 4096 /T (comments) /DA (/Helv 11 Tf 0 g)")

fields = "80 0 R 81 0 R 82 0 R 83 0 R 87 0 R 88 0 R 89 0 R"
obj(5, f"<< /Fields [{fields}] /NeedAppearances true /DA (/Helv 0 Tf 0 g) /DR << /Font << /Helv {F} 0 R >> >> >>")

# Outline: Introduction (p1) > Links (p1); Form (p2); Comments (p3); Image (p4); Web site (URI)
obj(6, "<< /Type /Outlines /First 60 0 R /Last 64 0 R /Count 5 >>")
obj(60, f"<< /Title (Introduction) /Parent 6 0 R /Next 62 0 R /First 61 0 R /Last 61 0 R /Count 1 /Dest [{page_ids[0]} 0 R /XYZ 0 792 0] >>")
obj(61, f"<< /Title (Links) /Parent 60 0 R /Dest [{page_ids[0]} 0 R /XYZ 72 {link_y+40} 0] >>")
obj(62, f"<< /Title (Application form) /Parent 6 0 R /Prev 60 0 R /Next 63 0 R /Dest [{page_ids[1]} 0 R /Fit] >>")
obj(63, f"<< /Title (Comments) /Parent 6 0 R /Prev 62 0 R /Next 65 0 R /Dest [{page_ids[2]} 0 R /Fit] >>")
obj(65, f"<< /Title (Image) /Parent 6 0 R /Prev 63 0 R /Next 64 0 R /Dest [{page_ids[3]} 0 R /XYZ 0 792 0] >>")
obj(64, "<< /Title (PDFium binaries web site) /Parent 6 0 R /Prev 65 0 R /A << /S /URI /URI (https://github.com/bblanchon/pdfium-binaries) >> >>")

# Pages
kids = " ".join(f"{p} 0 R" for p in page_ids)
obj(2, f"<< /Type /Pages /Kids [{kids}] /Count {len(page_ids)} >>")
for i, p in enumerate(page_ids):
    w, h = sizes[i]
    xo = "/XObject << /Im1 30 0 R >>" if i == 3 else ""
    an = " ".join(f"{a} 0 R" for a in annots[i])
    obj(p, f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Resources << /Font << /F1 {F} 0 R /F2 {FB} 0 R /Helv {F} 0 R >> {xo} >> /Contents {content_ids[i]} 0 R /Annots [{an}] >>")

obj(1, "<< /Type /Catalog /Pages 2 0 R /Outlines 6 0 R /PageMode /UseOutlines /AcroForm 5 0 R "
       "/Names << /EmbeddedFiles << /Names [(readme.txt) 104 0 R] >> >> >>")
obj(7, "<< /Title (PDF Viewer sample) /Author (Ice Tea Group) /Creator (make-sample-pdf.py) /CreationDate (D:20261118120000Z) >>")

buf = bytearray(b"%PDF-1.7\n%\xe2\xe3\xcf\xd3\n")
offsets = {}
for n in sorted(objs):
    offsets[n] = len(buf)
    buf += f"{n} 0 obj\n".encode() + objs[n] + b"\nendobj\n"
size = max(objs) + 1
xref = len(buf)
buf += f"xref\n0 {size}\n0000000000 65535 f \n".encode()
for n in range(1, size):
    if n in offsets:
        buf += f"{offsets[n]:010d} 00000 n \n".encode()
    else:
        buf += b"0000000000 65535 f \n"
buf += f"trailer\n<< /Size {size} /Root 1 0 R /Info 7 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode()
os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
open(out, "wb").write(buf)
print(out, len(buf), "bytes")
