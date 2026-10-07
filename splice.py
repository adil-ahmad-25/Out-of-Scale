b = open("build.py", encoding="utf-8").read()
new = open("section_new.py", encoding="utf-8").read()
a = b.index("# ---- game sections")
z = b.index("# ---- 20 Plan & Roadmap")
b = b[:a] + new + b[z:]
if "from content import" not in b:
    b = b.replace("import lib\n", "import lib\nfrom content import C1, C2, GLANCE, Sug\nfrom pptx.dml.color import RGBColor\n", 1)
if "def V(" not in b:
    b = b.replace("DOODLE_C = (8.95, 0.76)", '''SUG_STYLE = {"font": "hand", "color": "peri", "bold": False, "italic": False}


def V(v, style=None):
    """Runs for a content value; suggestions get a visible '(suggested)' tag."""
    runs = [(str(v), dict(style or {}))]
    if isinstance(v, Sug):
        runs.append(("  (suggested)", dict(SUG_STYLE)))
    return runs


DOODLE_C = (8.95, 0.76)''', 1)
b = b.replace("fill_tf(tf, [[(val, {})]],", "fill_tf(tf, [V(val)],")
open("build.py", "w", encoding="utf-8", newline="\n").write(b)
print("spliced")
