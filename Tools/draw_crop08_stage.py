"""Preserve 07 sprites and paint a wider 08 combat yard and same-size ability accents."""
from pathlib import Path
import hashlib
import json
import math
import random

from PIL import Image, ImageDraw

from draw_crop07 import terrain, font

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "Assets/Resources"
OUT = ROOT / "Evidence/Sprites"
SOURCE = ASSETS / "Crop07/Units.png"
ROAD = "#c4b68b"
EDGE = "#9d9475"
SHOULDER = "#ac9f7b"
GRAIN = "#b9a97f"
HIGHLIGHT = "#d3c39b"


def make_map():
    """Use the prior flora/plots and retouch just the central earthwork."""
    art = terrain()
    pen = ImageDraw.Draw(art)
    rng = random.Random(8063)

    top = [(230,282),(250,264),(278,255),(330,253),(380,257),(440,254),(510,252),(565,256),
           (620,253),(675,252),(727,255),(786,252),(836,255),(881,252),(931,253),(959,251)]
    bottom = [(959,365),(914,367),(866,366),(824,370),(771,367),(717,370),(661,367),(606,369),
              (556,367),(500,366),(443,368),(384,368),(331,370),(282,367),(255,354),(235,334)]
    pen.polygon(top + bottom, fill=EDGE)
    inner_top = [(x + (2 if i < 2 else 0), y + (3 if i < 3 else 2)) for i,(x,y) in enumerate(top)]
    inner_bottom = [(x + (2 if i >= len(bottom)-2 else 0), y - (3 if i < len(bottom)-2 else 2))
                    for i,(x,y) in enumerate(bottom)]
    pen.polygon(inner_top + inner_bottom, fill=ROAD)

    # An irregular compacted yard rather than multiple rail-like lanes.
    for x,y in ((288,283),(390,344),(537,288),(644,332),(752,287),(823,351),(924,299)):
        ww,hh=rng.randrange(25,59),rng.randrange(8,21)
        pen.polygon([(x-ww,y+2),(x-ww//2,y-hh),(x+ww//2,y-hh//2),(x+ww,y+3),
                     (x+ww//3,y+hh),(x-ww//2,y+hh//2)],fill="#bfb087")
    sand = art.getpixel((555,310))
    soil = {(196,182,139),(191,176,135),sand}
    for _ in range(1330):
        x,y=rng.randrange(240,958),rng.randrange(255,367)
        if art.getpixel((x,y)) not in soil:
            continue
        extent=rng.choices((1,2,4,7,12),(36,28,25,7,4))[0]
        for xx in range(x,min(x+extent,960)):
            if art.getpixel((xx,y)) in soil:
                pen.point((xx,y),fill=rng.choice((GRAIN,HIGHLIGHT,HIGHLIGHT)))
    for x,y in ((449,262),(457,359),(486,263),(499,355),(825,265),(832,359),
                (865,261),(856,356),(866,267),(872,361)):
        pen.polygon([(x-5,y+1),(x-3,y-2),(x+4,y-2),(x+7,y),(x+3,y+2),(x-4,y+2)],fill="#969477")
        pen.line((x-2,y-1,x+4,y-1),fill="#c8bf9b")

    # Outline the center departure with standing slates outside the walking area.
    for x,y in ((455,245),(501,244),(455,377),(501,376)):
        pen.rectangle((x-3,y-7,x+2,y+1),fill="#878773")
        pen.rectangle((x-2,y-7,x+1,y-2),fill="#b6b79b")
        pen.line((x-2,y-7,x+1,y-7),fill="#d0c9a5")
        pen.line((x-4,y+2,x+4,y+2),fill="#77916b")
    # Border sentinels at x=23.3 world; their stumps sit outside all combat foot positions.
    for x,y in ((853,249),(853,372)):
        pen.polygon([(x-9,y+1),(x-7,y-9),(x-4,y-13),(x+5,y-14),(x+9,y-8),(x+8,y+1)],fill="#7c795f")
        pen.polygon([(x-6,y-2),(x-5,y-9),(x-3,y-11),(x+4,y-12),(x+7,y-7),(x+5,y)],fill="#9d9879")
        pen.line((x-3,y-10,x+4,y-11),fill="#c3b589")
        pen.rectangle((x-1,y-5,x+1,y-4),fill="#b77e57")
    pen.line((856,256,862,256),fill="#947e64")
    pen.line((856,364,864,364),fill="#947e64")
    return art


def accents():
    original = Image.open(SOURCE).convert("RGBA")
    palette = ["#fae397","#ffd08b","#fceeaa","#ffae7c"]
    atlas = Image.new("RGBA",(5*64,4*64))
    all_frames = []
    for k in range(4):
        frames=[]
        for pose in range(5):
            row=k*3+2
            col=5+pose
            sprite=original.crop((col*64,row*64,(col+1)*64,(row+1)*64))
            px=sprite.load()
            bounds=sprite.getbbox()
            rng=random.Random(8890+k*160+pose)
            cx=bounds[2] - (4 if k in (1,2,3) else 6)
            cy=(bounds[1]+bounds[3])//2
            for dy in range(-7,7):
                for dx in range(-8,4):
                    x,y=cx+dx,cy+dy
                    if not (0<=x<64 and 0<=y<64 and px[x,y][3]):
                        continue
                    color=px[x,y]
                    glint=abs(dy+dx*(0 if k==0 else .5))<1.9
                    striped=abs(dy-dx*(.65 if k%2 else -.5))<1.8
                    if max(color[:3])-min(color[:3])<14 or sum(color[:3])<225:
                        continue
                    if (glint or pose==2 and striped) and rng.random()<.56:
                        lum=(.48 if pose==2 else .28)
                        accent=Image.new("RGB",(1,1),palette[k]).getpixel((0,0))
                        px[x,y]=tuple(round((1-lum)*color[i]+lum*accent[i]) for i in range(3))+(255,)
            assert sprite.getbbox()==bounds
            atlas.paste(sprite,(pose*64,k*64))
            frames.append(sprite)
        all_frames.append(frames)
    return atlas,all_frames


def preview(road, frames):
    board=Image.new("RGB",(1116,490),"#e8d7b1")
    draw=ImageDraw.Draw(board)
    draw.text((24,16),"CROP DEFENSE 08    /    NATIVE PIXELS",font=font(26),fill="#304b45")
    board.paste(road.crop((238,80,880,392)),(22,74))
    names=("Potato shield","Carrot charge","Wheat pierce","Pepper burn")
    gif=[]
    for pose in range(5):
        shot=board.copy()
        ink=ImageDraw.Draw(shot)
        for k,name in enumerate(names):
            x=722+(k%2)*192
            y=96+(k//2)*180
            ink.rectangle((x-16,y-8,x+160,y+152),fill="#ccd1a5")
            sprite=frames[k][pose].resize((192,192),Image.Resampling.NEAREST)
            shot.paste(sprite,(x-30,y-36),sprite)
            ink.text((x,y+125),name,font=font(20),fill="#304b45")
        gif.append(shot)
    gif[2].save(OUT/"Crop08-Mature-Preview.png",optimize=True)
    gif[0].save(OUT/"Crop08-Mature-Preview.gif",save_all=True,append_images=gif[1:],duration=[140,140,75,90,130],loop=0)


def main():
    OUT.mkdir(parents=True,exist_ok=True)
    out=ASSETS/"Crop08"
    out.mkdir(parents=True,exist_ok=True)
    road=make_map()
    road.save(ASSETS/"Cozy/Integrated.png",optimize=True)
    road.save(OUT/"Crop08-Integrated-960x540.png",optimize=True)
    atlas,frames=accents()
    atlas.save(out/"MatureAccents.png",optimize=True)
    preview(road,frames)
    manifest={
        "map_size":road.size,"ppu":16,"default_camera":(640,360),"lane_center_y":-2.5,
        "lane_body_half_depth":3.55,"unchanged_sprite_cells":True,"mature_attack_accent_cells":20,
        "source_body_atlas_sha256":hashlib.sha256(SOURCE.read_bytes()).hexdigest(),
    }
    (OUT/"Crop08-VisualManifest.json").write_text(json.dumps(manifest,indent=2),encoding="utf-8")


if __name__=="__main__":
    main()
