"""Portal-inspired 'test chamber' styling on top of lib.py geometry helpers.

Clean and clinical: white wall panels, crisp black pictograms on white tiles, orange (Game 1) and
blue (Game 2) portal-ring accents, neutral graphite for team slides. Original artwork only - no
Valve logos, characters or assets.
"""
import math

from lxml import etree
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR
from pptx.oxml.ns import qn

import lib
from lib import (E, R, THEME, arc_pts, circle_pts, done, dot, fill_tf, group, nostyle, rot, set_fill,  # noqa: F401
                 set_line, shift, stroke, tb)

lib.FONTS["hand"] = "Roboto"  # no handwriting in this theme

# text colour to use on top of a filled accent
ON = {"amber": "text", "cyan": "bg", "peri": "bg", "coral": "bg", "muted": "bg", "text": "bg", "line": "text"}


def shadow(shape, alpha=0.14, blur=6, dist=1.5):
    spPr = shape._element.spPr
    old = spPr.find(qn("a:effectLst"))
    if old is not None:
        spPr.remove(old)
    eff = etree.SubElement(spPr, qn("a:effectLst"))
    sh = etree.SubElement(eff, qn("a:outerShdw"))
    sh.set("blurRad", str(int(blur * 12700)))
    sh.set("dist", str(int(dist * 12700)))
    sh.set("dir", "5400000")
    sh.set("algn", "t")
    sh.set("rotWithShape", "0")
    c = etree.SubElement(sh, qn("a:srgbClr"))
    c.set("val", "000000")
    etree.SubElement(c, qn("a:alpha")).set("val", str(int(alpha * 100000)))


def card(S, x, y, w, h, accent, name="Card", fill_alpha=0.95):
    sp = nostyle(S.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, E(x), E(y), E(w), E(h)))
    sp.adjustments[0] = min(0.08 / min(w, h), 0.5)
    set_fill(sp, "panel", fill_alpha)
    set_line(sp, "line", 0.75)
    shadow(sp)
    sp.name = name
    dot(S, x + w - 0.14, y + 0.14, 0.045, color=accent)  # indicator light
    return sp


def pill(S, x, y, w, h, text, accent, filled=True, size=9, name="Tag", font="head", bold=True,
         text_color=None, spacing=1.2, line_w=1.0, align="c", radius=0.3):
    sp = nostyle(S.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, E(x), E(y), E(w), E(h)))
    sp.adjustments[0] = radius
    if filled:
        set_fill(sp, accent)
        set_line(sp, None)
    else:
        set_fill(sp, "panel", 0.9)
        set_line(sp, accent, line_w)
    tf = sp.text_frame
    tf.margin_left = tf.margin_right = E(0.06)
    tf.margin_top = tf.margin_bottom = 0
    tf.vertical_anchor = MSO_ANCHOR.MIDDLE
    tf.word_wrap = True
    tc = text_color or (ON.get(accent, "bg") if filled else "text")
    runs = [(text, {})] if isinstance(text, str) else text
    fill_tf(tf, [{"runs": runs, "align": align}], font=font, size=size, bold=bold, color=tc, spacing=spacing)
    sp.name = name
    return sp


def label(S, x, y, w, text, accent, size=10, name="Label", color="text"):
    sq = nostyle(S.add_shape(MSO_SHAPE.RECTANGLE, E(x), E(y + 0.065), E(0.09), E(0.09)))
    set_fill(sq, accent)
    set_line(sq, None)
    sq.name = "Label marker"
    return tb(S, x + 0.16, y, w - 0.16, 0.22, text, font="head", size=size, bold=True, color=color,
              spacing=1.6, caps=True, name=name)


def brackets(S, x, y, w, h, color, L=0.18, off=0.05, wt=1.75, name="Frame corners"):
    g = group(S, name)
    L = min(L, w * 0.25, h * 0.25)
    x0, y0, x1, y1 = x - off, y - off, x + w + off, y + h + off
    for pts in ([(x0, y0 + L), (x0, y0), (x0 + L, y0)], [(x1 - L, y0), (x1, y0), (x1, y0 + L)],
                [(x1, y1 - L), (x1, y1), (x1 - L, y1)], [(x0 + L, y1), (x0, y1), (x0, y1 - L)]):
        stroke(g.shapes, pts, color=color, w=wt)
    return done(g)


