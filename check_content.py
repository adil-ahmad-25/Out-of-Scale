import sys, re
from pptx import Presentation
def texts(shapes):
    for sh in shapes:
        if sh.shape_type == 6:
            yield from texts(sh.shapes)
        if sh.has_text_frame:
            for p in sh.text_frame.paragraphs:
                yield p.text
        if getattr(sh, "has_table", False) and sh.has_table:
            for r in sh.table.rows:
                for c in r.cells:
                    yield c.text
norm = lambda t: re.sub(r"\s+", " ", t.replace("\x0b", " ")).strip()
a, b = Presentation(sys.argv[1]), Presentation(sys.argv[2])
assert len(a.slides) == len(b.slides), (len(a.slides), len(b.slides))
bad = 0
for i, (sa, sb) in enumerate(zip(a.slides, b.slides), 1):
    blob = " ".join(norm(t) for t in texts(sb.shapes)).lower()
    for t in texts(sa.shapes):
        for piece in t.split("\x0b"):
            piece = norm(piece)
            if piece and piece.lower() not in blob:
                print(f"slide {i}: MISSING {piece!r}"); bad += 1
    na = sa.notes_slide.notes_text_frame.text if sa.has_notes_slide else ""
    nb = sb.notes_slide.notes_text_frame.text if sb.has_notes_slide else ""
    if na != nb:
        print(f"slide {i}: NOTES differ"); bad += 1
print("missing/different:", bad)
