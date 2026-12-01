"""Inspect the retained game-only listener mix and chart key cue markers."""
from array import array
from pathlib import Path
import re
import wave
from PIL import Image,ImageDraw,ImageFont

E=Path(__file__).resolve().parents[1]/"Evidence"
root=E/"Runs/runtime-qa"
log=(root/"Player.log").read_text(encoding="utf-8",errors="replace")
with wave.open(str(root/"Runtime.wav"),"rb") as audio:
    total=audio.getnframes()
    duration=total/audio.getframerate()
    sr=audio.getframerate()
    samples=array("h")
    samples.frombytes(audio.readframes(total))
width,height=1480,365
plot=Image.new("RGB",(width,height),"#293b3a")
d=ImageDraw.Draw(plot); font=ImageFont.truetype("C:/Windows/Fonts/arial.ttf",17)
shift=28; midpoint=156; bins=width-2*shift
d.line((shift,midpoint,width-shift,midpoint),fill="#758577")
step=max(1,len(samples)//bins)
for i in range(bins):
    chunk=samples[step*i:step*(i+1)]
    high=max(abs(min(chunk)),abs(max(chunk)))*125/32767
    d.line((shift+i,midpoint-high,shift+i,midpoint+high),fill="#c9de9e")
d.text((shift,13),f"Crop Defense 08 | Actual Unity listener mix | {duration:.2f}s at {sr} Hz stereo",fill="#fff0cc",font=font)
markers={}
keys={"start","plant","unlock","replace","priority","hold","boss","shield","charge","pierce","burn","victory"}
for kind,when in re.findall(r"CROP_AUDIO_EVENT key=(\w+).*? t=([.\d]+)",log):
    if kind in keys:markers.setdefault(kind,float(when))
for i,(key,clock) in enumerate(sorted(markers.items(),key=lambda p:p[1])):
    x=shift+min(bins,int(clock/duration*bins))
    d.line((x,83,x,232),fill="#91a090")
    d.text((min(width-75,x+4),240+i%4*24),key,fill="#fff0cc",font=font)
d.text((shift,339),"Cue markers use the player's real-time log clock. Footage is exported separately.",fill="#b9c9ba",font=font)
plot.save(E/"Stills/08-Game-Mix-Waveform.png")
