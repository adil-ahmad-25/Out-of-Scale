import sys, zipfile, re
from lxml import etree
W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
z = zipfile.ZipFile(sys.argv[1])
root = etree.fromstring(z.read("word/document.xml"))
body = root.find(W + "body")
def ptext(p):
    return "".join(t.text or "" for t in p.iter(W + "t", W + "tab")) if True else ""
def ptext(p):
    out = []
    for el in p.iter():
        if el.tag == W + "t": out.append(el.text or "")
        elif el.tag == W + "tab": out.append("\t")
        elif el.tag == W + "br": out.append("\n")
    return "".join(out)
for el in body:
    if el.tag == W + "p":
        st = el.find(f"{W}pPr/{W}pStyle")
        style = st.get(W + "val") if st is not None else ""
        num = el.find(f"{W}pPr/{W}numPr") is not None
        t = ptext(el).strip()
        if not t: continue
        pre = {"Heading1": "# ", "Heading2": "## ", "Heading3": "### ", "Title": "TITLE: ", "Subtitle": "SUB: "}.get(style, "")
        if not pre and style.lower().startswith("heading"): pre = "#### "
        print(pre + ("- " if num else "") + t)
    elif el.tag == W + "tbl":
        print("[TABLE]")
        for tr in el.iter(W + "tr"):
            cells = [" ".join(ptext(p).strip() for p in tc.iter(W + "p")).strip() for tc in tr.iter(W + "tc")]
            print("  | " + " | ".join(cells))
        print("[/TABLE]")
