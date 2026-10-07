"""Team 4 Game Pitch - Portal-inspired 'test chamber' theme.

Light wall-panel slides for content, dark slides for the title and the two game section openers.
Orange = Game 1 (scale), blue = Game 2 (clones), graphite = team slides. Content comes from content.py.
"""
import sys
import uuid

from lxml import etree
from pptx import Presentation
from pptx.dml.color import RGBColor
from pptx.enum.shapes import MSO_SHAPE, PP_PLACEHOLDER
from pptx.enum.text import MSO_ANCHOR
from pptx.opc.constants import RELATIONSHIP_TYPE as RT
from pptx.oxml.ns import qn
from pptx.util import Pt

from lib import E, arc_pts, circle_pts, dot, fill_tf, nostyle, set_fill, set_line, stroke, tb
from lib_portal import (ON, arrow, big_magnifier, big_person, brackets, card, img_ph, label, pictogram,  # noqa: F401
                        pill, ring, shadow, tile)
from content import C1, C2, GLANCE, Sug

OUT = sys.argv[1] if len(sys.argv) > 1 else "out/portal_raw.pptx"
SRC = "src/source.pptx"
A_NS = "http://schemas.openxmlformats.org/drawingml/2006/main"
P_NS = "http://schemas.openxmlformats.org/presentationml/2006/main"
R_NS = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
TOTAL = 22

src = Presentation(SRC)
NOTES = [s.notes_slide.notes_text_frame.text if s.has_notes_slide else "" for s in src.slides]

prs = Presentation()
prs.slide_width = E(10)
prs.slide_height = E(5.625)
master = prs.slide_master

# ------------------------------------------------------------------ theme
THEME_COLORS = dict(dk1="1E2226", lt1="F4F5F6", dk2="6B7178", lt2="FFFFFF", accent1="3C4248",
                    accent2="FF8A00", accent3="1A8CFF", accent4="E5484D", accent5="D5D9DD",
                    accent6="3B4148", hlink="1A8CFF", folHlink="3C4248")
tp = master.part.part_related_by(RT.THEME)
troot = etree.fromstring(tp.blob)
troot.set("name", "Test Chamber")
cs = troot.find(f".//{{{A_NS}}}clrScheme")
cs.set("name", "Test Chamber")
for child in cs:
    tag = etree.QName(child).localname
    for c in list(child):
        child.remove(c)
    etree.SubElement(child, f"{{{A_NS}}}srgbClr").set("val", THEME_COLORS[tag])
fsch = troot.find(f".//{{{A_NS}}}fontScheme")
fsch.set("name", "Test Chamber")
fsch.find(f"{{{A_NS}}}majorFont/{{{A_NS}}}latin").set("typeface", "Oswald")
fsch.find(f"{{{A_NS}}}minorFont/{{{A_NS}}}latin").set("typeface", "Roboto")
tp._blob = etree.tostring(troot, xml_declaration=True, encoding="UTF-8", standalone=True)

# ------------------------------------------------------------------ layouts
KEEP = {"Title Slide", "Title Only", "Blank"}
for lay in list(prs.slide_layouts):
    if lay.name not in KEEP:
        prs.slide_layouts.remove(lay)
L_TITLE = prs.slide_layouts.get_by_name("Title Slide")
L_ONLY = prs.slide_layouts.get_by_name("Title Only")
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
    old.addprevious(etree.fromstring(f'<a:lstStyle xmlns:a="{A_NS}">{xml}</a:lstStyle>'))
    txBody.remove(old)


def set_bg(part_owner, image):
    _, rId = part_owner.part.get_or_add_image_part(image)
    cSld = part_owner._element.find(qn("p:cSld"))
    old = cSld.find(qn("p:bg"))
    if old is not None:
        cSld.remove(old)
    cSld.insert(0, etree.fromstring(
        f'<p:bg xmlns:p="{P_NS}" xmlns:a="{A_NS}" xmlns:r="{R_NS}"><p:bgPr><a:blipFill dpi="0" rotWithShape="1">'
        f'<a:blip r:embed="{rId}"/><a:srcRect/><a:stretch><a:fillRect/></a:stretch></a:blipFill>'
        '<a:effectLst/></p:bgPr></p:bg>'))


for ph in master.placeholders:
    t = ph.placeholder_format.type
    if t == PP_PLACEHOLDER.TITLE:
        place(ph, 0.5, 0.48, 7.3, 0.62, "b")
    elif t == PP_PLACEHOLDER.BODY:
        place(ph, 0.5, 1.35, 9.0, 3.85, "t")
for ph in L_ONLY.placeholders:
    place(ph, 0.5, 0.48, 7.3, 0.62, "b")
