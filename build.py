import copy
import math
import sys
import uuid

from lxml import etree
from pptx import Presentation
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.shapes import PP_PLACEHOLDER
from pptx.enum.text import MSO_ANCHOR
from pptx.opc.constants import RELATIONSHIP_TYPE as RT
from pptx.oxml.ns import qn
from pptx.util import Pt

from lib import *  # noqa: F401,F403
import lib
from content import C1, C2, GLANCE, Sug
from pptx.dml.color import RGBColor

OUT = sys.argv[1] if len(sys.argv) > 1 else "out/restyled_raw.pptx"
SRC = "src/source.pptx"
A_NS = "http://schemas.openxmlformats.org/drawingml/2006/main"
P_NS = "http://schemas.openxmlformats.org/presentationml/2006/main"
R_NS = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"

src = Presentation(SRC)
NOTES = [s.notes_slide.notes_text_frame.text if s.has_notes_slide else "" for s in src.slides]

prs = Presentation()
prs.slide_width = E(10)
prs.slide_height = E(5.625)
master = prs.slide_master

# ------------------------------------------------------------------ theme
THEME_COLORS = dict(dk1="F2F0EA", lt1="0E1015", dk2="9A9DAB", lt2="171A22", accent1="8E95E0",
                    accent2="FF9A3C", accent3="4FE3D2", accent4="FF6B7A", accent5="3A3F4D",
                    accent6="C9CCD6", hlink="4FE3D2", folHlink="8E95E0")
tp = master.part.part_related_by(RT.THEME)
troot = etree.fromstring(tp.blob)
troot.set("name", "Lab Notebook at Night")
cs = troot.find(f".//{{{A_NS}}}clrScheme")
cs.set("name", "Lab Notebook at Night")
for child in cs:
    tag = etree.QName(child).localname
    for c in list(child):
        child.remove(c)
    etree.SubElement(child, f"{{{A_NS}}}srgbClr").set("val", THEME_COLORS[tag])
fsch = troot.find(f".//{{{A_NS}}}fontScheme")
fsch.set("name", "Lab Notebook at Night")
fsch.find(f"{{{A_NS}}}majorFont/{{{A_NS}}}latin").set("typeface", "Oswald")
fsch.find(f"{{{A_NS}}}minorFont/{{{A_NS}}}latin").set("typeface", "Roboto")
tp._blob = etree.tostring(troot, xml_declaration=True, encoding="UTF-8", standalone=True)

# ------------------------------------------------------------------ layouts: keep 3
KEEP = {"Title Slide", "Title Only", "Blank"}
for lay in list(prs.slide_layouts):
    if lay.name not in KEEP:
        prs.slide_layouts.remove(lay)
L_TITLE = prs.slide_layouts.get_by_name("Title Slide")
L_ONLY = prs.slide_layouts.get_by_name("Title Only")
L_BLANK = prs.slide_layouts.get_by_name("Blank")

DROP = {PP_PLACEHOLDER.DATE, PP_PLACEHOLDER.FOOTER, PP_PLACEHOLDER.SLIDE_NUMBER}
for owner in [master] + list(prs.slide_layouts):
    for ph in list(owner.placeholders):
        if ph.placeholder_format.type in DROP:
            ph._element.getparent().remove(ph._element)


def place(ph, x, y, w, h, anchor=None):
    ph.left, ph.top, ph.width, ph.height = E(x), E(y), E(w), E(h)
    if anchor:
        ph._element.txBody.find(qn("a:bodyPr")).set("anchor", anchor)


def set_lststyle(ph, xml):
    txBody = ph._element.txBody
    old = txBody.find(qn("a:lstStyle"))
    new = etree.fromstring(f'<a:lstStyle xmlns:a="{A_NS}">{xml}</a:lstStyle>')
    old.addprevious(new)
    txBody.remove(old)


for ph in master.placeholders:
    t = ph.placeholder_format.type
    if t == PP_PLACEHOLDER.TITLE:
        place(ph, 0.5, 0.48, 7.5, 0.62, "b")
    elif t == PP_PLACEHOLDER.BODY:
        place(ph, 0.5, 1.35, 9.0, 3.85, "t")
for ph in L_ONLY.placeholders:
    place(ph, 0.5, 0.48, 7.5, 0.62, "b")
for ph in L_TITLE.placeholders:
    if ph.placeholder_format.type == PP_PLACEHOLDER.CENTER_TITLE:
        place(ph, 0.6, 0.95, 5.4, 2.35, "b")
        set_lststyle(ph, '<a:lvl1pPr algn="l"><a:lnSpc><a:spcPct val="88000"/></a:lnSpc>'
                         '<a:defRPr sz="5400"/></a:lvl1pPr>')
    else:
        place(ph, 0.6, 3.55, 5.2, 1.35, "t")
        set_lststyle(ph, '<a:lvl1pPr marL="0" indent="0" algn="l"><a:spcBef><a:spcPts val="0"/></a:spcBef>'
                         '<a:spcAft><a:spcPts val="300"/></a:spcAft><a:buNone/>'
                         '<a:defRPr sz="1300"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill>'
                         '<a:latin typeface="+mn-lt"/></a:defRPr></a:lvl1pPr>')

txStyles = master._element.find(qn("p:txStyles"))
ts = txStyles.find(qn("p:titleStyle"))
new_ts = etree.fromstring(
    f'<p:titleStyle xmlns:p="{P_NS}" xmlns:a="{A_NS}"><a:lvl1pPr algn="l" defTabSz="914400" rtl="0" '
    'eaLnBrk="1" latinLnBrk="0" hangingPunct="1"><a:lnSpc><a:spcPct val="90000"/></a:lnSpc>'
    '<a:spcBef><a:spcPct val="0"/></a:spcBef><a:buNone/><a:defRPr sz="2600" b="1" kern="0" cap="all" '
    'spc="40"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mj-lt"/>'
    '<a:ea typeface="+mj-ea"/><a:cs typeface="+mj-cs"/></a:defRPr></a:lvl1pPr></p:titleStyle>')