def img_ph(S, x, y, w, h, caption, accent, oval=False, name="Image placeholder", corners=True, cap_size=12,
           dark=False):
    sp = nostyle(S.add_shape(MSO_SHAPE.OVAL if oval else MSO_SHAPE.RECTANGLE, E(x), E(y), E(w), E(h)))
    set_fill(sp, "text" if dark else "panel", 0.35 if dark else 0.55)
    set_line(sp, "line" if dark else "muted", 0.75, alpha=0.9, dash="dash")
    tf = sp.text_frame
    tf.vertical_anchor = MSO_ANCHOR.MIDDLE
    tf.word_wrap = True
    tf.margin_left = tf.margin_right = E(0.08)
    fill_tf(tf, [
        {"runs": [("IMAGE PLACEHOLDER", {"font": "head", "size": 9, "color": "line" if dark else "muted",
                                         "spacing": 2, "bold": True})], "align": "c", "after": 1},
        {"runs": [(caption, {"font": "body", "size": cap_size, "italic": True,
                             "color": "bg" if dark else "soft"})], "align": "c"},
    ])
    sp.name = name
    if corners and not oval:
        brackets(S, x, y, w, h, accent)
    return sp


def arrow(S, x1, y1, x2, y2, color="text", w=1.5, dash=None, both=False, alpha=None, name="Arrow"):
    sp = stroke(S, [(x1, y1), (x2, y2)], color=color, w=w, arrow=True, dash=dash, alpha=alpha, name=name)
    if both:
        ln = sp._element.spPr.find(qn("a:ln"))
        head = etree.Element(qn("a:headEnd"))
        head.set("type", "arrow")
        head.set("w", "med")
        head.set("len", "med")
        ln.find(qn("a:tailEnd")).addprevious(head)
    return sp


def ring(S, cx, cy, rx, ry, color, w=4.0, glow=True, name="Portal ring", dash=None, alpha=None):
    """Glowing elliptical portal-style ring built from layered outlines (works in Google Slides too)."""
    g = group(S, name)
    if glow:
        for k, (dw, a) in enumerate(((16, 0.08), (10, 0.14), (6, 0.25))):
            stroke(g.shapes, arc_pts(cx, cy, rx, ry, 0, 360, n=120), color=color, w=w + dw, alpha=a)
    stroke(g.shapes, arc_pts(cx, cy, rx, ry, 0, 360, n=120), color=color, w=w, dash=dash, alpha=alpha)
    stroke(g.shapes, arc_pts(cx, cy, rx * 0.97, ry * 0.98, 0, 360, n=120), color="bg", w=1.0,
           alpha=0.55 if alpha is None else alpha * 0.5, dash=dash)
    return done(g)


# ------------------------------------------------------------------ pictograms (unit box drawings)
def _rect(S, x, y, s, a, b, c, d, color, line=False, w=1.25, dash=None):
    pts = [(x + a * s, y + b * s), (x + c * s, y + b * s), (x + c * s, y + d * s), (x + a * s, y + d * s)]
    if line:
        return stroke(S, pts + [pts[0]], color=color, w=w, dash=dash)
    return stroke(S, pts, color=None, closed=True, fill=color)


def _person(S, x, y, s, cx, top, h, color, outline=False, dash=None, w=1.0):
    hx, hy, hr = x + cx * s, y + (top + 0.13 * h) * s, 0.12 * h * s
    if outline:
        stroke(S, circle_pts(hx, hy, hr, hand=False), color=color, w=w, dash=dash)
    else:
        stroke(S, circle_pts(hx, hy, hr, hand=False), color=None, closed=True, fill=color)
    bw = 0.2 * h
    body = [(cx - bw, top + 0.62 * h), (cx - bw, top + 0.36 * h)] + \
        [(cx + bw * math.cos(math.radians(a)), top + 0.36 * h - 0.07 * h * math.sin(math.radians(a)))
         for a in range(180, -1, -20)] + [(cx + bw, top + 0.62 * h), (cx + 0.06 * h, top + 0.62 * h),
                                          (cx + 0.06 * h, top + h), (cx - 0.06 * h, top + h),
                                          (cx - 0.06 * h, top + 0.62 * h)]
    pts = [(x + px * s, y + py * s) for px, py in body]
    if outline:
        stroke(S, pts + [pts[0]], color=color, w=w, dash=dash)
    else:
        stroke(S, pts, color=None, closed=True, fill=color)


