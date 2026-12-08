# Builds index.html (one self-contained file) from data/rooms.json and the baked pictures that
# Tools > Out of Scale > Lighting > Room Sim > Export writes. Run: python -I build.py  (from this folder or any)
import base64, json, os, sys

here = os.path.dirname(os.path.abspath(__file__))
rooms = json.load(open(os.path.join(here, "data", "rooms.json"), encoding="utf-8"))["rooms"]
for r in rooms:
    for v in r["views"]:
        for k in ("lampsImg", "fillImg"):
            with open(os.path.join(here, v[k]), "rb") as f:
                v[k] = "data:image/png;base64," + base64.b64encode(f.read()).decode("ascii")

tpl = open(os.path.join(here, "template.html"), encoding="utf-8").read()
out = tpl.replace("/*ROOMS*/[]", json.dumps(rooms))
open(os.path.join(here, "index.html"), "w", encoding="utf-8").write(out)
print("wrote index.html", round(len(out) / 1e6, 1), "MB,", len(rooms), "rooms")
