"""Drawing helpers for the 'Lab Notebook at Night' deck.

Everything is native PowerPoint geometry: freeform strokes with a little
smooth wobble for the hand-drawn look, crisp strokes for HUD details.
Colours are theme (scheme) colours so the deck can be recoloured from the theme.
"""
import math
import random

from lxml import etree
from pptx.dml.color import RGBColor  # noqa: F401  (handy when debugging)
from pptx.enum.dml import MSO_LINE, MSO_THEME_COLOR
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR, MSO_AUTO_SIZE, PP_ALIGN
from pptx.oxml.ns import qn
from pptx.util import Pt

EMU = 914400
R = random.Random(2026)


def E(v):
    return int(round(v * EMU))


# ---------------------------------------------------------------- colours / fonts
THEME = {
    "text": MSO_THEME_COLOR.TEXT_1,         # dk1  chalk white
    "bg": MSO_THEME_COLOR.BACKGROUND_1,     # lt1  ink black
    "muted": MSO_THEME_COLOR.TEXT_2,        # dk2  grey
    "panel": MSO_THEME_COLOR.BACKGROUND_2,  # lt2  card fill
    "peri": MSO_THEME_COLOR.ACCENT_1,
    "amber": MSO_THEME_COLOR.ACCENT_2,
    "cyan": MSO_THEME_COLOR.ACCENT_3,
    "coral": MSO_THEME_COLOR.ACCENT_4,
    "line": MSO_THEME_COLOR.ACCENT_5,
    "soft": MSO_THEME_COLOR.ACCENT_6,
}
FONTS = {"head": "Oswald", "body": "Roboto", "hand": "Caveat"}


def _add_alpha(parent, alpha):
    if alpha is None:
        return
    clr = parent.find(".//" + qn("a:schemeClr"))
    if clr is None:
        clr = parent.find(".//" + qn("a:srgbClr"))
    a = etree.SubElement(clr, qn("a:alpha"))
    a.set("val", str(int(alpha * 100000)))


def nostyle(shape):
    st = shape._element.find(qn("p:style"))
    if st is not None:
        shape._element.remove(st)
    return shape


def set_fill(shape, color, alpha=None):
    if color is None:
        shape.fill.background()
        return
    shape.fill.solid()
    shape.fill.fore_color.theme_color = THEME[color]
    _add_alpha(shape._element.spPr.find(qn("a:solidFill")), alpha)


def set_line(shape, color, w=1.0, alpha=None, dash=None, arrow=False, cap="rnd"):
    ln = shape.line
    if color is None:
        ln.fill.background()
        return
    ln.width = Pt(w)
    ln.color.theme_color = THEME[color]
    el = shape._element.spPr.find(qn("a:ln"))
    _add_alpha(el.find(qn("a:solidFill")), alpha)
    el.set("cap", cap)
    if dash:
        ln.dash_style = {"dash": MSO_LINE.DASH, "dot": MSO_LINE.ROUND_DOT,
                         "sysdash": MSO_LINE.SQUARE_DOT}.get(dash, MSO_LINE.DASH)
    etree.SubElement(el, qn("a:round"))
    if arrow:
        t = etree.SubElement(el, qn("a:tailEnd"))
        t.set("type", "arrow")
        t.set("w", "med")
        t.set("len", "med")


# ---------------------------------------------------------------- geometry
def noise_fn(amp):
    r = random.Random(R.random())
    comps = [(r.uniform(1.0, 3.2), r.uniform(0, 2 * math.pi), r.uniform(0.5, 1.0)) for _ in range(3)]
    tot = sum(c[2] for c in comps)
    return lambda t: amp * sum(a * math.sin(2 * math.pi * f * t + p) for f, p, a in comps) / tot


def densify(pts, step=0.025):
    out = [pts[0]]
    for (x1, y1), (x2, y2) in zip(pts, pts[1:]):
        n = max(1, int(math.hypot(x2 - x1, y2 - y1) / step))
        for k in range(1, n + 1):
            out.append((x1 + (x2 - x1) * k / n, y1 + (y2 - y1) * k / n))
    return out


def wobble(pts, amp=0.008, step=0.025):
    if amp <= 0 or len(pts) < 2:
        return pts
    d = densify(pts, step)
    L = [0.0]
    for a, b in zip(d, d[1:]):
        L.append(L[-1] + math.hypot(b[0] - a[0], b[1] - a[1]))
    tot = L[-1] or 1.0
    nf = noise_fn(amp)
    out = []
    for i, (x, y) in enumerate(d):
        a = d[max(i - 1, 0)]
        b = d[min(i + 1, len(d) - 1)]
        dx, dy = b[0] - a[0], b[1] - a[1]
        l = math.hypot(dx, dy) or 1.0
        o = nf(L[i] / tot)
        out.append((x - dy / l * o, y + dx / l * o))
    return out


def rot(pts, cx, cy, deg):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    return [(cx + (x - cx) * c - (y - cy) * s, cy + (x - cx) * s + (y - cy) * c) for x, y in pts]