ts.addprevious(new_ts)
txStyles.remove(ts)
for lvl in txStyles.find(qn("p:bodyStyle")):
    d = lvl.find(qn("a:defRPr"))
    if d is not None:
        d.set("sz", "1400")

# master background image
_, rId = master.part.get_or_add_image_part("assets/bg.jpg")
cSld = master._element.find(qn("p:cSld"))
old_bg = cSld.find(qn("p:bg"))
if old_bg is not None:
    cSld.remove(old_bg)
bg = etree.fromstring(
    f'<p:bg xmlns:p="{P_NS}" xmlns:a="{A_NS}" xmlns:r="{R_NS}"><p:bgPr><a:blipFill dpi="0" rotWithShape="1">'
    f'<a:blip r:embed="{rId}"/><a:srcRect/><a:stretch><a:fillRect/></a:stretch></a:blipFill>'
    '<a:effectLst/></p:bgPr></p:bg>')
cSld.insert(0, bg)

# master decoration: build on a scratch slide, then move into the master
tmp = prs.slides.add_slide(L_BLANK)
S = tmp.shapes
fr = nostyle(S.add_shape(MSO_SHAPE.RECTANGLE, E(0.18), E(0.18), E(9.64), E(5.265)))
set_fill(fr, None)
set_line(fr, "line", 0.75)
fr.name = "Frame"
x0, y0, x1, y1, L = 0.18, 0.18, 9.82, 5.445, 0.24
for pts in ([(x0, y0 + L), (x0, y0), (x0 + L, y0)], [(x1 - L, y0), (x1, y0), (x1, y0 + L)],
            [(x1, y1 - L), (x1, y1), (x1 - L, y1)], [(x0 + L, y1), (x0, y1), (x0, y1 - L)]):
    stroke(S, pts, color="text", w=1.5, alpha=0.6, name="Frame corner")
i = 0
x = 0.5
while x < 9.55:
    big = abs(x - round(x)) < 1e-6
    stroke(S, [(x, y0), (x, y0 + (0.08 if big else 0.04))], color="muted", w=0.5, alpha=0.5 if big else 0.3,
           name="Frame tick")
    x += 0.25
y = 0.5
while y < 5.2:
    big = abs(y - round(y)) < 1e-6
    stroke(S, [(x0, y), (x0 + (0.08 if big else 0.04), y)], color="muted", w=0.5, alpha=0.5 if big else 0.3,
           name="Frame tick")
    y += 0.25
num = tb(S, 9.18, 5.36, 0.44, 0.17, [{"runs": [("0", {})], "align": "c"}], font="head", size=8,
         color="muted", spacing=1, name="Slide number", anchor="m")
set_fill(num, "bg")
r = num.text_frame.paragraphs[0]._p.find(qn("a:r"))
fld = etree.SubElement(r.getparent(), qn("a:fld"))
fld.set("id", "{B6F15528-21DE-4FAA-801E-634DDDAF4B2B}")
fld.set("type", "slidenum")
for c in list(r):
    fld.append(c)
fld.find(qn("a:t")).text = "‹#›"
r.getparent().remove(r)
mtree = master.shapes._spTree
for k, el in enumerate(list(S._spTree)[2:]):
    mtree.insert(2 + k, el)
for k, el in enumerate(mtree.iter(qn("p:cNvPr"))):
    el.set("id", str(100 + k))
# drop the scratch slide
sldIdLst = prs.slides._sldIdLst
sid = sldIdLst[0]
prs.part.drop_rel(sid.rId)
sldIdLst.remove(sid)

# ------------------------------------------------------------------ helpers for slides
GAME = {1: dict(acc="amber", icon="lens", ghost=None), 2: dict(acc="cyan", icon="helix", ghost="cyan"),
        0: dict(acc="peri", icon="gear", ghost=None)}


def new_slide(layout, idx):
    s = prs.slides.add_slide(layout)
    s.notes_slide.notes_text_frame.text = NOTES[idx - 1]
    return s


def owner_tag(slide, text, game):
    acc = GAME[game]["acc"]
    mini_icon(slide.shapes, GAME[game]["icon"], 0.5, 0.25, s=0.2, color=acc)
    tb(slide.shapes, 0.8 if game != 2 else 0.84, 0.25, 5.0, 0.22, text, font="head", size=9.5, bold=True,
       color=acc, spacing=1.8, anchor="m", name="Owner tag")


def content_slide(idx, title, tag=None, game=0):
    s = new_slide(L_ONLY, idx)
    s.shapes.title.text = title
    if tag:
        owner_tag(s, tag, game)
    return s


def lab(label_text, rest, color="text", rest_color="soft"):
    return [(label_text, {"bold": True, "color": color}), (rest, {"color": rest_color})]


SUG_STYLE = {"font": "hand", "color": "peri", "bold": False, "italic": False}


def V(v, style=None):
    """Runs for a content value; suggestions get a visible '(suggested)' tag."""
    runs = [(str(v), dict(style or {}))]
    if isinstance(v, Sug):
        runs.append(("  (suggested)", dict(SUG_STYLE)))
    return runs


DOODLE_C = (8.95, 0.76)


def doodle(slide, kind, game):
    S = slide.shapes
    acc = GAME[game]["acc"]
    cx, cy = DOODLE_C

    def draw(cx, cy, c, a, d, main):
        if kind == "bulb":
            lightbulb(S, cx, cy + 0.04, 0.72, color=c, accent=acc if main else c, alpha=a, dash=d)
        elif kind == "loop":
            loop_arrows(S, cx, cy, 0.3, color=c, alpha=a, dash=d)
            if main:
                dot(S, cx, cy, 0.05, color=acc)
        elif kind == "puzzle":
            puzzle(S, cx - 0.26, cy - 0.24, 0.5, color=c, alpha=a, dash=d)
        elif kind == "monitor":
            monitor(S, cx - 0.4, cy - 0.33, 0.8, 0.5, color=c, accent=acc if main else c, alpha=a, dash=d)
        elif kind == "palette":
            palette(S, cx, cy, 0.38, color=c, alpha=a, dash=d, dabs=("amber", "cyan", "peri", "coral") if main else ())
        elif kind == "cube":
            cube(S, cx, cy, 0.3, color=c, alpha=a, dash=d)
        elif kind == "clip":
            clipboard(S, cx - 0.25, cy - 0.32, 0.5, 0.64, color=c, accent=acc if main else c, alpha=a, dash=d)

    if game == 2:
        draw(cx + 0.11, cy - 0.08, "cyan", 0.55, "dash", False)
    draw(cx, cy, "text", None, None, True)
    if game == 1:
        magnifier(S, cx + 0.33, cy + 0.2, 0.13, ang=45, w=1.25, handle=1.0, line="amber", accent="amber",
                  name="Sketch: tiny lens")