def pictogram(S, kind, x, y, s, color="text"):
    """Draw a pictogram in the s×s box at (x, y). Native shapes, single colour."""
    g = group(S, "Pictogram: " + kind)
    G = g.shapes
    U = lambda u, v: (x + u * s, y + v * s)  # noqa: E731
    lw = max(1.0, s * 7)
    if kind == "scale":
        _rect(G, x, y, s, 0.08, 0.62, 0.36, 0.9, color)
        _rect(G, x, y, s, 0.44, 0.1, 0.92, 0.58, color, line=True, w=lw)
        stroke(G, [U(0.3, 0.68), U(0.56, 0.42)], color=color, w=lw, arrow=True)
    elif kind == "weight":
        _rect(G, x, y, s, 0.3, 0.08, 0.7, 0.46, color)
        stroke(G, [U(0.5, 0.5), U(0.5, 0.7)], color=color, w=lw, arrow=True)
        _rect(G, x, y, s, 0.12, 0.8, 0.88, 0.9, color)
    elif kind == "fit":
        _rect(G, x, y, s, 0.6, 0.06, 0.74, 0.34, color)
        _rect(G, x, y, s, 0.6, 0.66, 0.74, 0.94, color)
        _rect(G, x, y, s, 0.08, 0.4, 0.3, 0.6, color)
        stroke(G, [U(0.34, 0.5), U(0.94, 0.5)], color=color, w=lw, arrow=True)
    elif kind == "rotate":
        cx, cy = 0.5, 0.58
        dia = [U(cx, cy - 0.2), U(cx + 0.2, cy), U(cx, cy + 0.2), U(cx - 0.2, cy)]
        stroke(G, dia, color=None, closed=True, fill=color)
        stroke(G, [U(0.5 + 0.38 * math.cos(math.radians(a)), 0.55 + 0.38 * math.sin(math.radians(a)))
                   for a in range(200, 341, 10)], color=color, w=lw, arrow=True)
    elif kind == "clone":
        _person(G, x, y, s, 0.62, 0.12, 0.82, color, outline=True, dash="sysdash", w=lw * 0.8)
        _person(G, x, y, s, 0.36, 0.12, 0.82, color)
    elif kind == "swap":
        _person(G, x, y, s, 0.25, 0.36, 0.6, color)
        _person(G, x, y, s, 0.75, 0.36, 0.6, color)
        sp = stroke(G, [U(0.5 + 0.3 * math.cos(math.radians(a)), 0.4 + 0.24 * math.sin(math.radians(a)))
                        for a in range(205, 336, 10)], color=color, w=lw, arrow=True)
        ln = sp._element.spPr.find(qn("a:ln"))
        head = etree.Element(qn("a:headEnd"))
        head.set("type", "arrow")
        ln.find(qn("a:tailEnd")).addprevious(head)
    elif kind == "plate":
        _person(G, x, y, s, 0.5, 0.04, 0.72, color)
        _rect(G, x, y, s, 0.14, 0.8, 0.86, 0.9, color)
    elif kind == "exit":
        _rect(G, x, y, s, 0.5, 0.08, 0.9, 0.92, color, line=True, w=lw)
        _person(G, x, y, s, 0.3, 0.16, 0.76, color)
        stroke(G, [U(0.62, 0.5), U(0.82, 0.5)], color=color, w=lw, arrow=True)
    elif kind == "team":
        for cx in (0.2, 0.5, 0.8):
            _person(G, x, y, s, cx, 0.2 if cx == 0.5 else 0.3, 0.7 if cx == 0.5 else 0.6, color)
    elif kind == "gear":
        pts = []
        for i in range(8):
            a0 = i * 45
            for rr, da in ((0.3, -8), (0.42, -6), (0.42, 6), (0.3, 8), (0.3, 22.5 - 8)):
                a = math.radians(a0 + da)
                pts.append(U(0.5 + rr * math.cos(a), 0.5 + rr * math.sin(a)))
        stroke(G, pts, color=None, closed=True, fill=color)
        stroke(G, circle_pts(x + 0.5 * s, y + 0.5 * s, 0.12 * s, hand=False), color=None, closed=True, fill="panel")
    elif kind == "check":
        _rect(G, x, y, s, 0.1, 0.1, 0.9, 0.9, color, line=True, w=lw)
        stroke(G, [U(0.26, 0.52), U(0.43, 0.7), U(0.76, 0.3)], color=color, w=lw * 1.6)
    elif kind == "cube":
        c30, s30 = math.cos(math.radians(30)) * 0.36, 0.18
        t, l, r, c = U(0.5, 0.12), U(0.5 - c30, 0.12 + s30), U(0.5 + c30, 0.12 + s30), U(0.5, 0.12 + 2 * s30)
        bl, br, b = U(0.5 - c30, 0.12 + s30 + 0.4), U(0.5 + c30, 0.12 + s30 + 0.4), U(0.5, 0.12 + 2 * s30 + 0.4)
        stroke(G, [t, r, c, l], color=color, closed=True, fill=color, w=lw * 0.6)
        stroke(G, [l, c, b, bl], color=color, closed=True, fill=None, w=lw * 0.8)
        stroke(G, [c, r, br, b], color=color, closed=True, fill=color, fill_alpha=0.45, w=lw * 0.8)
    elif kind == "puzzle":
        k = 0.12
        pts = [U(0.12, 0.25), U(0.4, 0.25)] + [U(0.52 + k * math.cos(math.radians(a)), 0.23 + k * math.sin(math.radians(a))) for a in range(180, 361, 20)] + \
              [U(0.64, 0.25), U(0.88, 0.25), U(0.88, 0.48)] + [U(0.9 + k * math.cos(math.radians(a)), 0.6 + k * math.sin(math.radians(a))) for a in range(270, 451, 20)] + \
              [U(0.88, 0.72), U(0.88, 0.92), U(0.12, 0.92)]
        stroke(G, pts, color=None, closed=True, fill=color)
    else:
        raise ValueError(kind)
    return done(g)