for ph in L_TITLE.placeholders:
    if ph.placeholder_format.type == PP_PLACEHOLDER.CENTER_TITLE:
        place(ph, 0.6, 0.95, 5.4, 2.35, "b")
        set_lststyle(ph, '<a:lvl1pPr algn="l"><a:lnSpc><a:spcPct val="88000"/></a:lnSpc>'
                         '<a:defRPr sz="5400"><a:solidFill><a:schemeClr val="bg1"/></a:solidFill></a:defRPr>'
                         '</a:lvl1pPr>')
    else:
        place(ph, 0.6, 3.55, 5.2, 1.35, "t")
        set_lststyle(ph, '<a:lvl1pPr marL="0" indent="0" algn="l"><a:spcBef><a:spcPts val="0"/></a:spcBef>'
                         '<a:spcAft><a:spcPts val="300"/></a:spcAft><a:buNone/>'
                         '<a:defRPr sz="1300"><a:solidFill><a:schemeClr val="bg1"/></a:solidFill>'
                         '<a:latin typeface="+mn-lt"/></a:defRPr></a:lvl1pPr>')

txStyles = master._element.find(qn("p:txStyles"))
ts = txStyles.find(qn("p:titleStyle"))
ts.addprevious(etree.fromstring(
    f'<p:titleStyle xmlns:p="{P_NS}" xmlns:a="{A_NS}"><a:lvl1pPr algn="l" defTabSz="914400" rtl="0" '
    'eaLnBrk="1" latinLnBrk="0" hangingPunct="1"><a:lnSpc><a:spcPct val="90000"/></a:lnSpc>'
    '<a:spcBef><a:spcPct val="0"/></a:spcBef><a:buNone/><a:defRPr sz="2600" b="1" kern="0" cap="all" '
    'spc="40"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mj-lt"/>'
    '<a:ea typeface="+mj-ea"/><a:cs typeface="+mj-cs"/></a:defRPr></a:lvl1pPr></p:titleStyle>'))
txStyles.remove(ts)
set_bg(master, "assets/bg_light.jpg")
set_bg(L_TITLE, "assets/bg_dark.jpg")

# ------------------------------------------------------------------ slide helpers
GAME = {1: "amber", 2: "cyan", 0: "peri"}
ICONS = {1: ["scale", "weight", "fit", "rotate"], 2: ["clone", "swap", "plate", "exit"],
         0: ["team", "check", "gear", "exit"]}
SUG_RUN = {"font": "head", "size": 7.5, "bold": True, "italic": False, "color": "muted", "spacing": 1}


def V(v, style=None):
    """Runs for a content value; suggestions get a visible 'SUGGESTED' tag (Find & Replace friendly)."""
    runs = [(str(v), dict(style or {}))]
    if isinstance(v, Sug):
        runs.append(("  SUGGESTED", dict(SUG_RUN)))
    return runs


def labv(k, v):
    return [(k, {"bold": True, "color": "text"})] + V(v, {"color": "soft"})


def lab(k, v, kc, vc):
    return [(k, {"bold": True, "color": kc}), (v, {"color": vc})]


def sug_tag(S, x, y, name="Suggested tag"):
    return pill(S, x, y, 0.98, 0.2, "SUGGESTED", "muted", size=7.5, name=name, radius=0.5, spacing=0.8)


def new_slide(layout, idx):
    s = prs.slides.add_slide(layout)
    s.notes_slide.notes_text_frame.text = NOTES[idx - 1]
    return s


def sign(slide, idx, game, dark=False, tiles=True):
    """Test-chamber sign: slide number, progress bar and the game's pictograms."""
    S = slide.shapes
    acc = GAME[game]
    tb(S, 7.9, 0.16, 1.6, 0.66, [{"runs": [(f"{idx:02d}", {"size": 30, "bold": True,
                                                            "color": "bg" if dark else "text"}),
                                           (f"/{TOTAL}", {"size": 12, "color": "line" if dark else "muted"})],
                                  "align": "r"}], font="head", anchor="b", name="!!Chamber number")
    tr = nostyle(S.add_shape(MSO_SHAPE.RECTANGLE, E(8.14), E(0.86), E(1.36), E(0.045)))
    set_fill(tr, "line" if not dark else "soft")
    set_line(tr, None)
    tr.name = "!!Progress track"
    pr = nostyle(S.add_shape(MSO_SHAPE.RECTANGLE, E(8.14), E(0.86), E(1.36 * idx / TOTAL), E(0.045)))
    set_fill(pr, acc)
    set_line(pr, None)
    pr.name = "!!Progress"
    if tiles:
        for k, kind in enumerate(ICONS[game]):
            t = tile(S, kind, 8.14 + k * 0.355, 0.97, 0.29, fg="text", bg="panel",
                     border="line" if not dark else "panel")
            t.name = f"!!Tile {k}"
            S[len(S) - 1].name = f"!!Picto {k}"