def table(slide, x, y, colw, rowh, rows, accent, header_font=11, body_size=10.5, first_col_head=False,
          name="Table", header_colors=None):
    gf = slide.shapes.add_table(len(rows), len(colw), E(x), E(y), E(sum(colw)), E(sum(rowh)))
    gf.name = name
    tbl = gf.table
    tblPr = tbl._tbl.tblPr
    tblPr.set("firstRow", "0")
    tblPr.set("bandRow", "0")
    sid = tblPr.find(qn("a:tableStyleId"))
    if sid is None:
        sid = etree.SubElement(tblPr, qn("a:tableStyleId"))
    sid.text = "{2D5ABB26-0587-4C30-8999-92F81FD0307C}"
    for j, w in enumerate(colw):
        tbl.columns[j].width = E(w)
    for i, h in enumerate(rowh):
        tbl.rows[i].height = E(h)
    for i, row in enumerate(rows):
        for j, val in enumerate(row):
            cell = tbl.cell(i, j)
            tcPr = cell._tc.get_or_add_tcPr()
            for c in list(tcPr):
                tcPr.remove(c)
            for side in ("lnL", "lnR", "lnT", "lnB"):
                ln = etree.SubElement(tcPr, qn(f"a:{side}"))
                if side == "lnB":
                    ln.set("w", str(Pt(1.25 if i == 0 else 0.75)))
                    sf = etree.SubElement(ln, qn("a:solidFill"))
                    etree.SubElement(sf, qn("a:schemeClr")).set(
                        "val", {"amber": "accent2", "cyan": "accent3", "peri": "accent1"}[accent] if i == 0 else "accent5")
                else:
                    ln.set("w", "0")
                    etree.SubElement(ln, qn("a:noFill"))
            sf = etree.SubElement(tcPr, qn("a:solidFill"))
            sc = etree.SubElement(sf, qn("a:schemeClr"))
            sc.set("val", "bg2")
            etree.SubElement(sc, qn("a:alpha")).set("val", "90000" if i == 0 else "60000")
            cell.margin_left = cell.margin_right = E(0.12)
            cell.margin_top = cell.margin_bottom = E(0.03)
            cell.vertical_anchor = MSO_ANCHOR.MIDDLE
            tf = cell.text_frame
            tf.word_wrap = True
            if i == 0:
                hc = (header_colors or {}).get(j, accent)
                fill_tf(tf, [V(val)], font="head", size=header_font, bold=True, color=hc, spacing=1)
            elif j == 0 and first_col_head:
                fill_tf(tf, [V(val)], font="head", size=12, bold=False, color="text", spacing=0.5)
            else:
                fill_tf(tf, [V(val)], font="body", size=body_size, color="soft" if j else "text",
                        bold=(j == 0))
    return gf


# ================================================================== SLIDES
# ---- 1 Title
s = new_slide(L_TITLE, 1)
s.shapes.title.text = "TEAM 4 GAME PITCH"
sub = s.placeholders[1]
fill_tf(sub.text_frame, [
    lab("Game #1: ", "[Game 1 title]", "amber", "text"),
    lab("Game #2: ", "[Game 2 title]", "cyan", "text"),
    lab("Presented by: ", "Adil, Ben, Tong, Thanh", "peri", "text"),
], size=14)
S = s.shapes


def dna_through_lens(S, x0, x1, yc, lx, ly, lr, a_small=0.12, a_big=0.34, turns_per_in=0.9):
    g = group(S, "Sketch: DNA under the lens")
    n = int((x1 - x0) / 0.02)
    for ph, col in ((0, "text"), (math.pi, "cyan")):
        out_seg, in_seg = [], []
        segs_out, segs_in = [], []
        for k in range(n + 1):
            x = x0 + (x1 - x0) * k / n
            inside = math.hypot(x - lx, yc - ly) < lr * 0.84
            if inside:
                y = yc + a_big * math.sin(2 * math.pi * turns_per_in * 0.55 * (x - lx) + ph)
                if math.hypot(x - lx, y - ly) < lr * 0.82:
                    in_seg.append((x, y))
                elif in_seg:
                    segs_in.append(in_seg)
                    in_seg = []
                if out_seg:
                    segs_out.append(out_seg)
                    out_seg = []
            else:
                y = yc + a_small * math.sin(2 * math.pi * turns_per_in * (x - x0) + ph)
                out_seg.append((x, y))
                if in_seg:
                    segs_in.append(in_seg)
                    in_seg = []
        for sg in (out_seg, in_seg):
            if sg:
                (segs_in if sg is in_seg else segs_out).append(sg)
        for sg in segs_out:
            if len(sg) > 1:
                stroke(g.shapes, wobble(sg, 0.003), color=col, w=1.25, alpha=0.85)
        for sg in segs_in:
            if len(sg) > 1:
                stroke(g.shapes, wobble(sg, 0.004), color=col, w=2.25)
    # rungs inside the lens (magnified) and outside (small)
    for k in range(int((x1 - x0) / 0.11)):
        x = x0 + 0.05 + k * 0.11
        inside = math.hypot(x - lx, yc - ly) < lr * 0.84
        if inside:
            a, f, off = a_big, turns_per_in * 0.55, x - lx
        else:
            a, f, off = a_small, turns_per_in, x - x0
        ya = yc + a * math.sin(2 * math.pi * f * off)
        yb = yc + a * math.sin(2 * math.pi * f * off + math.pi)
        if abs(ya - yb) < a * 0.6:
            continue
        if inside and (math.hypot(x - lx, ya - ly) > lr * 0.8 or math.hypot(x - lx, yb - ly) > lr * 0.8):
            continue
        stroke(g.shapes, [(x, ya), (x, yb)], color="cyan", w=1.0 if inside else 0.6, alpha=0.6)
    return done(g)


