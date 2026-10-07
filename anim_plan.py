"""Build an animation plan (JSON) for the Portal Theme deck.

Every build is automatic (After Previous), short (<= 0.5 s) and chained, so the deck plays itself while
the presenter talks. Persistent chrome named '!!...' is left alone so Morph can glide it between slides.
"""
import json
import sys

from pptx import Presentation
from pptx.enum.shapes import PP_PLACEHOLDER

EMU = 914400
FADE, WIPE, ZOOM = 10, 22, 23
AFTER, WITH = 3, 2
LEFT = 4
NO_MORPH = {1, 3, 11, 22}
CONTAINER_NAMES = {"Card", "Image placeholder", "Golden rule", "Chamber sign"}
CONTAINER_PREFIX = ("Reference image", "Portal ring", "Clone ring", "Sign tile", "Risk table", "Table", "Key icon")
LOOP_NAMES = {"Badge ring", "Badge clone", "Badge number", "Loop step", "Indicator line"}


def box(sh):
    return (sh.left / EMU, sh.top / EMU, sh.width / EMU, sh.height / EMU)


def is_container(sh):
    return sh.name in CONTAINER_NAMES or sh.name.startswith(CONTAINER_PREFIX) or getattr(sh, "has_table", False)


def effect_for(sh):
    n = sh.name
    if n.startswith(("Portal ring", "Clone ring")):
        return ZOOM, 0.45, None
    if n.startswith("Key icon:"):
        return ZOOM, 0.4, None
    if n.startswith("Key icon echo"):
        return FADE, 0.3, None
    if n.startswith(("Sign tile", "!!Tile")):
        return ZOOM, 0.2, None
    if n in ("Progress", "!!Progress", "Timeline", "Indicator line"):
        return WIPE, 0.45 if n != "Indicator line" else 0.18, LEFT
    if n.startswith("Scale"):
        return WIPE, 0.4, 1  # from bottom-up feel (direction Up)
    return FADE, 0.35, None


