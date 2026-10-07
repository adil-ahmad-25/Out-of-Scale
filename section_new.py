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
    pill(S, x + 0.1, y + 0.1, 1.45 if len(caption) > 16 else 1.1, 0.24, caption.upper(), acc, size=8,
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