def shift(pts, dx, dy):
    return [(x + dx, y + dy) for x, y in pts]


def arc_pts(cx, cy, rx, ry, a0, a1, n=None):
    n = n or max(8, int(abs(a1 - a0) / 360 * 2 * math.pi * max(rx, ry) / 0.03))
    return [(cx + rx * math.cos(math.radians(a0 + (a1 - a0) * k / n)),
             cy + ry * math.sin(math.radians(a0 + (a1 - a0) * k / n))) for k in range(n + 1)]


def circle_pts(cx, cy, r, ry=None, hand=True, sweep=1.07, amp=0.018, a0=None):
    """Hand circle: slightly over-closed, gently drifting radius. hand=False -> exact closed ring."""
    ry = ry if ry is not None else r
    if not hand:
        return arc_pts(cx, cy, r, ry, 0, 360)
    a0 = R.uniform(0, 360) if a0 is None else a0
    n = max(28, int(2 * math.pi * max(r, ry) / 0.03))
    nf = noise_fn(amp)
    pts = []
    for k in range(int(n * sweep) + 1):
        t = k / n
        a = math.radians(a0 + 360 * t)
        f = (1 + nf(t)) * (1 + 0.03 * (t - 0.5))
        pts.append((cx + r * f * math.cos(a), cy + ry * f * math.sin(a)))
    return pts


def bez(p0, p1, p2, p3=None, n=30):
    out = []
    for k in range(n + 1):
        t = k / n
        if p3 is None:
            x = (1 - t) ** 2 * p0[0] + 2 * (1 - t) * t * p1[0] + t * t * p2[0]
            y = (1 - t) ** 2 * p0[1] + 2 * (1 - t) * t * p1[1] + t * t * p2[1]
        else:
            x = ((1 - t) ** 3 * p0[0] + 3 * (1 - t) ** 2 * t * p1[0] + 3 * (1 - t) * t * t * p2[0] + t ** 3 * p3[0])
            y = ((1 - t) ** 3 * p0[1] + 3 * (1 - t) ** 2 * t * p1[1] + 3 * (1 - t) * t * t * p2[1] + t ** 3 * p3[1])
        out.append((x, y))
    return out


# ---------------------------------------------------------------- primitive shapes
def stroke(shapes, pts, color="text", w=1.25, alpha=None, closed=False, fill=None,
           fill_alpha=None, arrow=False, dash=None, name=None):
    fb = shapes.build_freeform(E(pts[0][0]), E(pts[0][1]), scale=1.0)
    fb.add_line_segments([(E(x), E(y)) for x, y in pts[1:]], close=closed)
    sp = nostyle(fb.convert_to_shape())
    set_fill(sp, fill, fill_alpha)
    set_line(sp, color, w, alpha, dash, arrow)
    if name:
        sp.name = name
    return sp


def hstroke(shapes, pts, amp=0.007, **kw):
    """Hand-drawn stroke."""
    return stroke(shapes, wobble(pts, amp), **kw)


def group(shapes, name):
    g = shapes.add_group_shape()
    g.name = name
    return g


def done(g):
    g.shapes._recalculate_extents()
    return g


def dot(shapes, cx, cy, r, color="text", alpha=None):
    return stroke(shapes, circle_pts(cx, cy, r, hand=False), color=None, closed=True,
                  fill=color, fill_alpha=alpha)


# ---------------------------------------------------------------- text
def _apply_run(r, s):
    f = r.font
    f.name = FONTS[s.get("font", "body")]
    f.size = Pt(s.get("size", 11))
    f.bold = s.get("bold", False)
    f.italic = s.get("italic", False)
    f.color.theme_color = THEME[s.get("color", "text")]
    rPr = r._r.get_or_add_rPr()
    rPr.set("kern", "0")
    if s.get("alpha") is not None:
        _add_alpha(rPr.find(qn("a:solidFill")), s["alpha"])
    if s.get("caps"):
        rPr.set("cap", "all")
    if s.get("spacing"):
        rPr.set("spc", str(int(s["spacing"] * 100)))


ALIGN = {"l": PP_ALIGN.LEFT, "c": PP_ALIGN.CENTER, "r": PP_ALIGN.RIGHT}
ANCHOR = {"t": MSO_ANCHOR.TOP, "m": MSO_ANCHOR.MIDDLE, "b": MSO_ANCHOR.BOTTOM}
RUN_KEYS = {"font", "size", "bold", "italic", "color", "alpha", "caps", "spacing"}