def tile(S, kind, x, y, s, fg="text", bg="panel", border="text", name=None):
    t = nostyle(S.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, E(x), E(y), E(s), E(s)))
    t.adjustments[0] = 0.12
    set_fill(t, bg)
    set_line(t, border, 0.75)
    t.name = name or ("Sign tile: " + kind)
    pictogram(S, kind, x + 0.14 * s, y + 0.14 * s, 0.72 * s, color=fg)
    return t


# ------------------------------------------------------------------ large key icons (opener slides)
def big_magnifier(S, cx, cy, s, color="bg", accent="amber", name="Key icon: magnifier"):
    """Solid magnifying glass sized to an s×s box centred on (cx, cy)."""
    g = group(S, name)
    G = g.shapes
    lx, ly, r = cx - 0.17 * s, cy - 0.17 * s, 0.29 * s
    stroke(G, circle_pts(lx, ly, r, hand=False), color=None, closed=True, fill=accent, fill_alpha=0.32)
    stroke(G, circle_pts(lx, ly, r, hand=False), color=color, w=s * 9)
    stroke(G, arc_pts(lx, ly, r * 0.62, r * 0.62, 200, 255, n=30), color=color, w=s * 3.2, alpha=0.8)
    ux, uy = math.cos(math.radians(45)), math.sin(math.radians(45))
    nx, ny = -uy, ux
    t0, t1, hw = r + 0.035 * s, r + 0.5 * s, 0.075 * s
    P = lambda t, w: (lx + ux * t + nx * w, ly + uy * t + ny * w)  # noqa: E731
    neck = [P(t0 - 0.02 * s, -hw * 0.7), P(t0 + 0.08 * s, -hw * 0.7), P(t0 + 0.08 * s, hw * 0.7), P(t0 - 0.02 * s, hw * 0.7)]
    stroke(G, neck, color=None, closed=True, fill=color)
    grip = [P(t0 + 0.07 * s, -hw), P(t1, -hw)] + [P(t1 + hw * math.cos(math.radians(a)), hw * math.sin(math.radians(a)))
                                                for a in range(-90, 91, 15)] + [P(t1, hw), P(t0 + 0.07 * s, hw)]
    stroke(G, grip, color=None, closed=True, fill=color)
    return done(g)


def big_person(S, cx, top, h, color="bg", alpha=None, name="Key icon: person"):
    """Solid person silhouette, h tall, centred on cx."""
    g = group(S, name)
    G = g.shapes
    hr = 0.13 * h
    stroke(G, circle_pts(cx, top + hr, hr, hand=False), color=None, closed=True, fill=color, fill_alpha=alpha)
    bw = 0.21 * h
    body = [(cx - bw, top + 0.6 * h), (cx - bw, top + 0.4 * h)] + \
        [(cx + bw * math.cos(math.radians(a)), top + 0.4 * h - 0.09 * h * math.sin(math.radians(a))) for a in range(180, -1, -15)] + \
        [(cx + bw, top + 0.6 * h), (cx + 0.2 * h, top + 0.6 * h), (cx + 0.2 * h, top + 0.63 * h),
         (cx + 0.025 * h, top + 0.63 * h), (cx + 0.025 * h, top + h), (cx + 0.15 * h, top + h), (cx + 0.15 * h, top + h),
         (cx + 0.025 * h, top + h)]
    # torso + arms block, then two legs
    torso = [(cx - bw, top + 0.62 * h), (cx - bw, top + 0.4 * h)] + \
        [(cx + bw * math.cos(math.radians(a)), top + 0.4 * h - 0.09 * h * math.sin(math.radians(a))) for a in range(180, -1, -15)] + \
        [(cx + bw, top + 0.62 * h)]
    stroke(G, torso, color=None, closed=True, fill=color, fill_alpha=alpha)
    for sx in (-1, 1):
        leg = [(cx + sx * 0.02 * h, top + 0.6 * h), (cx + sx * 0.16 * h, top + 0.6 * h),
               (cx + sx * 0.16 * h, top + h), (cx + sx * 0.02 * h, top + h)]
        stroke(G, leg, color=None, closed=True, fill=color, fill_alpha=alpha)
    return done(g)