def owner_tag(slide, text, game):
    acc = GAME[game]
    pictogram(slide.shapes, ICONS[game][0], 0.5, 0.22, 0.24, color=acc).name = "!!Owner icon"
    tb(slide.shapes, 0.84, 0.23, 5.5, 0.22, text, font="head", size=9.5, bold=True, color="soft", spacing=1.8,
       anchor="m", name="!!Owner tag")


def content_slide(idx, title, tag=None, game=0):
    s = new_slide(L_ONLY, idx)
    s.shapes.title.text = title
    if tag:
        owner_tag(s, tag, game)
    sign(s, idx, game)
    return s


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
    SC = {"amber": "accent2", "cyan": "accent3", "peri": "accent1", "panel": "bg2"}
    for i, row in enumerate(rows):
        for j, val in enumerate(row):
            hc = (header_colors or {}).get(j, accent)
            cell = tbl.cell(i, j)
            tcPr = cell._tc.get_or_add_tcPr()
            for c in list(tcPr):
                tcPr.remove(c)
            for side in ("lnL", "lnR", "lnT", "lnB"):
                ln = etree.SubElement(tcPr, qn(f"a:{side}"))
                if side == "lnB" and i > 0:
                    ln.set("w", str(Pt(0.75)))
                    sf = etree.SubElement(ln, qn("a:solidFill"))
                    etree.SubElement(sf, qn("a:schemeClr")).set("val", "accent5")
                else:
                    ln.set("w", "0")
                    etree.SubElement(ln, qn("a:noFill"))
            sf = etree.SubElement(tcPr, qn("a:solidFill"))
            sc = etree.SubElement(sf, qn("a:schemeClr"))
            sc.set("val", SC[hc] if i == 0 else "bg2")
            if i > 0:
                etree.SubElement(sc, qn("a:alpha")).set("val", "92000")
            cell.margin_left = cell.margin_right = E(0.12)
            cell.margin_top = cell.margin_bottom = E(0.03)
            cell.vertical_anchor = MSO_ANCHOR.MIDDLE
            tf = cell.text_frame
            tf.word_wrap = True
            if i == 0:
                fill_tf(tf, [V(val)], font="head", size=header_font, bold=True, color=ON[hc], spacing=1)
            elif j == 0 and first_col_head:
                fill_tf(tf, [V(val)], font="head", size=12, bold=False, color="text", spacing=0.5)
            else:
                fill_tf(tf, [V(val)], font="body", size=body_size, color="soft" if j else "text", bold=(j == 0))
    return gf


def sign_panel(S, x, y, w, h, idx, rows, extra=None):
    """Big white chamber sign for the dark title slides."""
    p = nostyle(S.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, E(x), E(y), E(w), E(h)))
    p.adjustments[0] = 0.04
    set_fill(p, "panel")
    set_line(p, None)
    shadow(p, alpha=0.4, blur=14, dist=3)
    p.name = "Chamber sign"
    tb(S, x + 0.28, y + 0.12, w - 0.5, 1.15, [[(f"{idx:02d}", {"size": 72, "bold": True, "color": "text"}),
                                               (f"/{TOTAL}", {"size": 18, "color": "muted"})]],
       font="head", anchor="b", name="Chamber number")
    tr = nostyle(S.add_shape(MSO_SHAPE.RECTANGLE, E(x + 0.3), E(y + 1.38), E(w - 0.6), E(0.07)))
    set_fill(tr, "line")
    set_line(tr, None)
    tr.name = "Progress track"
    pr = nostyle(S.add_shape(MSO_SHAPE.RECTANGLE, E(x + 0.3), E(y + 1.38), E((w - 0.6) * idx / TOTAL), E(0.07)))
    set_fill(pr, "text")
    set_line(pr, None)
    pr.name = "Progress"
    ts_ = (w - 0.6 - 0.3) / 4
    for r, (kinds, acc) in enumerate(rows):
        for k, kind in enumerate(kinds):
            t = tile(S, kind, x + 0.3 + k * (ts_ + 0.1), y + 1.65 + r * (ts_ + 0.12), ts_, fg="text", bg="panel",
                     border=acc)
            t.line.width = Pt(1.75)
    if extra:
        extra(x, y, w, h)
    return p


# ================================================================== SLIDES
# ---- 1 Title
s = new_slide(L_TITLE, 1)
s.shapes.title.text = "TEAM 4 GAME PITCH"
fill_tf(s.placeholders[1].text_frame, [
    lab("Game #1: ", "[Game 1 title]", "amber", "bg"),
    lab("Game #2: ", "[Game 2 title]", "cyan", "bg"),
    lab("Presented by: ", "Adil, Ben, Tong, Thanh", "line", "bg"),
], size=14)
S = s.shapes


def two_rings(x, y, w, h):
    ring(S, x + w * 0.33, y + h - 0.55, 0.26, 0.36, "amber", w=3.0, name="Portal ring: Game 1")
    ring(S, x + w * 0.67, y + h - 0.55, 0.26, 0.36, "cyan", w=3.0, name="Portal ring: Game 2")