def fill_tf(tf, paras, **base):
    """paras: str | list of (str | list[(text, style)] | dict(runs=..., **para_style))."""
    if isinstance(paras, str):
        paras = [paras]
    first = True
    for p in paras:
        if isinstance(p, str):
            p = {"runs": [(p, {})]}
        elif isinstance(p, list):
            p = {"runs": p}
        para = tf.paragraphs[0] if first else tf.add_paragraph()
        first = False
        ps = dict(base)
        ps.update({k: v for k, v in p.items() if k != "runs"})
        para.alignment = ALIGN[ps.get("align", "l")]
        if ps.get("line"):
            para.line_spacing = ps["line"]
        if ps.get("after") is not None:
            para.space_after = Pt(ps["after"])
        if ps.get("before") is not None:
            para.space_before = Pt(ps["before"])
        if ps.get("bullet"):
            pPr = para._p.get_or_add_pPr()
            ind = ps.get("indent", 0.16)
            pPr.set("marL", str(E(ind)))
            pPr.set("indent", str(-E(ind)))
            bc = etree.SubElement(pPr, qn("a:buClr"))
            sc = etree.SubElement(bc, qn("a:schemeClr"))
            sc.set("val", {"text": "tx1", "muted": "tx2", "peri": "accent1", "amber": "accent2",
                           "cyan": "accent3", "coral": "accent4"}[ps["bullet"]])
            etree.SubElement(pPr, qn("a:buSzPct")).set("val", "100000")
            etree.SubElement(pPr, qn("a:buFont")).set("typeface", "Arial")
            etree.SubElement(pPr, qn("a:buChar")).set("char", ps.get("bullet_char", "›"))
        for text, st in p["runs"]:
            s = {k: v for k, v in ps.items() if k in RUN_KEYS}
            s.update(st)
            r = para.add_run()
            r.text = text
            _apply_run(r, s)
    return tf


def tb(shapes, x, y, w, h, paras, anchor="t", name=None, wrap=True, rot=0, **base):
    box = shapes.add_textbox(E(x), E(y), E(w), E(h))
    tf = box.text_frame
    tf.word_wrap = wrap
    tf.auto_size = MSO_AUTO_SIZE.NONE
    tf.margin_left = tf.margin_right = tf.margin_top = tf.margin_bottom = 0
    tf.vertical_anchor = ANCHOR[anchor]
    fill_tf(tf, paras, **base)
    if name:
        box.name = name
    if rot:
        box.rotation = rot
    return box


def note(shapes, x, y, w, h, text, color="muted", size=16, rot=-3, align="l", name="Sketch note"):
    return tb(shapes, x, y, w, h, [{"runs": [(text, {})], "align": align}], font="hand",
              size=size, color=color, rot=rot, name=name)


# ---------------------------------------------------------------- HUD / layout pieces
def brackets(shapes, x, y, w, h, color, L=0.2, off=0.06, wt=1.5, alpha=None, name="Viewfinder corners"):
    g = group(shapes, name)
    S = g.shapes
    L = min(L, w * 0.25, h * 0.25)
    x0, y0, x1, y1 = x - off, y - off, x + w + off, y + h + off
    for pts in ([(x0, y0 + L), (x0, y0), (x0 + L, y0)], [(x1 - L, y0), (x1, y0), (x1, y0 + L)],
                [(x1, y1 - L), (x1, y1), (x1 - L, y1)], [(x0 + L, y1), (x0, y1), (x0, y1 - L)]):
        stroke(S, pts, color=color, w=wt, alpha=alpha)
    return done(g)


def card(shapes, x, y, w, h, accent, name="Card", fill_alpha=0.82):
    sp = nostyle(shapes.add_shape(MSO_SHAPE.RECTANGLE, E(x), E(y), E(w), E(h)))
    set_fill(sp, "panel", fill_alpha)
    set_line(sp, "line", 0.75)
    sp.name = name
    t = 0.13
    stroke(shapes, [(x, y + t), (x, y), (x + t, y)], color=accent, w=1.75, name="Card corner")
    stroke(shapes, [(x + w - t, y + h), (x + w, y + h), (x + w, y + h - t)], color=accent, w=1.75,
           name="Card corner")
    return sp


def pill(shapes, x, y, w, h, text, accent, filled=True, size=9, name="Tag", font="head", bold=True,
         text_color=None, spacing=1.2, line_w=1.0, align="c"):
    sp = nostyle(shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, E(x), E(y), E(w), E(h)))
    sp.adjustments[0] = 0.5
    if filled:
        set_fill(sp, accent)
        set_line(sp, None)
    else:
        set_fill(sp, "bg", 0.35)
        set_line(sp, accent, line_w)
    tf = sp.text_frame
    tf.margin_left = tf.margin_right = E(0.06)
    tf.margin_top = tf.margin_bottom = 0
    tf.vertical_anchor = MSO_ANCHOR.MIDDLE
    tf.word_wrap = True
    tc = text_color or ("bg" if filled else "text")
    if isinstance(text, str):
        fill_tf(tf, [{"runs": [(text, {})], "align": align}], font=font, size=size, bold=bold, color=tc,
                spacing=spacing)
    else:
        fill_tf(tf, [{"runs": text, "align": align}], font=font, size=size, bold=bold, color=tc,
                spacing=spacing)
    sp.name = name
    return sp


def label(shapes, x, y, w, text, accent, size=10, name="Label"):
    return tb(shapes, x, y, w, 0.22, text, font="head", size=size, bold=True, color=accent, spacing=1.6,
              caps=True, name=name)


