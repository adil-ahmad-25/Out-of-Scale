"""Dynamic re-timing of the deck's build animations.

Reuses anim_plan's clustering (what builds together, in reading order) but replaces the slow
one-after-another chain with an overlapping cascade: every effect is 'With Previous' and gets an absolute
start offset, cards float up, small elements pop with a bounce, lines wipe, clones slide out.
"""
import json
import sys

from pptx import Presentation

import anim_plan as ap

FADE, WIPE, ZOOM, ASCEND, GROW = 10, 22, 23, 39, 59
LEFT, UP = 4, 1
SW = 10.0  # slide width in inches


def style(name):
    """(effect, duration, direction, bounce) for a cluster head."""
    if name in ("Badge ring", "Badge clone", "Badge number", "Milestone", "Tag") or name.startswith(
            ("Sign tile", "Graphic", "!!Tile")):
        return ZOOM, 0.32, None, True
    if name == "Loop step":
        return FADE, 0.25, None, False
    if name in ("Indicator line",):
        return WIPE, 0.2, LEFT, False
    if name == "Timeline":
        return WIPE, 0.7, LEFT, False
    if name in ("Progress", "!!Progress"):
        return WIPE, 0.5, LEFT, False
    if name.startswith("Scale"):
        return WIPE, 0.4, UP, False
    if name.startswith("Key icon:") or name == "Chamber sign":
        return ZOOM, 0.55, None, True
    if name.startswith("Key icon echo"):
        return FADE, 0.4, None, False
    return ASCEND, 0.5, None, False


def main(src, out_json):
    prs = Presentation(src)
    plans = []
    for i, slide in enumerate(prs.slides, 1):
        base = ap.plan_slide(i, slide)
        shapes = list(slide.shapes)
        person = next((sh for sh in shapes if sh.name == "Key icon: person"), None)
        stagger = 0.18 if i == 20 else 0.14
        steps, g, t0 = [], -1, 0.0
        head = None
        for s in base["steps"]:
            name = s["name"]
            if s["trig"] == 3:  # new build group in reading order
                g += 1
                head = name
                start = 0.1 + g * stagger
                # give the loop / timeline lines time to draw before the next item lands
                if name in ("Indicator line",):
                    start -= 0.04
            fx, dur, d, bounce = style(name if name in ("Progress", "!!Progress", "Badge number", "Loop step",
                                                         "Badge clone") or s["trig"] == 3 else head)
            step = dict(idx=s["idx"], name=name, fx=fx, dur=dur, dir=d, bounce=bounce, start=round(start, 2))
            if name.startswith("Key icon echo") and person is not None:
                sh = shapes[s["idx"] - 1]
                dx = (sh.left - person.left) / 914400 / SW
                step["path"] = f"M {-dx:.4f} 0 L 0 0 E"
                k = int(name.rsplit(" ", 1)[-1])
                step["start"] = round(start + 0.15 * k, 2)
            steps.append(step)
            if name == "Key icon: magnifier":
                steps.append(dict(idx=s["idx"], name=name, fx=GROW, dur=0.35, dir=None, bounce=False,
                                  start=round(start + 0.65, 2), emph=dict(size=115)))
        end = max((st["start"] + st["dur"] for st in steps), default=0)
        plans.append(dict(slide=i, steps=steps, anim_seconds=round(end, 2), tdur=base["tdur"]))
    json.dump(plans, open(out_json, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    for p in plans:
        print(p["slide"], "effects:", len(p["steps"]), "build time:", p["anim_seconds"], "s")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