sign_panel(S, 6.35, 0.55, 3.0, 4.5, 1, [(ICONS[1], "amber"), (ICONS[2], "cyan")], extra=two_rings)

# ---- 2 Meet the team
s = content_slide(2, "Meet the Team", game=0)
S = s.shapes
cards = [("Game Design", "Ben & Adil", ["Gameplay", "Level design", "Mechanic design", "Puzzle design", "Polish"], "puzzle"),
         ("3D Art", "Tong", ["Modeling", "Environment", "Animation", "Texturing"], "cube"),
         ("Production", "Thanh", ["Planning", "Leadership", "Working rules", "Management"], "gear")]
for i, (role, who, items, ic) in enumerate(cards):
    x = 0.5 + i * 3.05
    card(S, x, 1.35, 2.9, 2.5, "peri")
    tb(S, x + 0.22, 1.5, 2.6, 0.45, [[(role, {"font": "head", "size": 16, "bold": True}),
                                      (" · ", {"color": "muted"}),
                                      (who, {"font": "body", "size": 13, "color": "soft"})]], name="Card heading")
    tile(S, ic, x + 2.18, 3.07, 0.52, fg="text", bg="panel", border="line")
    tb(S, x + 0.22, 2.05, 2.0, 1.7, [{"runs": [(t, {})], "bullet": "peri", "after": 3} for t in items],
       size=12.5, color="soft", name="Card list")
card(S, 0.5, 4.0, 9.0, 1.2, "peri")
label(S, 0.72, 4.12, 5.0, "EVERY CONCEPT WE PITCH", "peri")
for i, t in enumerate(["One clear objective", "Mechanics & puzzles first", "A 3D world we can build",
                       "No story or sound needed", "Fits our 11 weeks"]):
    pill(S, 0.72 + i * 1.73, 4.5, 1.63, 0.48, [("✓  ", {"font": "body", "bold": True}),
                                               (t, {"font": "body", "bold": False})],
         "peri", filled=False, size=10, spacing=0, name="Checklist item", radius=0.15)


# ---- game title slides
def game_title(idx, game, title, num, c):
    acc = GAME[game]
    s = new_slide(L_TITLE, idx)
    S = s.shapes
    t = s.shapes.title
    place(t, 0.6, 1.4, 4.9, 1.1, "t")
    t.text = title
    t.text_frame.paragraphs[0].runs[0].font.size = Pt(44)
    pictogram(S, ICONS[game][0], 0.6, 1.0, 0.3, color=acc)
    tb(S, 1.02, 1.0, 3.0, 0.3, num, font="head", size=13, bold=True, color=acc, spacing=4, anchor="m",
       name="Game number")
    body = s.placeholders[1]
    place(body, 0.6, 2.55, 4.85, 2.0, "t")
    insp = c["inspired"][0] + " meets " + c["inspired"][1]
    fill_tf(body.text_frame, [
        {"runs": lab("Pitch: ", c["pitch"], acc, "bg"), "after": 6},
        {"runs": lab("Objective: ", c["objective"], acc, "bg"), "after": 6},
        {"runs": lab("Inspired by: ", insp, acc, "bg"), "after": 6},
        {"runs": lab("Genre · Platform · Engine: ", c["genre"], acc, "bg")},
    ], size=12.5)
    sign(s, idx, game, dark=True, tiles=False)
    for k, kind in enumerate(ICONS[game]):
        tile(S, kind, 0.6 + k * 0.5, 4.75, 0.38, fg="text", bg="panel", border="panel")
    return s


# ---- 3 Game 1 title
s = game_title(3, 1, "[Game 1 Title]", "GAME 01", C1)
S = s.shapes
# ring hugs the magnifier: the glass spans ~0.61*s from its visual centre (lens edge to handle cap)
MS = 2.3
MR = 0.61 * MS + 0.12
big_magnifier(S, 7.2 - 0.011 * MS, 2.85 - 0.011 * MS, MS, color="bg", accent="amber")
ring(S, 7.2, 2.85, MR, MR, "amber", w=4.5, name="Portal ring: Game 1")
for k, (lab_, yy) in enumerate((("3×", 2.85 - MR), ("1×", 2.85), ("0.25×", 2.85 + MR))):
    stroke(S, [(8.92, yy), (9.1, yy)], color="line", w=1.25, name="Scale tick")
    tb(S, 9.14, yy - 0.12, 0.6, 0.24, lab_, font="head", size=10, bold=True, color="amber" if k != 1 else "line",
       anchor="m", name="Scale label")
stroke(S, [(9.01, 2.85 - MR), (9.01, 2.85 + MR)], color="line", w=1.0, alpha=0.6, dash="dash", name="Scale range")

# ---- shared content slide builders


