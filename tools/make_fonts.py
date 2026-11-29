# Makes Assets/Cooldown-Regular.ttf and Cooldown-SemiBold.ttf (static, Latin subset) from the Cooldown Sans variable font.
# python -I tools/make_fonts.py ../cooldown-font/fonts/Cooldown-Lab.ttf Assets
import sys
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset
src, out = sys.argv[1], sys.argv[2]
for wght, fam, fname in [(400, "Cooldown Sans", "Cooldown-Regular.ttf"), (600, "Cooldown Sans SemiBold", "Cooldown-SemiBold.ttf")]:
    f = TTFont(src)
    f = instancer.instantiateVariableFont(f, {"wght": wght, "XHGT": 547, "WOBL": 0})
    opts = subset.Options(); opts.layout_features = ["kern", "liga", "calt"]; opts.name_IDs = ["*"]; opts.name_languages = ["*"]; opts.notdef_outline = True
    s = subset.Subsetter(opts)
    s.populate(unicodes=list(range(0x20, 0x7F)) + list(range(0xA0, 0x180)) + [0x2013,0x2014,0x2018,0x2019,0x201C,0x201D,0x2022,0x2026,0x20AC,0x2122,0x2190,0x2191,0x2192,0x2193,0x25B4,0x25BE,0x2744,0x00D7])
    s.subset(f)
    n = f["name"]
    for rec in list(n.names):
        if rec.nameID in (1, 16): n.setName(fam, rec.nameID, rec.platformID, rec.platEncID, rec.langID)
        elif rec.nameID in (2, 17): n.setName("Regular", rec.nameID, rec.platformID, rec.platEncID, rec.langID)
        elif rec.nameID == 4: n.setName(fam, 4, rec.platformID, rec.platEncID, rec.langID)
        elif rec.nameID == 6: n.setName(fam.replace(" ", "") + "-Regular", 6, rec.platformID, rec.platEncID, rec.langID)
    for nid in (16, 17, 25):
        n.removeNames(nameID=nid)
    f["OS/2"].usWeightClass = 400 if wght == 400 else 400  # GDI: each file is its own family, Regular style
    f["OS/2"].fsSelection = (f["OS/2"].fsSelection & ~0b1100001) | 0b1000000
    f["head"].macStyle = 0
    # Windows (GDI) sizes lines from usWin*: fit them to the glyphs kept, not the full font, so text boxes stay compact.
    f["head"].recalc = True
    ymax = max(g.yMax for g in (f["glyf"][n] for n in f.getGlyphOrder()) if hasattr(g, "yMax") and g.numberOfContours != 0)
    ymin = min(g.yMin for g in (f["glyf"][n] for n in f.getGlyphOrder()) if hasattr(g, "yMin") and g.numberOfContours != 0)
    f["OS/2"].usWinAscent = max(ymax, f["hhea"].ascent)
    f["OS/2"].usWinDescent = max(-ymin, -f["hhea"].descent)
    print("win metrics", f["OS/2"].usWinAscent, f["OS/2"].usWinDescent)
    if "STAT" in f: del f["STAT"]
    f.save(out + "/" + fname)
    print(fname, len(open(out + "/" + fname, "rb").read()))
