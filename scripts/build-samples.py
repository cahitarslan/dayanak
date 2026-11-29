"""Builds the demo documents in samples/ from the Markdown sources in samples/source/.

Two become PDFs and two become Word files, so the demo exercises every parser.
Requires: pip install reportlab python-docx
"""
import pathlib, re
from docx import Document
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib.units import cm
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Table, PageBreak

ROOT = pathlib.Path(__file__).resolve().parent.parent / "samples"
SRC = ROOT / "source"
FONT = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
FONT_BOLD = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"

def blocks(md):
    """Yields (kind, payload): ('h1'|'h2', text), ('p', text), ('table', rows)."""
    table = []
    for line in md.splitlines() + [""]:
        line = line.strip()
        if line.startswith("|"):
            table.append([c.strip() for c in line.strip("|").split("|")])
            continue
        if table:
            yield "table", table
            table = []
        if line.startswith("## "):
            yield "h2", line[3:]
        elif line.startswith("# "):
            yield "h1", line[2:]
        elif line:
            yield "p", line

def to_pdf(name, page_break_before):
    pdfmetrics.registerFont(TTFont("DejaVu", FONT))
    pdfmetrics.registerFont(TTFont("DejaVu-Bold", FONT_BOLD))
    body = ParagraphStyle("b", fontName="DejaVu", fontSize=10.5, leading=15, spaceAfter=8)
    h1 = ParagraphStyle("h1", fontName="DejaVu-Bold", fontSize=18, leading=24, spaceAfter=14)
    h2 = ParagraphStyle("h2", fontName="DejaVu-Bold", fontSize=12.5, leading=18, spaceBefore=10, spaceAfter=6)
    story = []
    for kind, payload in blocks((SRC / f"{name}.md").read_text(encoding="utf-8")):
        if kind == "h2" and any(payload.startswith(p) for p in page_break_before):
            story.append(PageBreak())
        if kind == "h1": story.append(Paragraph(payload, h1))
        elif kind == "h2": story.append(Paragraph(payload, h2))
        elif kind == "p": story.append(Paragraph(payload, body))
        else: story += [Table(payload, style=[("FONT", (0, 0), (-1, -1), "DejaVu", 10)]), Spacer(1, 8)]
    doc = SimpleDocTemplate(str(ROOT / f"{name}.pdf"), pagesize=A4, leftMargin=2.2*cm, rightMargin=2.2*cm,
                            topMargin=2*cm, bottomMargin=2*cm, title=name, author="Demo Lojistik A.Ş. (kurgusal)")
    doc.build(story)

def to_docx(name):
    doc = Document()
    for kind, payload in blocks((SRC / f"{name}.md").read_text(encoding="utf-8")):
        if kind == "h1": doc.add_heading(payload, level=0)
        elif kind == "h2": doc.add_heading(payload, level=1)
        elif kind == "p": doc.add_paragraph(payload)
        else:
            t = doc.add_table(rows=0, cols=len(payload[0]))
            t.style = "Table Grid"
            for row in payload:
                cells = t.add_row().cells
                for i, value in enumerate(row): cells[i].text = value
    doc.core_properties.author = "Demo Lojistik A.Ş. (kurgusal)"
    doc.save(ROOT / f"{name}.docx")

to_pdf("personel-yonetmeligi", page_break_before=["4.", "7."])
to_pdf("bilgi-guvenligi-politikasi", page_break_before=["5."])
to_docx("masraf-ve-seyahat-politikasi")
to_docx("iade-ve-hasar-proseduru")
(ROOT / "kvkk-calisan-aydinlatma-metni.md").write_text((SRC / "kvkk-calisan-aydinlatma-metni.md").read_text(encoding="utf-8"), encoding="utf-8")
print("samples built:", sorted(p.name for p in ROOT.iterdir() if p.is_file()))