def img_ph(shapes, x, y, w, h, caption, accent, oval=False, name="Image placeholder", corners=True,
           cap_size=15):
    sp = nostyle(shapes.add_shape(MSO_SHAPE.OVAL if oval else MSO_SHAPE.RECTANGLE, E(x), E(y), E(w), E(h)))
    set_fill(sp, "panel", 0.55)
    set_line(sp, "muted", 0.75, alpha=0.8, dash="dash")
    tf = sp.text_frame
    tf.vertical_anchor = MSO_ANCHOR.MIDDLE
    tf.word_wrap = True
    tf.margin_left = tf.margin_right = E(0.08)
    fill_tf(tf, [
        {"runs": [("IMAGE PLACEHOLDER", {"font": "head", "size": 9, "color": "muted", "spacing": 2,
                                         "bold": True})], "align": "c", "after": 0},
        {"runs": [(caption, {"font": "hand", "size": cap_size, "color": "text"})], "align": "c"},
    ])
    sp.name = name
    if corners and not oval:
        brackets(shapes, x, y, w, h, accent)
    return sp


# ---------------------------------------------------------------- doodles
def hand_arrow(shapes, x1, y1, x2, y2, color="text", w=1.25, bend=0.25, loop=False, alpha=None,
               name="Sketch arrow"):
    L = math.hypot(x2 - x1, y2 - y1)
    mx, my = (x1 + x2) / 2, (y1 + y2) / 2
    nx, ny = -(y2 - y1) / L, (x2 - x1) / L
    c = (mx + nx * bend * L, my + ny * bend * L)
    pts = bez((x1, y1), c, (x2, y2), n=40)
    if loop:
        k = 18
        px, py = pts[k]
        tx, ty = pts[k + 1][0] - pts[k - 1][0], pts[k + 1][1] - pts[k - 1][1]
        tl = math.hypot(tx, ty)
        tx, ty = tx / tl, ty / tl
        rl = min(0.09, 0.14 * L)
        nnx, nny = -ty, tx
        cx, cy = px + nnx * rl, py + nny * rl
        phi0 = math.atan2(py - cy, px - cx)
        s = 1 if (-math.sin(phi0) * tx + math.cos(phi0) * ty) > 0 else -1
        lp = [(cx + rl * math.cos(phi0 + s * 2 * math.pi * j / 24),
               cy + rl * math.sin(phi0 + s * 2 * math.pi * j / 24)) for j in range(25)]
        pts = pts[:k] + lp + pts[k + 1:]
    return hstroke(shapes, pts, amp=0.006, color=color, w=w, alpha=alpha, arrow=True, name=name)


def magnifier(shapes, cx, cy, r, ang=45, line="text", accent="amber", w=1.75, tint=True,
              handle=1.25, name="Sketch: magnifying glass", alpha=None, dash=None):
    g = group(shapes, name)
    S = g.shapes
    if tint:
        stroke(S, circle_pts(cx, cy, r * 0.93, hand=False), color=None, closed=True, fill=accent,
               fill_alpha=0.13)
    stroke(S, circle_pts(cx, cy, r), color=line, w=w, alpha=alpha, dash=dash)
    stroke(S, circle_pts(cx, cy, r * 0.85, amp=0.012), color=accent, w=w * 0.6, alpha=0.85 if alpha is None else alpha, dash=dash)
    stroke(S, wobble(arc_pts(cx, cy, r * 0.62, r * 0.62, 195, 245), 0.004), color=line, w=w * 0.7,
           alpha=alpha, dash=dash)
    stroke(S, wobble(arc_pts(cx, cy, r * 0.62, r * 0.62, 254, 266), 0.003), color=line, w=w * 0.7,
           alpha=alpha, dash=dash)
    a = math.radians(ang)
    ux, uy, nx, ny = math.cos(a), math.sin(a), -math.sin(a), math.cos(a)

    def P(t, s):
        return (cx + ux * t + nx * s, cy + uy * t + ny * s)

    h1, h2 = r * 0.1, r * 0.16
    t0, t1, t2 = r * 1.0, r * 1.2, r * (1.2 + handle)
    hstroke(S, [P(t0, -h1), P(t1, -h1), P(t1, h1), P(t0, h1)], amp=0.004, color=line, w=w, alpha=alpha,
            dash=dash)
    grip = [P(t1, -h2), P(t2, -h2)] + [P(t2 + h2 * math.cos(math.radians(q)), h2 * math.sin(math.radians(q)))
                                       for q in range(-90, 91, 15)] + [P(t2, h2), P(t1, h2), P(t1, -h2)]
    hstroke(S, grip, amp=0.004, color=line, w=w, alpha=alpha, dash=dash)
    for k in range(3):
        t = t1 + (t2 - t1) * (0.3 + 0.2 * k)
        stroke(S, [P(t, -h2 * 0.7), P(t + h2 * 0.25, h2 * 0.7)], color=line, w=w * 0.6, alpha=alpha)
    return done(g)


