import re, sys, zipfile, shutil
src, dst = sys.argv[1], sys.argv[2]
MORPH = ('<mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">'
         '<mc:Choice xmlns:p159="http://schemas.microsoft.com/office/powerpoint/2015/09/main" Requires="p159">'
         '<p:transition xmlns:p14="http://schemas.microsoft.com/office/powerpoint/2010/main" spd="slow" p14:dur="700">'
         '<p159:morph option="byObject"/></p:transition></mc:Choice>'
         '<mc:Fallback><p:transition spd="slow"><p:fade/></p:transition></mc:Fallback></mc:AlternateContent>')
zin = zipfile.ZipFile(src)
zout = zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED)
n = 0
for item in zin.infolist():
    data = zin.read(item.filename)
    if re.match(r"ppt/slides/slide\d+\.xml$", item.filename):
        x = data.decode("utf-8")
        x2, k = re.subn(r'<mc:AlternateContent xmlns:mc="[^"]+"><mc:Choice [^>]*Requires="p15"><p:transition[^>]*><p15:prstTrans prst="origami"/></p:transition></mc:Choice><mc:Fallback>.*?</mc:Fallback></mc:AlternateContent>', MORPH, x, flags=re.S)
        n += k
        data = x2.encode("utf-8")
    zout.writestr(item, data)
zout.close()
print("morph transitions written:", n)
