"""Extract loops from the recorded normal battle around actual ability cues."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
from export_crop08 import E,img,clock
out=E/"Stills/AbilityGIF"
out.mkdir(parents=True,exist_ok=True)
face=ImageFont.truetype("C:/Windows/Fonts/arial.ttf",18)
for key in ("shield","charge","pierce","burn","telegraph"):
    hit=clock("strategy-a",key)
    if hit is None:continue
    cells=[]
    for n in range(max(1,hit-21),hit+52,3):
        with Image.open(img("strategy-a",n)) as frame:
            surface=frame.convert("RGB").crop((640,220,1280,612))
            d=ImageDraw.Draw(surface);d.rectangle((8,8,207,32),fill="#293b3a")
            d.text((14,10),key+"  /  actual cue",fill="#fff1c9",font=face)
            cells.append(surface.quantize(colors=128))
    cells[0].save(out/(key+".gif"),save_all=True,append_images=cells[1:],duration=50,loop=0,optimize=True)