def lens_ticks(shapes, cx, cy, r, color="text", n=72, skip=(), w=0.75, name="Lens scale"):
    g = group(shapes, name)
    for i in range(n):
        a = 360 * i / n
        if any(lo <= a <= hi for lo, hi in skip):
            continue
        L = 0.16 if i % 6 == 0 else 0.07
        ra = math.radians(a)
        stroke(g.shapes, [(cx + r * math.cos(ra), cy + r * math.sin(ra)),
                          (cx + (r + L) * math.cos(ra), cy + (r + L) * math.sin(ra))],
               color=color, w=w if i % 6 else w * 1.6, alpha=0.75 if i % 6 else None)
    return done(g)


def ruler(shapes, x, y, L, H, ang=0, color="text", w=1.25, name="Sketch: ruler", alpha=None, dash=None):
    g = group(shapes, name)
    S = g.shapes
    hstroke(S, rot([(x, y), (x + L, y), (x + L, y + H), (x, y + H), (x, y)], x, y, ang), amp=0.004,
            color=color, w=w, alpha=alpha, dash=dash)
    n = 16
    for i in range(1, n):
        tl = H * (0.55 if i % 4 == 0 else 0.3)
        xx = x + L * i / n
        stroke(S, rot([(xx, y), (xx, y + tl)], x, y, ang), color=color, w=w * 0.6, alpha=alpha)
    return done(g)


def dna(shapes, cx, y0, y1, amp, turns=2.0, c1="text", c2="cyan", w=1.5, horizontal=False,
        name="Sketch: DNA helix", alpha=None, dash=None):
    g = group(shapes, name)
    S = g.shapes
    n = int(60 * turns)

    def pt(t, ph):
        u = y0 + (y1 - y0) * t
        v = cx + amp * math.sin(2 * math.pi * turns * t + ph)
        return (u, v) if horizontal else (v, u)

    A = [pt(k / n, 0) for k in range(n + 1)]
    B = [pt(k / n, math.pi) for k in range(n + 1)]
    m = int(turns * 7)
    for k in range(m):
        t = (k + 0.5) / m
        if abs(math.sin(2 * math.pi * turns * t)) < 0.35:
            continue
        stroke(S, wobble([pt(t, 0), pt(t, math.pi)], 0.003), color=c2, w=w * 0.55, alpha=0.7 if alpha is None else alpha * 0.7)
    stroke(S, wobble(A, 0.005), color=c1, w=w, alpha=alpha, dash=dash)
    stroke(S, wobble(B, 0.005), color=c2, w=w, alpha=alpha, dash=dash)
    return done(g)


def flask(shapes, cx, top, s, line="text", accent="cyan", w=1.5, name="Sketch: flask", alpha=None,
          dash=None, liquid=True):
    g = group(shapes, name)
    S = g.shapes
    nw, bw = 0.11 * s, 0.42 * s
    if liquid:
        ly = top + 0.62 * s
        hw = nw + (bw - nw) * (ly - (top + 0.32 * s)) / (0.6 * s)
        stroke(S, [(cx - hw, ly), (cx + hw, ly), (cx + bw, top + 0.92 * s), (cx + bw - 0.06 * s, top + s),
                   (cx - bw + 0.06 * s, top + s), (cx - bw, top + 0.92 * s)], color=None, closed=True,
               fill=accent, fill_alpha=0.28)
        stroke(S, wobble([(cx - hw, ly), (cx + hw, ly)], 0.008), color=accent, w=w * 0.8, alpha=alpha)
        for bx, by, br in ((0.02, 0.5, 0.035), (-0.05, 0.4, 0.025), (0.06, 0.28, 0.02)):
            stroke(S, circle_pts(cx + bx * s, top + by * s, br * s, amp=0.0), color=accent, w=w * 0.6,
                   alpha=alpha)
    out = [(cx - nw - 0.04 * s, top), (cx - nw, top + 0.04 * s), (cx - nw, top + 0.32 * s),
           (cx - bw, top + 0.92 * s)] + bez((cx - bw, top + 0.92 * s), (cx - bw, top + s),
                                           (cx - bw + 0.08 * s, top + s), n=6)[1:] + \
          [(cx + bw - 0.08 * s, top + s)] + bez((cx + bw - 0.08 * s, top + s), (cx + bw, top + s),
                                               (cx + bw, top + 0.92 * s), n=6)[1:] + \
          [(cx + nw, top + 0.32 * s), (cx + nw, top + 0.04 * s), (cx + nw + 0.04 * s, top)]
    hstroke(S, out, amp=0.005, color=line, w=w, alpha=alpha, dash=dash)
    return done(g)


def person(shapes, cx, top, h, color="text", w=1.5, alpha=None, dash=None, fill=None, fill_alpha=None,
           name="Sketch: person"):
    g = group(shapes, name)
    S = g.shapes
    hr = 0.17 * h
    stroke(S, circle_pts(cx, top + hr, hr, amp=0.01), color=color, w=w, alpha=alpha, dash=dash,
           fill=fill, fill_alpha=fill_alpha)
    body = bez((cx - 0.38 * h, top + h), (cx - 0.4 * h, top + 0.4 * h), (cx + 0.4 * h, top + 0.4 * h),
               (cx + 0.38 * h, top + h), n=30)
    hstroke(S, body, amp=0.004, color=color, w=w, alpha=alpha, dash=dash, fill=fill, fill_alpha=fill_alpha)
    return done(g)


