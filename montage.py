import sys, glob, os
from PIL import Image, ImageDraw
d, out, cols = sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv)>3 else 3
start = int(sys.argv[4]) if len(sys.argv)>4 else 0
count = int(sys.argv[5]) if len(sys.argv)>5 else 999
files = sorted(glob.glob(os.path.join(d, "*.png")))[start:start+count]
tw = 640
ims = []
for f in files:
    im = Image.open(f).convert("RGB"); im = im.resize((tw, int(tw*im.height/im.width)))
    ims.append((os.path.basename(f), im))
th = ims[0][1].height
rows = (len(ims)+cols-1)//cols
sheet = Image.new("RGB", (cols*(tw+10)+10, rows*(th+30)+10), "white")
dr = ImageDraw.Draw(sheet)
for k,(n,im) in enumerate(ims):
    x = 10 + (k%cols)*(tw+10); y = 10 + (k//cols)*(th+30)
    dr.text((x, y), n, fill="red"); sheet.paste(im, (x, y+18))
sheet.save(out, quality=85); print(out)
