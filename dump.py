import sys
from pptx import Presentation
from pptx.util import Emu
p = Presentation(sys.argv[1])
print("size", p.slide_width/914400, p.slide_height/914400, "slides", len(p.slides))
for i, s in enumerate(p.slides, 1):
    print(f"\n=== Slide {i} layout={s.slide_layout.name}")
    for sh in s.shapes:
        t = sh.shape_type
        pos = f"({sh.left/914400 if sh.left is not None else '?':.2f},{sh.top/914400 if sh.top is not None else 0:.2f}) {sh.width/914400 if sh.width else 0:.2f}x{sh.height/914400 if sh.height else 0:.2f}" if sh.left is not None else ""
        txt = ""
        if sh.has_text_frame:
            txt = " | ".join(par.text for par in sh.text_frame.paragraphs if par.text.strip())
        extra = ""
        if t == 13: extra = f" img={sh.image.filename} {sh.image.content_type} {sh.image.size}"
        print(f"  [{t}] {sh.name} {pos}{extra} :: {txt[:400]}")
        if sh.has_table if hasattr(sh,'has_table') else False:
            for r in sh.table.rows:
                print("    ROW:", [c.text for c in r.cells])
    if s.has_notes_slide:
        n = s.notes_slide.notes_text_frame.text.strip()
        if n: print("  NOTES:", n[:1500])