def planet(shapes, cx, cy, r, line="text", accent="peri", w=1.25, tilt=-18, name="Sketch: planet"):
    g = group(shapes, name)
    S = g.shapes
    stroke(S, circle_pts(cx, cy, r), color=line, w=w)
    rx, ry = 1.75 * r, 0.36 * r
    ell = rot(arc_pts(cx, cy, rx, ry, 0, 360, n=120), cx, cy, tilt)
    # keep front half (index 0..60 => angles 0..180, lower half) and back half only outside planet
    segs, cur = [], []
    for i, (x, y) in enumerate(ell):
        front = i <= 60
        vis = front or math.hypot(x - cx, y - cy) > r * 1.02
        if vis:
            cur.append((x, y))
        elif cur:
            segs.append(cur)
            cur = []
    if cur:
        segs.append(cur)
    for sgm in segs:
        if len(sgm) > 1:
            stroke(S, wobble(sgm, 0.004), color=accent, w=w)
    for ox, oy, rr in ((-0.35, -0.3, 0.16), (0.25, -0.45, 0.09), (0.05, 0.0, 0.07)):
        stroke(S, circle_pts(cx + ox * r, cy + oy * r, rr * r, amp=0.0), color=line, w=w * 0.6, alpha=0.6)
    for k in range(5):  # shading hatch, lower right
        a = math.radians(20 + k * 14)
        x1, y1 = cx + r * 0.92 * math.cos(a), cy + r * 0.92 * math.sin(a)
        stroke(S, [(x1, y1), (x1 - 0.18 * r, y1 - 0.12 * r)], color=line, w=w * 0.5, alpha=0.5)
    return done(g)


def sparkle(shapes, cx, cy, s, color="text", alpha=None):
    pts = []
    for k in range(8):
        a = math.radians(-90 + 45 * k)
        rr = s if k % 2 == 0 else s * 0.28
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    return stroke(shapes, pts, color=None, closed=True, fill=color, fill_alpha=alpha, name="Sparkle")


def constellation(shapes, pts, color="text", name="Sketch: constellation", accent=None):
    g = group(shapes, name)
    S = g.shapes
    for a, b in zip(pts, pts[1:]):
        stroke(S, [a, b], color=color, w=0.6, alpha=0.4)
    for i, (x, y) in enumerate(pts):
        dot(S, x, y, 0.028 if i % 2 else 0.04, color=color)
    if accent:
        sparkle(S, pts[-1][0], pts[-1][1], 0.09, color=accent)
    return done(g)


def gear(shapes, cx, cy, r, teeth=10, color="text", w=1.25, alpha=None, dash=None, name="Sketch: gear"):
    g = group(shapes, name)
    p = 360 / teeth
    ri = r * 0.8
    pts = []
    for i in range(teeth):
        a = i * p
        for rr, da in ((ri, 0), (r, 0.14 * p), (r, 0.42 * p), (ri, 0.56 * p)):
            pts.append((cx + rr * math.cos(math.radians(a + da)), cy + rr * math.sin(math.radians(a + da))))
    pts.append(pts[0])
    hstroke(g.shapes, pts, amp=0.004, color=color, w=w, alpha=alpha, dash=dash)
    stroke(g.shapes, circle_pts(cx, cy, r * 0.32, amp=0.01), color=color, w=w, alpha=alpha, dash=dash)
    return done(g)


def cube(shapes, cx, cy, s, color="text", w=1.25, alpha=None, dash=None, name="Sketch: wireframe cube"):
    g = group(shapes, name)
    S = g.shapes
    c30, s30 = math.cos(math.radians(30)) * s, math.sin(math.radians(30)) * s
    v = {"t": (cx, cy - s), "l": (cx - c30, cy - s + s30), "r": (cx + c30, cy - s + s30),
         "c": (cx, cy - s + 2 * s30), "bl": (cx - c30, cy + s30), "br": (cx + c30, cy + s30),
         "b": (cx, cy + 2 * s30), "h": (cx, cy)}
    for a, b in (("t", "l"), ("t", "r"), ("l", "c"), ("r", "c"), ("l", "bl"), ("r", "br"),
                 ("c", "b"), ("bl", "b"), ("br", "b")):
        hstroke(S, [v[a], v[b]], amp=0.003, color=color, w=w, alpha=alpha, dash=dash)
    hidden = (cx, cy)  # back-bottom vertex projects onto the front-top one
    for a in ("bl", "br"):
        stroke(S, [hidden, v[a]], color=color, w=w * 0.6, alpha=0.45, dash="dash")
    stroke(S, [hidden, v["t"]], color=color, w=w * 0.6, alpha=0.45, dash="dash")
    return done(g)


