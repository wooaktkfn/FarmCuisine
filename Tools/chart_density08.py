"""Plot the paired fixed-step density measurements as a standalone evidence image."""
import json
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

root=Path(__file__).resolve().parents[1]/"Evidence"
with (root/"Baseline07/Density.json").open(encoding="utf-8-sig") as f:
    before=json.load(f)
with (root/"Density08.json").open(encoding="utf-8-sig") as f:
    after=json.load(f)
font_path="C:/Windows/Fonts/malgun.ttf"
title=ImageFont.truetype(font_path,32)
body=ImageFont.truetype(font_path,20)
small=ImageFont.truetype(font_path,17)
cream="#f5ead2"
ink="#25463c"
base_color="#b05a4e"
new_color="#4d875f"
paper="#fff9e8"

im=Image.new("RGB",(1080,554),cream)
d=ImageDraw.Draw(im)
d.text((40,29),"아군·적 내부의 몸통 지속 중첩 비교",font=title,fill=ink)
d.text((42,82),"동일 편성 및 규칙의 C# 밀집 진단 · 60Hz · 두 팀 발 위치 기준",font=small,fill=ink)
d.rectangle((43,119,62,138),fill=base_color)
d.text((69,113),"Crop Defense 07",font=small,fill=ink)
d.rectangle((255,119,274,138),fill=new_color)
d.text((281,113),"Crop Defense 08",font=small,fill=ink)
for i,(old,new) in enumerate(zip(before,after)):
    x=40+i*520
    d.rectangle((x,161,x+478,458),fill=paper)
    d.text((x+22,184),f"{old['teamSize']} 대 {old['teamSize']} · 최대 {new['maxConcurrent']}기",font=body,fill=ink)
    for j,team in enumerate(("ally","enemy")):
        y=234+j*103
        d.text((x+23,y),("아군" if team=="ally" else "적"),font=small,fill=ink)
        for k,(run,color) in enumerate(((old,base_color),(new,new_color))):
            pct=run[team]["persistentPct"]
            start=x+90
            yy=y+k*31
            d.rectangle((start,yy+6,start+315,yy+21),fill=cream)
            d.rectangle((start,yy+6,start+max(2,round(pct*48)),yy+21),fill=color)
            d.text((x+411,yy-2),f"{pct:.2f}%",font=small,fill=ink)
d.text((42,484),"몸통 반경 합의 65% 미만으로 18틱 연속 침범한 쌍의 틱 비율",font=small,fill=ink)
d.text((42,515),"06·07과 같은 스프라이트 크기 · GPU 시각 증거와 별도",font=small,fill=ink)
im.save(root/"Density-vs07.png")