def concept(idx, game, tag, c):
    acc = GAME[game]
    s = content_slide(idx, "Core Concept & Experience", tag, game)
    S = s.shapes
    card(S, 0.5, 1.35, 4.35, 2.3, acc)
    label(S, 0.72, 1.48, 3.9, "CORE MECHANIC", acc)
    tb(S, 0.72, 1.76, 3.95, 0.5, [V(c["core"])], size=12.5, color="text", name="Core mechanic")
    tb(S, 0.72, 2.36, 3.95, 1.22, [{"runs": labv("Creates challenge by: ", c["challenge"]), "after": 4},
                                  {"runs": labv("Creates discovery by: ", c["discovery"]), "after": 4},
                                  {"runs": labv("Works without story because: ", c["nostory"])}], size=10.5)
    card(S, 5.05, 1.35, 4.45, 2.3, acc)
    label(S, 5.27, 1.48, 2.6, "PLAYER EXPERIENCE", acc)
    if c["feelings_sug"]:
        sug_tag(S, 7.25, 1.49)
    for k, f in enumerate(c["feelings"]):
        pill(S, 5.27 + (k % 2) * 2.08, 1.8 + (k // 2) * 0.5, 1.95, 0.4, f, acc, filled=False, size=12.5,
             font="head", bold=True, spacing=1, line_w=1.5, name="Feeling")
    tb(S, 5.27, 2.82, 4.05, 0.75, [V(c["moment"])], size=11, italic=True, color="soft", name="Experience note")
    gr = pill(S, 0.5, 3.85, 9.0, 0.62, [("Golden rule:  ", {"font": "head", "size": 15, "bold": True,
                                                              "color": "text", "spacing": 1})] +
              V(c["golden"], {"font": "body", "size": 13, "color": "text", "spacing": 0, "bold": False}),
              acc, filled=False, line_w=2.0, name="Golden rule", radius=0.12)
    set_fill(gr, acc, 0.12)
    pictogram(S, ICONS[game][0], 0.72, 4.02, 0.28, color=acc)
    pictogram(S, ICONS[game][1], 9.0, 4.02, 0.28, color=acc)
    tb(S, 0.5, 4.66, 9.0, 0.3, [{"runs": [("Pitch line for this slide: ", {"bold": True, "color": "soft"})] +
                                         V(c["pitchline"], {"color": "text"}), "align": "c"}],
       size=11.5, name="Pitch line")


def gameplay(idx, game, tag, c):
    acc = GAME[game]
    s = content_slide(idx, "Gameplay & Mechanics", tag, game)
    S = s.shapes
    card(S, 0.5, 1.35, 9.0, 1.5, acc)
    label(S, 0.72, 1.47, 4.0, "GAMEPLAY LOOP", acc)
    xs = [0.5 + 9.0 * (i + 0.5) / 6 for i in range(6)]
    yc = 2.0
    for i, (x, t) in enumerate(zip(xs, c["loop"])):
        r = 0.14 + 0.024 * i if game == 1 else 0.19
        if game == 2:
            stroke(S, circle_pts(x + 0.07, yc - 0.05, r, hand=False), color="cyan", w=1.25, alpha=0.55,
                   dash="dash", name="Badge clone")
        stroke(S, circle_pts(x, yc, r, hand=False), color=acc, w=2.75, fill="panel", name="Badge ring")
        tb(S, x - 0.3, yc - 0.17, 0.6, 0.34, [{"runs": [(str(i + 1), {})], "align": "c"}], font="head",
           size=(11 + i * 1.2) if game == 1 else 13, bold=True, color="text", anchor="m", name="Badge number")
        tb(S, x - 0.72, 2.36, 1.44, 0.42, [{"runs": V(t), "align": "c"}], size=11, bold=True, color="text",
           name="Loop step")
        if i < 5:
            r2 = 0.14 + 0.024 * (i + 1) if game == 1 else 0.19
            arrow(S, x + r + 0.1, yc, xs[i + 1] - r2 - 0.1, yc, color=acc, w=2.0, dash="dot", name="Indicator line")
    card(S, 0.5, 3.0, 6.0, 2.2, acc)
    label(S, 0.72, 3.12, 4.0, "CORE MECHANICS", acc)
    for k, (name, what) in enumerate(c["mechs"]):
        x = 0.72 + (k % 2) * 2.9
        y = 3.5 + (k // 2) * 0.86
        stroke(S, circle_pts(x + 0.14, y + 0.14, 0.14, hand=False), color=None, closed=True, fill=acc, name="Badge")
        tb(S, x, y, 0.28, 0.28, [{"runs": [(str(k + 1), {})], "align": "c"}], font="head", size=10, bold=True,
           color=ON[acc], anchor="m", name="Badge number")
        tb(S, x + 0.38, y - 0.02, 2.4, 0.3, [V(name)], font="head", size=14, bold=True, color="text", name="Mechanic")
        tb(S, x + 0.38, y + 0.29, 2.4, 0.45, [V(what)], size=10.5, color="soft", name="Mechanic detail")
    card(S, 6.7, 3.0, 2.8, 2.2, acc)
    pill(S, 6.92, 3.13, 0.75, 0.26, "WIN", acc, size=9.5)
    tb(S, 6.92, 3.45, 2.45, 0.68, [{"runs": V(t), "bullet": "text", "after": 2} for t in c["win"]],
       size=10.5, color="soft", name="Win")
    pill(S, 6.92, 4.17, 0.75, 0.26, "FAIL", "coral", size=9.5)
    tb(S, 6.92, 4.49, 2.45, 0.68, [{"runs": V(t), "bullet": "coral", "after": 2} for t in c["fail"]],
       size=10.5, color="soft", name="Fail")


def level(idx, game, tag, c):
    acc = GAME[game]
    s = content_slide(idx, "Level & Puzzle Design", tag, game)
    S = s.shapes
    img_ph(S, 0.5, 1.4, 4.3, 2.0, "Level map / blockout", acc)
    pill(S, 0.65, 1.53, 0.8, 0.26, "LEVEL", acc, size=9.5)
    card(S, 0.5, 3.58, 4.3, 1.62, acc)
    tb(S, 0.72, 3.7, 3.85, 1.45, [{"runs": labv(k, v), "after": 3} for k, v in c["level"]], size=10.5)
    img_ph(S, 5.0, 1.4, 4.5, 2.0, "Puzzle mockup", acc)
    pill(S, 5.15, 1.53, 0.9, 0.26, "PUZZLE", acc, size=9.5)
    card(S, 5.0, 3.58, 4.5, 1.62, acc)
    tb(S, 5.22, 3.7, 4.05, 1.45, [{"runs": labv(k, v), "after": 3} for k, v in c["puzzle"]], size=10.5)


def mockup(idx, game, tag, c):
    acc = GAME[game]
    s = content_slide(idx, "In-Game Mockup & Polish", tag, game)
    S = s.shapes
    img_ph(S, 0.5, 1.4, 5.85, 3.8, "In-game mockup with HUD", acc, cap_size=14)
    card(S, 6.6, 1.35, 2.9, 1.6, acc)
    label(S, 6.82, 1.46, 2.4, "HUD & UI", acc)
    tb(S, 6.82, 1.76, 2.5, 1.15, [{"runs": [(t, {})], "bullet": "text", "after": 1} for t in
                                  ["Objective tracker", "Interaction prompts", "Inventory", "Menus & pause"]],
       size=11, color="soft")
    card(S, 6.6, 3.08, 2.9, 2.12, acc)
    label(S, 6.82, 3.19, 2.4, "GAME FEEL & POLISH", acc)
    tb(S, 6.82, 3.48, 2.6, 1.68, [{"runs": labv(k, v), "bullet": "text", "after": 4} for k, v in c["polish"]],
       size=10.5)


def ref_img(S, path, x, y, w, h, caption, credit, acc):
    pic = S.add_picture(path, E(x), E(y), E(w), E(h))
    iw, ih = pic.image.size
    img_ar, box_ar = iw / ih, w / h
    if box_ar > img_ar:
        cut = 1 - img_ar / box_ar
        pic.crop_top, pic.crop_bottom = cut * 0.35, cut * 0.65
    else:
        cut = (1 - box_ar / img_ar) / 2
        pic.crop_left = pic.crop_right = cut
    pic.name = "Reference image: " + caption
    set_line(pic, "line", 0.75)
    brackets(S, x, y, w, h, acc)
    pill(S, x + 0.1, y + 0.1, 1.8 if len(caption) > 16 else 1.3, 0.24, caption.upper(), acc, size=8,
         name="Reference tag")
    cr = tb(S, x + w - 1.3, y + h - 0.25, 1.22, 0.19, [{"runs": [("Ref: " + credit, {})], "align": "r"}],
            font="body", size=8, color="bg", anchor="m", name="Image credit")
    set_fill(cr, "text", 0.45)
    cr.text_frame.margin_right = E(0.05)
    return pic


def art(idx, game, tag, c):
    acc = GAME[game]
    s = content_slide(idx, "Art Direction & Environment", tag, game)
    S = s.shapes
    img_ph(S, 0.5, 1.4, 5.3, 2.5, "Environment concept", acc, cap_size=14)
    card(S, 0.5, 4.08, 5.3, 1.12, acc)
    tb(S, 0.72, 4.18, 4.85, 0.98, [{"runs": labv(k, v), "after": 3} for k, v in c["art"]], size=11)
    ref_img(S, c["refs"][0][0], 6.05, 1.4, 3.45, 1.12, "Style reference", c["refs"][0][1], acc)
    ref_img(S, c["refs"][1][0], 6.05, 2.78, 3.45, 1.12, "Environment reference", c["refs"][1][1], acc)
    card(S, 6.0, 4.08, 3.5, 1.12, acc)
    label(S, 6.22, 4.18, 1.3, "PALETTE", acc)
    sug_tag(S, 7.4, 4.19)
    for k, hexc in enumerate(c["palette"]):
        sw = nostyle(S.add_shape(MSO_SHAPE.OVAL, E(6.22 + k * 0.62), E(4.5), E(0.5), E(0.5)))
        sw.fill.solid()
        sw.fill.fore_color.rgb = RGBColor.from_string(hexc)
        set_line(sw, "line", 1.0)
        sw.name = "Palette swatch #" + hexc


def pipeline(idx, game, tag, c):
    acc = GAME[game]
    s = content_slide(idx, "3D Asset Pipeline", tag, game)
    S = s.shapes
    cols = [("MODEL", "Maya", "Model turntable"), ("TEXTURE", "Substance Painter", "Material sheet"),
            ("ANIMATE", "Maya", "Animation clip"), ("IN ENGINE", "Unity", "In-engine shot")]
    for i, ((tg, tool, cap), items) in enumerate(zip(cols, c["pipe"])):
        x = 0.5 + i * 2.3
        card(S, x, 1.35, 2.05, 3.85, acc)
        pill(S, x + 0.17, 1.5, 1.1, 0.26, tg, acc, size=9.5)
        tb(S, x + 0.17, 1.84, 1.8, 0.3, tool, font="head", size=14, bold=True, color="text", name="Tool")
        img_ph(S, x + 0.2, 2.25, 1.65, 1.5, cap, acc, cap_size=11)
        tb(S, x + 0.17, 3.9, 1.8, 1.25, [{"runs": V(t), "bullet": "text", "after": 3} for t in items],
           size=10.5, color="soft", name="Pipeline notes")
        if i < 3:
            arrow(S, x + 2.08, 3.0, x + 2.27, 3.0, color=acc, w=2.0, name="Pipeline arrow")


def scope(idx, game, tag, c):
    acc = GAME[game]
    s = content_slide(idx, "Scope & Risks", tag, game)
    S = s.shapes
    groups = [("MUST HAVE", c["must"]), ("SHOULD HAVE", c["should"]), ("COULD HAVE", c["could"])]
    for i, (tg, items) in enumerate(groups):
        x = 0.5 + i * 3.05
        card(S, x, 1.35, 2.9, 1.78, acc)
        if i == 0:
            pill(S, x + 0.2, 1.48, 1.3, 0.27, tg, acc, size=9.5)
        else:
            pill(S, x + 0.2, 1.48, 1.3, 0.27, tg, acc if i == 1 else "muted", filled=False, size=9.5,
                 line_w=1.5)
        tb(S, x + 0.2, 1.84, 2.6, 1.25, [{"runs": V(t), "bullet": "text", "after": 1} for t in items],
           size=10.5, color="soft", name="Scope list")
    rows = [["Risk", "Why", "Solution"]] + [list(r) for r in c["risks"]]
    table(s, 0.5, 3.3, [3.4, 2.8, 2.8], [0.38, 0.5, 0.5, 0.5], rows, acc, body_size=10.5, name="Risk table")
    if c["risks_sug"]:
        sug_tag(S, 8.42, 3.39)


TAGS1 = {4: "GAME 1 · CONCEPT", 5: "GAME 1 · GAME DESIGN · BEN & ADIL", 6: "GAME 1 · GAME DESIGN · BEN & ADIL",
         7: "GAME 1 · GAME DESIGN · BEN & ADIL", 8: "GAME 1 · 3D ART · TONG", 9: "GAME 1 · 3D ART · TONG",
         10: "GAME 1 · PRODUCTION · THANH"}
SECTION_FNS = [concept, gameplay, level, mockup, art, pipeline, scope]
for k, fn in enumerate(SECTION_FNS):
    fn(4 + k, 1, TAGS1[4 + k], C1)

# ---- 11 Game 2 title
s = game_title(11, 2, "[Game 2 Title]", "GAME 02", C2)
S = s.shapes
# only the front figure gets a portal ring; the echo copies trail behind it
PH = 2.55
RCX, RCY = 6.85, 2.85
RX, RY = 0.21 * PH + 0.42, PH / 2 + 0.44
for k, a in ((2, 0.22), (1, 0.45)):
    big_person(S, RCX + 0.42 * k, RCY - PH / 2, PH, color="cyan", alpha=a, name=f"Key icon echo {k}")
big_person(S, RCX, RCY - PH / 2, PH, color="bg", name="Key icon: person")
ring(S, RCX, RCY, RX, RY, "cyan", w=4.5, name="Portal ring: Game 2")
pill(S, RCX - 0.5, RCY + RY + 0.2, 1.0, 0.24, "ORIGINAL", "cyan", size=8.5)
cl = pill(S, RCX + 0.84 - 0.25, RCY + RY + 0.2, 1.0, 0.24, "CLONE ×2", "cyan", filled=False, size=8.5,
          text_color="bg", radius=0.5)
set_fill(cl, None)
for k, fn in enumerate(SECTION_FNS):
    fn(12 + k, 2, TAGS1[4 + k].replace("GAME 1", "GAME 2"), C2)

# ---- 19 Two games at a glance
s = content_slide(19, "Two Games at a Glance", game=0)
S = s.shapes
rows = [["", "[Game 1 title]", "[Game 2 title]"]] + GLANCE
table(s, 0.5, 1.4, [2.5, 3.25, 3.25], [0.55] + [0.5] * 6, rows, "peri", header_font=14, body_size=11.5,
      first_col_head=True, header_colors={1: "amber", 2: "cyan"})
pictogram(S, "scale", 3.12, 1.53, 0.28, color="text")
pictogram(S, "clone", 6.37, 1.53, 0.28, color="bg")
tbl = [sh for sh in S if sh.has_table][0].table
for j in (1, 2):
    tbl.cell(0, j).margin_left = E(0.52)

# ---- 20 Plan & Roadmap
s = content_slide(20, "Plan & Roadmap", "PRODUCTION · THANH · PLANNING", 0)
S = s.shapes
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
arrow(S, 0.5, ly, 9.45, ly, color="peri", w=2.25, dash="dot", name="Timeline")
for i, (ph, wk, head, items) in enumerate(phases):
    x = 0.5 + i * 2.28
    tb(S, x, 1.35, 2.15, 0.42, ph, font="head", size=22, bold=True, color="text", spacing=1.5, name="Phase")
    tb(S, x, 1.78, 2.15, 0.28, wk, font="body", size=10.5, color="muted", bold=True, name="Phase dates")
    if i < 3:
        stroke(S, circle_pts(x + 0.12, ly, 0.11, hand=False), color="peri", w=2.0, fill="panel", name="Milestone")
        dot(S, x + 0.12, ly, 0.05, color="amber" if i % 2 == 0 else "cyan")
    else:
        tile(S, "check", x - 0.04, ly - 0.16, 0.32, fg="text", bg="panel", border="text")
    tb(S, x, 2.7, 2.15, 0.3, head, font="head", size=12.5, bold=True, color="text", spacing=1, name="Phase goal")
    tb(S, x, 3.08, 2.12, 2.1, [{"runs": [(t, {})], "bullet": "text", "after": 6} for t in items], size=12,
       color="soft", name="Phase tasks")
pill(S, 4.05, 2.1, 1.3, 0.22, "FEATURE FREEZE", "peri", size=8, name="Milestone tag")

# ---- 21 How we run the team
s = content_slide(21, "How We Run the Team", "PRODUCTION · THANH", 0)
S = s.shapes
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
    tb(S, x + 0.2, 2.05, 2.55, 3.05, [{"runs": [(t, {})], "bullet": "text", "after": 12} for t in items],
       size=14, color="soft")

# ---- 22 Thank you
s = new_slide(L_TITLE, 22)
s.shapes.title.text = "THANK YOU"
place(s.shapes.title, 0.6, 1.0, 5.4, 2.0, "b")
s.shapes.title.text_frame.paragraphs[0].runs[0].font.size = Pt(66)
sub = s.placeholders[1]
place(sub, 0.6, 3.2, 5.2, 1.2, "t")
fill_tf(sub.text_frame, [[("Questions & feedback", {"font": "head", "size": 20, "bold": True, "color": "amber"})],
                         [("Team 4: Adil · Ben · Tong · Thanh", {"size": 14, "color": "bg"})]])
S = s.shapes


def done_tile(x, y, w, h):
    tile(S, "check", x + w / 2 - 0.75, y + 1.75, 1.5, fg="text", bg="panel", border="text")
    two_rings(x, y, w, h)


sign_panel(S, 6.35, 0.55, 3.0, 4.5, 22, [], extra=done_tile)

# ------------------------------------------------------------------ sections
SECTIONS = [("Intro", 1, 2), ("Game 1 · Magnify", 3, 10), ("Game 2 · Cloning", 11, 18), ("Team and Plan", 19, 22)]
ids = [sid.id for sid in prs.slides._sldIdLst]
P14 = "http://schemas.microsoft.com/office/powerpoint/2010/main"
ext_xml = (f'<p:extLst xmlns:p="{P_NS}"><p:ext uri="{{521415D9-36F7-43E2-AB2F-B90AF26B5E84}}">'
           f'<p14:sectionLst xmlns:p14="{P14}">')
for name, a, b in SECTIONS:
    ext_xml += f'<p14:section name="{name}" id="{{{str(uuid.uuid4()).upper()}}}"><p14:sldIdLst>'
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