def monitor(shapes, x, y, wd, ht, color="text", w=1.25, accent="amber", alpha=None, dash=None,
            name="Sketch: monitor"):
    g = group(shapes, name)
    S = g.shapes
    hstroke(S, [(x, y), (x + wd, y), (x + wd, y + ht), (x, y + ht), (x, y)], amp=0.004, color=color,
            w=w, alpha=alpha, dash=dash)
    stroke(S, [(x + 0.06, y + 0.06), (x + wd - 0.06, y + 0.06), (x + wd - 0.06, y + ht - 0.06),
               (x + 0.06, y + ht - 0.06), (x + 0.06, y + 0.06)], color=color, w=w * 0.5, alpha=0.5)
    mx = x + wd / 2
    hstroke(S, [(mx - 0.05, y + ht), (mx - 0.07, y + ht + 0.14)], amp=0.002, color=color, w=w, alpha=alpha)
    hstroke(S, [(mx + 0.05, y + ht), (mx + 0.07, y + ht + 0.14)], amp=0.002, color=color, w=w, alpha=alpha)
    hstroke(S, [(mx - 0.22, y + ht + 0.15), (mx + 0.22, y + ht + 0.15)], amp=0.003, color=color, w=w,
            alpha=alpha, dash=dash)
    # tiny HUD inside screen
    stroke(S, [(x + 0.13, y + 0.14), (x + 0.38, y + 0.14)], color=accent, w=2.25, alpha=alpha)
    stroke(S, circle_pts(x + wd - 0.18, y + 0.2, 0.07, amp=0.0), color=accent, w=w * 0.7, alpha=alpha)
    stroke(S, [(mx - 0.06, y + ht / 2 + 0.02), (mx + 0.06, y + ht / 2 + 0.02)], color=color, w=w * 0.7,
           alpha=alpha)
    stroke(S, [(mx, y + ht / 2 - 0.04), (mx, y + ht / 2 + 0.08)], color=color, w=w * 0.7, alpha=alpha)
    return done(g)


def loop_arrows(shapes, cx, cy, r, color="text", w=1.5, alpha=None, dash=None, name="Sketch: loop"):
    g = group(shapes, name)
    stroke(g.shapes, wobble(arc_pts(cx, cy, r, r, 200, 335), 0.005), color=color, w=w, arrow=True,
           alpha=alpha, dash=dash)
    stroke(g.shapes, wobble(arc_pts(cx, cy, r, r, 20, 155), 0.005), color=color, w=w, arrow=True,
           alpha=alpha, dash=dash)
    return done(g)


def puzzle(shapes, x, y, s, color="text", w=1.5, alpha=None, dash=None, name="Sketch: puzzle piece"):
    g = group(shapes, name)
    k = 0.13 * s
    pts = [(x, y), (x + 0.37 * s, y)]
    pts += arc_pts(x + 0.5 * s, y - 0.02 * s, k, k, 180, 360, n=16)
    pts += [(x + 0.63 * s, y), (x + s, y), (x + s, y + 0.37 * s)]
    pts += arc_pts(x + s + 0.02 * s, y + 0.5 * s, k, k, 270, 450, n=16)
    pts += [(x + s, y + 0.63 * s), (x + s, y + s), (x + 0.63 * s, y + s)]
    pts += arc_pts(x + 0.5 * s, y + s - 0.02 * s, k, k, 360, 180, n=16)
    pts += [(x + 0.37 * s, y + s), (x, y + s), (x, y)]
    hstroke(g.shapes, pts, amp=0.004, color=color, w=w, alpha=alpha, dash=dash)
    return done(g)


def palette(shapes, cx, cy, s, color="text", w=1.5, alpha=None, dash=None, dabs=("amber", "cyan", "peri", "coral"),
            name="Sketch: palette"):
    g = group(shapes, name)
    S = g.shapes
    pts = [(cx + s * math.cos(math.radians(a)) * (1 - 0.18 * max(0, math.cos(math.radians(a - 20))) ** 8),
            cy + 0.72 * s * math.sin(math.radians(a))) for a in range(0, 361, 6)]
    hstroke(S, pts, amp=0.006, color=color, w=w, alpha=alpha, dash=dash)
    stroke(S, circle_pts(cx + 0.55 * s, cy + 0.18 * s, 0.13 * s, amp=0.01), color=color, w=w * 0.8,
           alpha=alpha, dash=dash)
    if dabs:
        for (ox, oy), c in zip(((-0.55, -0.15), (-0.2, -0.42), (0.2, -0.42), (-0.35, 0.3)), dabs):
            stroke(S, circle_pts(cx + ox * s, cy + oy * s, 0.12 * s, amp=0.03), color=None, closed=True,
                   fill=c, fill_alpha=0.9 if alpha is None else alpha)
    return done(g)