LX, LY, LR = 7.35, 2.35, 0.98
stroke(S, circle_pts(LX, LY, LR * 0.93, hand=False), color=None, closed=True, fill="amber", fill_alpha=0.10,
       name="Lens tint")
dna_through_lens(S, 5.95, 9.55, LY, LX, LY, LR)
magnifier(S, LX, LY, LR, ang=52, w=2.25, tint=False, handle=1.05, name="Sketch: magnifying glass")
planet(S, 9.0, 0.8, 0.26, accent="peri")
constellation(S, [(6.15, 4.85), (6.55, 4.55), (7.0, 4.72), (7.25, 4.35), (7.7, 4.5)], accent="peri")
note(S, 5.95, 0.82, 1.2, 0.4, "magnify", color="amber", size=20, rot=-6)
hand_arrow(S, 6.35, 1.2, 6.62, 1.6, color="amber", bend=-0.35, w=1.25)
note(S, 8.55, 1.42, 1.0, 0.4, "clone", color="cyan", size=20, rot=-4)
hand_arrow(S, 9.12, 1.62, 9.3, 2.12, color="cyan", bend=-0.4, w=1.25)

# ---- 2 Meet the team
s = content_slide(2, "Meet the Team")
S = s.shapes
planet(S, 9.05, 0.78, 0.24)
constellation(S, [(7.95, 0.95), (8.2, 0.55), (8.45, 0.78), (8.62, 0.42)], accent="peri")
cards = [
    ("Game Design", "Ben & Adil", ["Gameplay", "Level design", "Mechanic design", "Puzzle design", "Polish"], "puzzle"),
    ("3D Art", "Tong", ["Modeling", "Environment", "Animation", "Texturing"], "cube"),
    ("Production", "Thanh", ["Planning", "Leadership", "Working rules", "Management"], "gear"),
]
for i, (role, who, items, ic) in enumerate(cards):
    x = 0.5 + i * 3.05
    card(S, x, 1.35, 2.9, 2.5, "peri")
    tb(S, x + 0.22, 1.5, 2.6, 0.45, [[(role, {"font": "head", "size": 16, "bold": True}),
                                       (" · ", {"color": "muted"}),
                                       (who, {"font": "hand", "size": 19, "color": "peri"})]],
       anchor="t", name="Card heading")
    if ic == "puzzle":
        puzzle(S, x + 2.08, 3.15, 0.46, w=1.25)
    elif ic == "cube":
        cube(S, x + 2.33, 3.38, 0.27, w=1.25)
    else:
        gear(S, x + 2.33, 3.38, 0.27, teeth=10, w=1.25)
    tb(S, x + 0.22, 2.05, 2.0, 1.7, [{"runs": [(t, {})], "bullet": "peri", "after": 3} for t in items],
       size=12.5, color="soft", name="Card list")
card(S, 0.5, 4.0, 9.0, 1.2, "peri")
label(S, 0.72, 4.12, 5.0, "EVERY CONCEPT WE PITCH", "peri")
checks = ["One clear objective", "Mechanics & puzzles first", "A 3D world we can build", "No story or sound needed",
          "Fits our 11 weeks"]
for i, t in enumerate(checks):
    pill(S, 0.72 + i * 1.73, 4.5, 1.63, 0.48, [("✓  ", {"color": "peri", "font": "body", "bold": True}),
                                               (t, {"font": "body", "bold": False})],
         "peri", filled=False, size=10, spacing=0, name="Checklist item")


# ---- game sections
def game_title(idx, game, title, num, c):
    acc = GAME[game]["acc"]
    s = new_slide(L_TITLE, idx)
    S = s.shapes
    t = s.shapes.title
    place(t, 0.6, 1.4, 4.9, 1.1, "t")
    t.text = title
    t.text_frame.paragraphs[0].runs[0].font.size = Pt(44)
    mini_icon(S, GAME[game]["icon"], 0.6, 1.02, s=0.24, color=acc)
    tb(S, 0.98 if game == 1 else 1.02, 1.0, 3.0, 0.28, num, font="head", size=13, bold=True, color=acc,
       spacing=4, anchor="m", name="Game number")
    body = s.placeholders[1]
    place(body, 0.6, 2.55, 4.85, 2.0, "t")
    insp = c["inspired"][0] + " meets " + c["inspired"][1]
    fill_tf(body.text_frame, [
        {"runs": lab("Pitch: ", c["pitch"], acc, "text"), "after": 6},
        {"runs": lab("Objective: ", c["objective"], acc, "text"), "after": 6},
        {"runs": lab("Inspired by: ", insp, acc, "text"), "after": 6},
        {"runs": lab("Genre · Platform · Engine: ", c["genre"], acc, "text")},
    ], size=12.5)
    return s


# ---- 3 Game 1 title
s = game_title(3, 1, "[Game 1 Title]", "GAME 01", C1)
S = s.shapes
CX, CY, RR = 7.55, 2.62, 1.72
lens_ticks(S, CX, CY, RR + 0.05, skip=((38, 64),), color="text")
img_ph(S, CX - 1.45, CY - 1.45, 2.9, 2.9, "Key art", "amber", oval=True, cap_size=18)
magnifier(S, CX, CY, RR, ang=51, w=2.5, tint=False, handle=0.42, name="Sketch: magnifying glass")
note(S, 5.55, 0.55, 0.9, 0.5, "×10", color="amber", size=28, rot=-8)
hand_arrow(S, 6.15, 0.95, 6.3, 1.35, color="amber", bend=-0.4, w=1.25)
ruler(S, 5.6, 4.75, 1.7, 0.17, ang=-6, color="text", w=1.0)
note(S, 5.75, 4.98, 1.6, 0.4, "actual size?", color="muted", size=15, rot=-6)


