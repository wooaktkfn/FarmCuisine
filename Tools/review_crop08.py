"""Build labeled panels from actual render frames and preserve the originals."""
import argparse
from pathlib import Path
from PIL import Image,ImageDraw,ImageFont
from export_crop08 import E,R,img,clock

OUT=E/"Stills";OUT.mkdir(exist_ok=True)
font=ImageFont.truetype("C:/Windows/Fonts/arial.ttf",16)

def board(name,panels):
    target=Image.new("RGB",(1296,390*((len(panels)+1)//2)+8),"#293b3a")
    draw=ImageDraw.Draw(target)
    for i,(label,source) in enumerate(panels):
        x=8+(i%2)*644;y=8+(i//2)*390
        with Image.open(source) as image:
            target.paste(image.convert("RGB").resize((640,360),Image.Resampling.NEAREST),(x,y))
        draw.text((x,y+364),label,fill="#fff0cc",font=font)
    target.save(OUT/f"{name}.png")

def shot(name,run,frame):
    with Image.open(img(run,frame)) as im:
        im.save(OUT/f"{name}.png")

board("01-Baseline-Camera",[
  ("07 actual 720p default, 1x world",E/"Baseline07/720p.png"),
  ("08 actual 720p default, 2x world",img("controls720",510)),
  ("07 native near 6x, normal fight",E/"Baseline07/near.png"),
  ("08 native near 6x, different normal fight",img("near",2440))])
board("02-Resolutions-and-Roster",[
  (f"{run[8:]}p  |  {title}",img(run,frame))
  for run in ("controls720","controls1080","controls1440")
  for title,frame in (("Preparation",30),("Management",510))])
for run in ("controls720","controls1080","controls1440"):
    shot(run+"-Ready",run,30)
    shot(run+"-Battle",run,510)
shot("Near-1080","near",2440)
shot("Ready-Overview-720","controls720",270)
board("03-Stress-and-Near",[
    ("16+16 diagnostic",img("stress16",790)),
    ("40+40 planned diagnostic",img("stress40",790)),
    ("Near normal fight",img("near",2440)),
    ("Next actual frame",img("near",2441))])
base=clock("defeat","base")
board("04-Defeat-and-Recovery",[
    ("Storage damage",img("defeat",base+18)),
    ("Defeat",img("defeat",3095)),
    ("Same-map preparation and reset",img("defeat",3180)),
    ("Replanted after retry",img("defeat",3400))])
if (R/"adapt/Run.json").exists():
    replace=clock("adapt",None,"REPLACE")
    hold=clock("adapt",None,"PRODUCTION_MODE")
    unlock=clock("adapt",None,"UNLOCK")
    priority=clock("adapt",None,"PRIORITY")
    board("05-Actual-Management",[
        ("Wave 3 unlock",img("adapt",unlock+30)),
        ("Replacement quote",img("adapt",replace-20)),
        ("Committed seed, progress reset",img("adapt",replace+20)),
        ("Priority",img("adapt",priority+20)),
        ("Paused plot",img("adapt",hold+50)),
        ("Adjacent paused sample",img("adapt",hold+51))])
if all((R/run/"Run.json").exists() for run in ("strategy-a","strategy-b")):
    abilities=[(k,clock("strategy-a",k)) for k in ("shield","charge","pierce","burn","telegraph")]
    board("06-Abilities-and-Results",[(kind,img("strategy-a",at+5)) for kind,at in abilities if at]+[
      ("Strategy A result",img("strategy-a",clock("strategy-a",None,"RESULT")+155)),
      ("Strategy B result",img("strategy-b",clock("strategy-b",None,"RESULT")+155))])