def clipboard(shapes, x, y, wd, ht, color="text", accent="amber", w=1.25, alpha=None, dash=None,
              name="Sketch: checklist"):
    g = group(shapes, name)
    S = g.shapes
    hstroke(S, [(x, y), (x + wd, y), (x + wd, y + ht), (x, y + ht), (x, y)], amp=0.004, color=color, w=w,
            alpha=alpha, dash=dash)
    cx = x + wd / 2
    hstroke(S, [(cx - 0.14, y - 0.05), (cx + 0.14, y - 0.05), (cx + 0.14, y + 0.07), (cx - 0.14, y + 0.07),
                (cx - 0.14, y - 0.05)], amp=0.002, color=color, w=w, alpha=alpha, dash=dash)
    for i in range(3):
        yy = y + 0.25 + i * (ht - 0.35) / 3
        stroke(S, wobble([(x + 0.1, yy), (x + 0.15, yy + 0.05), (x + 0.24, yy - 0.06)], 0.002),
               color=accent, w=w * 1.1, alpha=alpha)
        hstroke(S, [(x + 0.32, yy), (x + wd - 0.1, yy)], amp=0.003, color=color, w=w * 0.7, alpha=0.7)
    return done(g)


def lightbulb(shapes, cx, cy, s, color="text", accent="amber", w=1.5, alpha=None, dash=None,
              name="Sketch: idea bulb"):
    g = group(shapes, name)
    S = g.shapes
    r = 0.3 * s
    by = cy - 0.12 * s
    bulb = arc_pts(cx, by, r, r, 125, 415, n=40)
    bulb = [(cx - 0.13 * s, cy + 0.28 * s)] + bulb + [(cx + 0.13 * s, cy + 0.28 * s)]
    hstroke(S, bulb, amp=0.004, color=color, w=w, alpha=alpha, dash=dash)
    for k in range(3):
        yy = cy + 0.32 * s + k * 0.07 * s
        hstroke(S, [(cx - 0.13 * s, yy), (cx + 0.13 * s, yy)], amp=0.002, color=color, w=w * 0.8, alpha=alpha)
    fil = [(cx - 0.08 * s, by + 0.2 * s), (cx - 0.08 * s, by + 0.02 * s)] + \
          [(cx - 0.08 * s + 0.16 * s * j / 8, by + 0.02 * s - 0.05 * s * math.sin(math.pi * j / 2)) for j in range(9)] + \
          [(cx + 0.08 * s, by + 0.2 * s)]
    stroke(S, fil, color=accent, w=w * 0.8, alpha=alpha)
    for a in (-150, -115, -90, -65, -30):
        ra = math.radians(a)
        stroke(S, [(cx + 0.42 * s * math.cos(ra), by + 0.42 * s * math.sin(ra)),
                   (cx + 0.55 * s * math.cos(ra), by + 0.55 * s * math.sin(ra))], color=accent, w=w * 0.9,
               alpha=alpha)
    return done(g)


def rocket(shapes, cx, cy, s, ang=40, color="text", accent="amber", w=1.5, name="Sketch: rocket"):
    g = group(shapes, name)
    S = g.shapes
    left = bez((-0.18 * s, 0.35 * s), (-0.2 * s, -0.15 * s), (-0.06 * s, -0.45 * s), (0, -0.56 * s), n=20)
    right = [(-x, y) for x, y in reversed(left)]
    body = left + right[1:] + [(-0.18 * s, 0.35 * s)]
    T = lambda pts: rot(shift(pts, cx, cy), cx, cy, ang)  # noqa: E731
    hstroke(S, T(body), amp=0.004, color=color, w=w)
    stroke(S, T(circle_pts(0, -0.1 * s, 0.08 * s, amp=0.0)), color=accent, w=w * 0.9)
    hstroke(S, T([(-0.18 * s, 0.12 * s), (-0.33 * s, 0.42 * s), (-0.17 * s, 0.33 * s)]), amp=0.002, color=color, w=w)
    hstroke(S, T([(0.18 * s, 0.12 * s), (0.33 * s, 0.42 * s), (0.17 * s, 0.33 * s)]), amp=0.002, color=color, w=w)
    fl = [(-0.1 * s, 0.4 * s), (-0.05 * s, 0.56 * s), (0, 0.48 * s), (0.04 * s, 0.68 * s), (0.08 * s, 0.5 * s),
          (0.1 * s, 0.4 * s)]
    hstroke(S, T(fl), amp=0.004, color=accent, w=w)
    for k, (ox, oy) in enumerate(((-0.3, 0.75), (0.05, 0.9), (0.3, 0.72))):
        stroke(S, T(circle_pts(ox * s, oy * s, (0.05 - 0.01 * k) * s, amp=0.0)), color=color, w=w * 0.6, alpha=0.6)
    return done(g)


def mini_icon(shapes, kind, x, y, s=0.2, color="amber"):
    """Small section marker icons (owner tags, table headers)."""
    if kind == "lens":
        return magnifier(shapes, x + s * 0.38, y + s * 0.38, s * 0.3, w=1.25, line=color, accent=color,
                         tint=False, handle=0.9, name="Icon: lens")
    if kind == "helix":
        return dna(shapes, y + s * 0.5, x, x + s * 1.1, s * 0.32, turns=1.0, c1=color, c2=color, w=1.25,
                   horizontal=True, name="Icon: helix")
    if kind == "gear":
        return gear(shapes, x + s / 2, y + s / 2, s * 0.48, teeth=8, color=color, w=1.0, name="Icon: gear")
    raise ValueError(kind)