def sug_tag(S, x, y, name="Suggested tag"):
    return tb(S, x, y, 1.2, 0.24, [[("(suggested)", {})]], font="hand", size=13, color="peri", name=name,
              anchor="m")


def labv(k, v, size=None):
    """Bold label + content value (suggestion-aware)."""
    return [(k, {"bold": True, "color": "text"})] + V(v, {"color": "soft"})


# ---- generic game content slides
def concept(idx, game, tag, c):
    acc = GAME[game]["acc"]
    s = content_slide(idx, "Core Concept & Experience", tag, game)
    S = s.shapes
    doodle(s, "bulb", game)
    card(S, 0.5, 1.35, 4.35, 2.3, acc)
    label(S, 0.72, 1.48, 3.9, "CORE MECHANIC", acc)
    tb(S, 0.72, 1.76, 3.95, 0.5, [V(c["core"])], size=12.5, name="Core mechanic")
    tb(S, 0.72, 2.36, 3.95, 1.22, [{"runs": labv("Creates challenge by: ", c["challenge"]), "after": 4},
                                  {"runs": labv("Creates discovery by: ", c["discovery"]), "after": 4},
                                  {"runs": labv("Works without story because: ", c["nostory"])}], size=10.5)
    card(S, 5.05, 1.35, 4.45, 2.3, acc)
    label(S, 5.27, 1.48, 2.6, "PLAYER EXPERIENCE", acc)
    if c["feelings_sug"]:
        sug_tag(S, 7.0, 1.46)
    for k, f in enumerate(c["feelings"]):
        pill(S, 5.27 + (k % 2) * 2.08, 1.8 + (k // 2) * 0.5, 1.95, 0.4, f, acc, filled=False,
             size=14, font="hand", bold=True, spacing=0.5, name="Feeling")
    tb(S, 5.27, 2.82, 4.05, 0.75, [V(c["moment"])], size=11, italic=True, color="soft", name="Experience note")
    gr = pill(S, 0.5, 3.85, 9.0, 0.62, [("Golden rule:  ", {"font": "head", "size": 15, "bold": True, "color": acc,
                                                              "spacing": 1})] +
              V(c["golden"], {"font": "body", "size": 13, "color": "text", "spacing": 0, "bold": False}),
              acc, filled=False, line_w=1.5, name="Golden rule")
    gr.adjustments[0] = 0.12
    sparkle(S, 0.82, 4.16, 0.11, color=acc)
    sparkle(S, 9.18, 4.16, 0.11, color=acc)
    tb(S, 0.5, 4.66, 9.0, 0.3, [{"runs": [("Pitch line for this slide: ", {"bold": True, "color": "soft"})] +
                                         V(c["pitchline"], {"color": "text"}), "align": "c"}],
       size=11.5, name="Pitch line")


def gameplay(idx, game, tag, c):
    acc = GAME[game]["acc"]
    s = content_slide(idx, "Gameplay & Mechanics", tag, game)
    S = s.shapes
    doodle(s, "loop", game)
    card(S, 0.5, 1.35, 9.0, 1.5, acc)
    label(S, 0.72, 1.47, 4.0, "GAMEPLAY LOOP", acc)
    xs = [0.5 + 9.0 * (i + 0.5) / 6 for i in range(6)]
    yc = 2.0
    for i, (x, t) in enumerate(zip(xs, c["loop"])):
        r = 0.15 + 0.024 * i if game == 1 else 0.19
        if game == 2:
            stroke(S, circle_pts(x + 0.06, yc - 0.05, r, amp=0.0, hand=False), color="cyan", w=1.0, alpha=0.5,
                   dash="dash", name="Badge clone")
        stroke(S, circle_pts(x, yc, r), color=acc, w=1.75, fill="bg", fill_alpha=0.6, name="Badge")
        tb(S, x - 0.3, yc - 0.17, 0.6, 0.34, [{"runs": [(str(i + 1), {})], "align": "c"}], font="head",
           size=(11 + i * 1.2) if game == 1 else 13, bold=True, color=acc, anchor="m", name="Badge number")
        tb(S, x - 0.72, 2.36, 1.44, 0.42, [{"runs": V(t), "align": "c"}], size=11, bold=True, name="Loop step")
        if i < 5:
            r2 = 0.15 + 0.024 * (i + 1) if game == 1 else 0.19
            hand_arrow(S, x + r + 0.12, yc - 0.02, xs[i + 1] - r2 - 0.12, yc - 0.02, color="text", bend=0.0, w=1.25,
                       alpha=0.8)
    card(S, 0.5, 3.0, 6.0, 2.2, acc)
    label(S, 0.72, 3.12, 4.0, "CORE MECHANICS", acc)
    for k, (name, what) in enumerate(c["mechs"]):
        x = 0.72 + (k % 2) * 2.9
        y = 3.5 + (k // 2) * 0.86
        stroke(S, circle_pts(x + 0.14, y + 0.14, 0.14), color=acc, w=1.25, name="Badge")
        tb(S, x, y, 0.28, 0.28, [{"runs": [(str(k + 1), {})], "align": "c"}], font="head", size=10, bold=True,
           color=acc, anchor="m", name="Badge number")
        tb(S, x + 0.38, y - 0.02, 2.4, 0.3, [V(name)], font="head", size=14, bold=True, name="Mechanic")
        tb(S, x + 0.38, y + 0.29, 2.4, 0.45, [V(what)], size=10.5, color="soft", name="Mechanic detail")
    card(S, 6.7, 3.0, 2.8, 2.2, acc)
    pill(S, 6.92, 3.13, 0.75, 0.26, "WIN", acc, size=9.5)
    tb(S, 6.92, 3.45, 2.45, 0.68, [{"runs": V(t), "bullet": acc, "after": 2} for t in c["win"]],
       size=10.5, color="soft", name="Win")
    pill(S, 6.92, 4.17, 0.75, 0.26, "FAIL", "coral", size=9.5)
    tb(S, 6.92, 4.49, 2.45, 0.68, [{"runs": V(t), "bullet": "coral", "after": 2} for t in c["fail"]],
       size=10.5, color="soft", name="Fail")


def level(idx, game, tag, c):
    acc = GAME[game]["acc"]
    s = content_slide(idx, "Level & Puzzle Design", tag, game)
    S = s.shapes
    doodle(s, "puzzle", game)
    img_ph(S, 0.5, 1.4, 4.3, 2.0, "Level map / blockout", acc)
    pill(S, 0.65, 1.53, 0.8, 0.26, "LEVEL", acc, size=9.5)
    card(S, 0.5, 3.58, 4.3, 1.62, acc)
    tb(S, 0.72, 3.7, 3.95, 1.45, [{"runs": labv(k, v), "after": 3} for k, v in c["level"]], size=10.5)
    img_ph(S, 5.0, 1.4, 4.5, 2.0, "Puzzle mockup", acc)
    pill(S, 5.15, 1.53, 0.9, 0.26, "PUZZLE", acc, size=9.5)
    card(S, 5.0, 3.58, 4.5, 1.62, acc)
    tb(S, 5.22, 3.7, 4.15, 1.45, [{"runs": labv(k, v), "after": 3} for k, v in c["puzzle"]], size=10.5)


def mockup(idx, game, tag, c):
    acc = GAME[game]["acc"]
    s = content_slide(idx, "In-Game Mockup & Polish", tag, game)
    S = s.shapes
    doodle(s, "monitor", game)
    img_ph(S, 0.5, 1.4, 5.85, 3.8, "In-game mockup with HUD", acc, cap_size=18)
    card(S, 6.6, 1.35, 2.9, 1.6, acc)
    label(S, 6.82, 1.46, 2.5, "HUD & UI", acc)
    tb(S, 6.82, 1.76, 2.5, 1.15, [{"runs": [(t, {})], "bullet": acc, "after": 1} for t in
                                  ["Objective tracker", "Interaction prompts", "Inventory", "Menus & pause"]],
       size=11, color="soft")
    card(S, 6.6, 3.08, 2.9, 2.12, acc)
    label(S, 6.82, 3.19, 2.5, "GAME FEEL & POLISH", acc)
    tb(S, 6.82, 3.48, 2.6, 1.68, [{"runs": labv(k, v), "bullet": acc, "after": 4} for k, v in c["polish"]],
       size=10.5)


def ref_img(S, path, x, y, w, h, caption, credit, acc):
    pic = S.add_picture(path, E(x), E(y), E(w), E(h))
    iw, ih = pic.image.size
    img_ar, box_ar = iw / ih, w / h
    if box_ar > img_ar:
        cut = 1 - img_ar / box_ar
        pic.crop_top = cut * 0.35
        pic.crop_bottom = cut * 0.65
    else:
        cut = (1 - box_ar / img_ar) / 2
        pic.crop_left = pic.crop_right = cut
    pic.name = "Reference image: " + caption
    set_line(pic, "line", 0.75)
    brackets(S, x, y, w, h, acc)
    pill(S, x + 0.1, y + 0.1, 1.8 if len(caption) > 16 else 1.3, 0.24, caption.upper(), acc, size=8,
         name="Reference tag")
    cr = tb(S, x + w - 1.3, y + h - 0.25, 1.22, 0.19, [{"runs": [("Ref: " + credit, {})], "align": "r"}],
            font="body", size=8, color="text", anchor="m", name="Image credit")
    set_fill(cr, "bg", 0.35)
    cr.text_frame.margin_right = E(0.05)
    return pic


def art(idx, game, tag, c):
    acc = GAME[game]["acc"]
    s = content_slide(idx, "Art Direction & Environment", tag, game)
    S = s.shapes
    doodle(s, "palette", game)
    img_ph(S, 0.5, 1.4, 5.3, 2.5, "Environment concept", acc, cap_size=18)
    card(S, 0.5, 4.08, 5.3, 1.12, acc)
    tb(S, 0.72, 4.18, 4.95, 0.98, [{"runs": labv(k, v), "after": 3} for k, v in c["art"]], size=11)
    ref_img(S, c["refs"][0][0], 6.05, 1.4, 3.45, 1.12, "Style reference", c["refs"][0][1], acc)
    ref_img(S, c["refs"][1][0], 6.05, 2.78, 3.45, 1.12, "Environment reference", c["refs"][1][1], acc)
    card(S, 6.0, 4.08, 3.5, 1.12, acc)
    label(S, 6.22, 4.18, 1.2, "PALETTE", acc)
    sug_tag(S, 7.2, 4.16)
    for k, hexc in enumerate(c["palette"]):
        sw = nostyle(S.add_shape(MSO_SHAPE.OVAL, E(6.22 + k * 0.62), E(4.5), E(0.5), E(0.5)))
        sw.fill.solid()
        sw.fill.fore_color.rgb = RGBColor.from_string(hexc)
        set_line(sw, "text", 1.0, alpha=0.6)
        sw.name = "Palette swatch #" + hexc


def pipeline(idx, game, tag, c):
    acc = GAME[game]["acc"]
    s = content_slide(idx, "3D Asset Pipeline", tag, game)
    S = s.shapes
    doodle(s, "cube", game)
    cols = [("MODEL", "Maya", "Model turntable"), ("TEXTURE", "Substance Painter", "Material sheet"),
            ("ANIMATE", "Maya", "Animation clip"), ("IN ENGINE", "Unity", "In-engine shot")]
    for i, ((tg, tool, cap), items) in enumerate(zip(cols, c["pipe"])):
        x = 0.5 + i * 2.3
        card(S, x, 1.35, 2.05, 3.85, acc)
        pill(S, x + 0.17, 1.5, 1.1, 0.26, tg, acc, size=9.5)
        tb(S, x + 0.17, 1.84, 1.8, 0.3, tool, font="head", size=14, bold=True, name="Tool")
        img_ph(S, x + 0.2, 2.25, 1.65, 1.5, cap, acc, cap_size=14)
        tb(S, x + 0.17, 3.9, 1.8, 1.25, [{"runs": V(t), "bullet": acc, "after": 3} for t in items],
           size=10.5, color="soft", name="Pipeline notes")
        if i < 3:
            hand_arrow(S, x + 2.06, 3.0, x + 2.29, 3.0, color=acc, bend=0.0, w=1.5)


def scope(idx, game, tag, c):
    acc = GAME[game]["acc"]
    s = content_slide(idx, "Scope & Risks", tag, game)
    S = s.shapes
    doodle(s, "clip", game)
    groups = [("MUST HAVE", True, c["must"]), ("SHOULD HAVE", False, c["should"]), ("COULD HAVE", False, c["could"])]
    for i, (tg, filled, items) in enumerate(groups):
        x = 0.5 + i * 3.05
        card(S, x, 1.35, 2.9, 1.78, acc)
        pill(S, x + 0.2, 1.48, 1.3, 0.27, tg, acc if i < 2 else "muted", filled=filled, size=9.5,
             text_color=None if filled else (acc if i == 1 else "muted"))
        tb(S, x + 0.2, 1.84, 2.6, 1.25, [{"runs": V(t), "bullet": acc, "after": 1} for t in items],
           size=10.5, color="soft", name="Scope list")
    rows = [["Risk", "Why", "Solution"]] + [list(r) for r in c["risks"]]
    table(s, 0.5, 3.3, [3.4, 2.8, 2.8], [0.38, 0.5, 0.5, 0.5], rows, acc, body_size=10.5, name="Risk table")
    if c["risks_sug"]:
        sug_tag(S, 8.3, 3.37)


TAGS1 = {
    4: "GAME 1 · CONCEPT", 5: "GAME 1 · GAME DESIGN · BEN & ADIL", 6: "GAME 1 · GAME DESIGN · BEN & ADIL",
    7: "GAME 1 · GAME DESIGN · BEN & ADIL", 8: "GAME 1 · 3D ART · TONG", 9: "GAME 1 · 3D ART · TONG",
    10: "GAME 1 · PRODUCTION · THANH"}
SECTION_FNS = [concept, gameplay, level, mockup, art, pipeline, scope]
for k, fn in enumerate(SECTION_FNS):
    fn(4 + k, 1, TAGS1[4 + k], C1)

# ---- 11 Game 2 title
s = game_title(11, 2, "[Game 2 Title]", "GAME 02", C2)
S = s.shapes
bx, by, bw, bh = 5.75, 1.62, 3.0, 3.05
for k, a in ((2, 0.35), (1, 0.7)):
    gh = nostyle(S.add_shape(MSO_SHAPE.RECTANGLE, E(bx + 0.3 * k), E(by - 0.27 * k), E(bw), E(bh)))
    set_fill(gh, "panel", 0.8)
    set_line(gh, "cyan", 1.0, alpha=a, dash="dash")
    gh.name = "Clone frame " + str(k)
img_ph(S, bx, by, bw, bh, "Key art", "cyan", cap_size=18)
note(S, 5.35, 0.62, 1.3, 0.4, "clone ×2", color="cyan", size=19, rot=-6)
hand_arrow(S, 6.25, 0.92, 6.32, 1.3, color="cyan", bend=-0.45, w=1.25)
note(S, 5.2, 4.85, 1.0, 0.4, "original", color="text", size=18, rot=-5)
hand_arrow(S, 6.08, 4.98, 6.25, 4.75, color="text", bend=0.45, w=1.25)
for k, (a, d, cc) in enumerate(((None, None, "text"), (0.75, "dash", "cyan"), (0.4, "dash", "cyan"))):
    person(S, 0.85 + k * 0.42, 4.62, 0.48, color=cc, w=1.25, alpha=a, dash=d,
           name="Sketch: person" if k == 0 else "Sketch: clone")
dna(S, 4.95, 2.6, 4.25, 0.25, turns=1.2, w=1.0, horizontal=True, name="Sketch: DNA helix")

for k, fn in enumerate(SECTION_FNS):
    fn(12 + k, 2, TAGS1[4 + k].replace("GAME 1", "GAME 2"), C2)

# ---- 19 Two games at a glance
s = content_slide(19, "Two Games at a Glance")
S = s.shapes
magnifier(S, 8.62, 0.72, 0.2, ang=45, w=1.5, handle=1.0, name="Sketch: magnifying glass")
dna(S, 9.28, 0.36, 1.18, 0.11, turns=1.5, w=1.25, name="Sketch: DNA helix")
rows = [["", "[Game 1 title]", "[Game 2 title]"]] + GLANCE
table(s, 0.5, 1.4, [2.5, 3.25, 3.25], [0.55] + [0.5] * 6, rows, "peri", header_font=14, body_size=11.5,
      first_col_head=True, header_colors={1: "amber", 2: "cyan"})
mini_icon(S, "lens", 3.12, 1.56, s=0.22, color="amber")
mini_icon(S, "helix", 6.37, 1.56, s=0.22, color="cyan")
# shift header text right of the icons
tbl = [sh for sh in S if sh.has_table][0].table
for j in (1, 2):
    tbl.cell(0, j).margin_left = E(0.5)

# ---- 20 Plan & Roadmap
s = content_slide(20, "Plan & Roadmap", "PRODUCTION · THANH · PLANNING", 0)
S = s.shapes
rocket(S, 9.0, 0.78, 0.62, ang=40, accent="amber")
phases = [("PROTOTYPE", "WEEK 2–4 · 12–30 OCT", "PROOF OF CONCEPT",
           ["Core loop playable in-engine", "Art pipeline proven", "Puzzles tested with players",
            "Level and mechanic foundation"]),
          ("BUILD", "WEEK 5–8 · 2–27 NOV", "BUILD THE GAME",
           ["Full puzzle set playable", "Art direction in the build", "Weekly playtest and fix list",
            "Features frozen on 27 Nov"]),
          ("POLISH", "WEEK 9–10 · 30 NOV–11 DEC", "REFINE WHAT WORKS",
           ["Playtest feedback drives every change", "Bug fixing and game feel", "Cut what we cannot finish well",
            "No new features"]),
          ("SUBMIT", "WEEK 11 · 16 DEC", "SUBMIT AND REFLECT",
           ["Final build tested end to end", "Submission pack checked", "Team review: lessons learned"])]
ly = 2.42
hstroke(S, [(0.5, ly), (9.45, ly)], amp=0.006, color="text", w=1.25, alpha=0.55, arrow=True, name="Timeline")
for i, (ph, wk, head, items) in enumerate(phases):
    x = 0.5 + i * 2.28
    tb(S, x, 1.35, 2.15, 0.42, ph, font="head", size=22, bold=True, color="peri", spacing=1.5, name="Phase")
    tb(S, x, 1.78, 2.15, 0.28, wk, font="body", size=10.5, color="muted", bold=True, name="Phase dates")
    if i < 3:
        stroke(S, circle_pts(x + 0.12, ly, 0.1), color="peri", w=1.5, fill="bg", name="Milestone")
        dot(S, x + 0.12, ly, 0.045, color="peri")
    else:
        sparkle(S, x + 0.12, ly, 0.17, color="amber")
    tb(S, x, 2.7, 2.15, 0.3, head, font="head", size=12.5, bold=True, color="text", spacing=1, name="Phase goal")
    tb(S, x, 3.08, 2.12, 2.1, [{"runs": [(t, {})], "bullet": "peri", "after": 6} for t in items], size=12,
       color="soft", name="Phase tasks")
note(S, 3.75, 2.05, 1.3, 0.3, "feature freeze!", color="amber", size=15, rot=-3)
hand_arrow(S, 4.95, 2.12, 5.2, 2.33, color="amber", bend=-0.4, w=1.0)

# ---- 21 How we run the team
s = content_slide(21, "How We Run the Team", "PRODUCTION · THANH", 0)
S = s.shapes
gear(S, 8.82, 0.74, 0.3, teeth=11, w=1.5)
gear(S, 9.3, 1.03, 0.19, teeth=8, w=1.25, color="peri")
teams = [("LEADERSHIP", ["Producer & team lead: Thanh", "Design calls: Ben & Adil", "Art calls: Tong",
                         "[Tie-breaker: how we decide when we disagree]"]),
         ("WORKING RULES", ["[Weekly meeting: day / time]", "[Daily check-in channel]", "[Definition of done]",
                            "[Version control & naming rules]"]),
         ("MANAGEMENT", ["Tasks tracked in [tool]", "Weekly playtest → fix list",
                         "Must / Should / Could scope, freeze in week 8",
                         "Team risks: no story → clear objective; no audio designer → visual feedback"])]
for i, (tg, items) in enumerate(teams):
    x = 0.5 + i * 3.05
    card(S, x, 1.35, 2.9, 3.85, "peri")
    pill(S, x + 0.2, 1.52, 1.55, 0.3, tg, "peri", size=10)
    tb(S, x + 0.2, 2.05, 2.55, 3.05, [{"runs": [(t, {})], "bullet": "peri", "after": 12} for t in items],
       size=14, color="soft")

# ---- 22 Thank you
s = new_slide(L_TITLE, 22)
s.shapes.title.text = "THANK YOU"
place(s.shapes.title, 0.6, 1.0, 5.4, 2.0, "b")
s.shapes.title.text_frame.paragraphs[0].runs[0].font.size = Pt(66)
sub = s.placeholders[1]
place(sub, 0.6, 3.2, 5.2, 1.2, "t")
fill_tf(sub.text_frame, [[("Questions & feedback", {"font": "head", "size": 20, "bold": True, "color": "peri"})],
                         [("Team 4: Adil · Ben · Tong · Thanh", {"size": 14, "color": "soft"})]])
S = s.shapes
planet(S, 7.9, 2.2, 0.85, accent="peri", w=1.75)
rocket(S, 6.55, 3.95, 0.9, ang=35, accent="amber", w=1.75)
constellation(S, [(8.4, 4.35), (8.85, 4.05), (9.2, 4.4), (9.35, 3.75)], accent="cyan")
magnifier(S, 9.05, 0.75, 0.22, ang=45, w=1.5, handle=1.0, name="Sketch: magnifying glass")
dna(S, 0.78, 7.45, 8.6, 0.12, turns=1.6, w=1.25, horizontal=True, name="Sketch: DNA helix")

# ------------------------------------------------------------------ sections
SECTIONS = [("Intro", 1, 2), ("Game 1 · Magnify", 3, 10), ("Game 2 · Cloning", 11, 18), ("Team & Plan", 19, 22)]
ids = [sid.id for sid in prs.slides._sldIdLst]
P14 = "http://schemas.microsoft.com/office/powerpoint/2010/main"
ext_xml = (f'<p:extLst xmlns:p="{P_NS}"><p:ext uri="{{521415D9-36F7-43E2-AB2F-B90AF26B5E84}}">'
           f'<p14:sectionLst xmlns:p14="{P14}">')
for name, a, b in SECTIONS:
    ext_xml += f'<p14:section name="{name.replace("&", "&amp;")}" id="{{{str(uuid.uuid4()).upper()}}}"><p14:sldIdLst>'
    ext_xml += "".join(f'<p14:sldId id="{i}"/>' for i in ids[a - 1:b])
    ext_xml += "</p14:sldIdLst></p14:section>"
ext_xml += "</p14:sectionLst></p:ext></p:extLst>"
pres_el = prs.part._element
old = pres_el.find(qn("p:extLst"))
if old is not None:
    pres_el.remove(old)
pres_el.append(etree.fromstring(ext_xml))

prs.core_properties.title = "Team 4 Game Pitch"
prs.core_properties.author = "Team 4"
prs.save(OUT)
print("saved", OUT, len(prs.slides), "slides")