def plan_slide(i, slide):
    morph = i not in NO_MORPH
    shapes = [(k + 1, sh) for k, sh in enumerate(slide.shapes)]
    anim = []
    for k, sh in shapes:
        if sh.name.startswith("!!") and morph:
            continue
        if morph and sh.is_placeholder and sh.placeholder_format.type == PP_PLACEHOLDER.TITLE:
            continue
        anim.append((k, sh))
    containers = [(k, sh) for k, sh in anim if is_container(sh)]
    # containers sitting inside a Card (e.g. pipeline image slots) build together with that card
    parent = {}
    for k, sh in containers:
        if sh.name == "Card":
            continue
        x, y, w, h = box(sh)
        cx, cy = x + w / 2, y + h / 2
        for ck, csh in containers:
            X, Y, W, H = box(csh)
            if csh.name == "Card" and X <= cx <= X + W and Y <= cy <= Y + H:
                parent[k] = ck
    clusters = {k: [(k, sh)] for k, sh in containers if k not in parent}
    for k, sh in containers:
        if k in parent:
            clusters[parent[k]].append((k, sh))
    order_key = {}
    for k, sh in anim:
        if is_container(sh):
            continue
        x, y, w, h = box(sh)
        cx, cy = x + w / 2, y + h / 2
        if sh.name.startswith("!!"):  # chamber sign pieces build together (title/opener slides only)
            clusters.setdefault("sign", []).append((k, sh))
            continue
        best = None
        for ck, csh in containers:
            X, Y, W, H = box(csh)
            if X - 0.06 <= cx <= X + W + 0.06 and Y - 0.06 <= cy <= Y + H + 0.06:
                if best is None or W * H < best[1]:
                    best = (ck, W * H)
        if best:
            clusters[parent.get(best[0], best[0])].append((k, sh))
            continue
        # free-standing shapes: group scale ruler parts, roadmap columns, and title-slide text
        if sh.name.startswith("Scale"):
            key = "scale"
        elif i == 20 and sh.name in ("Phase", "Phase dates", "Milestone", "Phase goal", "Phase tasks", "Freeform", "Milestone tag") \
                or (i == 20 and sh.name.startswith(("Freeform", "Sign tile", "Pictogram"))):
            col = int((cx - 0.5) // 2.28) if sh.name != "Milestone tag" else 1
            key = f"col{max(0, min(3, col))}"
        else:
            key = k
        clusters.setdefault(key, []).append((k, sh))

    def anchor(members):
        k, sh = members[0]
        x, y, w, h = box(sh)
        pri = 1
        if sh.is_placeholder:
            pri = 0
        if sh.name in ("Game number",) or sh.name.startswith("Pictogram") and y < 1.4 and x < 1.2:
            pri = 0
        if sh.name == "Timeline":
            pri = 0.5
        return (pri, round(y / 0.3), x)

    for key, members in clusters.items():
        members.sort(key=lambda m: m[0])
        if not any(is_container(sh) for _, sh in members):
            members.sort(key=lambda m: (box(m[1])[1], box(m[1])[0]))
        order_key[key] = anchor(members)
    steps = []
    first = True
    for key in sorted(clusters, key=lambda k: order_key[k]):
        members = clusters[key]
        loop = [m for m in members if m[1].name in LOOP_NAMES and box(m[1])[1] < 2.9]
        rest = [m for m in members if m not in loop]
        head = rest[0][1] if rest else members[0][1]
        fx, dur, d = effect_for(head)
        for j, (k, sh) in enumerate(rest):
            efx, edur, ed = effect_for(sh)
            if is_container(head) and not sh.name.startswith(("Progress", "!!Progress")):
                efx, edur, ed = fx, dur, d
            steps.append(dict(idx=k, name=sh.name, fx=efx, trig=AFTER if j == 0 else WITH, dur=edur,
                              delay=(0.15 if first else 0.0) if j == 0 else 0.0, dir=ed))
            if j == 0:
                first = False
        if loop:
            loop.sort(key=lambda m: (round(box(m[1])[0] + box(m[1])[2] / 2, 1), m[0]))
            # group badge ring/clone/number/step by column, then the line that follows it
            cols = {}
            for k, sh in loop:
                x, y, w, h = box(sh)
                if sh.name == "Indicator line":
                    cols.setdefault(round(x, 1), {"line": None, "parts": []})["line"] = (k, sh)
                else:
                    c = round(x + w / 2, 0)
                    cols.setdefault(("b", int((x + w / 2 - 0.5) // 1.5)), {"line": None, "parts": []})["parts"].append((k, sh))
            badges = sorted([v for kk, v in cols.items() if isinstance(kk, tuple)], key=lambda v: box(v["parts"][0][1])[0])
            lines = sorted([v["line"] for kk, v in cols.items() if not isinstance(kk, tuple)], key=lambda m: box(m[1])[0])
            for b_i, b in enumerate(badges):
                for j, (k, sh) in enumerate(sorted(b["parts"], key=lambda m: ["Badge clone", "Badge ring", "Badge number", "Loop step"].index(m[1].name))):
                    steps.append(dict(idx=k, name=sh.name, fx=ZOOM if sh.name != "Loop step" else FADE,
                                      trig=AFTER if j == 0 else WITH, dur=0.2, delay=0.0, dir=None))
                if b_i < len(lines):
                    k, sh = lines[b_i]
                    steps.append(dict(idx=k, name=sh.name, fx=WIPE, trig=AFTER, dur=0.16, delay=0.0, dir=LEFT))
    total = 0.0
    for s in steps:
        if s["trig"] == AFTER:
            total += s["dur"] + s["delay"]
    return dict(slide=i, transition="morph" if morph else "doors", tdur=0.7 if morph else 0.8, steps=steps,
                anim_seconds=round(total, 2))


def main():
    prs = Presentation(sys.argv[1])
    plan = [plan_slide(i, s) for i, s in enumerate(prs.slides, 1)]
    json.dump(plan, open(sys.argv[2], "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    for p in plan:
        print(p["slide"], p["transition"], "effects:", len(p["steps"]), "builds:",
              sum(1 for s in p["steps"] if s["trig"] == AFTER), "anim s:", p["anim_seconds"])


if __name__ == "__main__":
    main()
