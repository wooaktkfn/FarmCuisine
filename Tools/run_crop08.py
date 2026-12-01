"""Run Crop 07 on a noninteractive Windows desktop with a hardware renderer."""
import argparse
import json
import re
from pathlib import Path

from PIL import Image
from isolated_player import run

ROOT=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser()
parser.add_argument("name")
parser.add_argument("--mode", choices=("wide","focus","line","rush","adapt","carrot","wheat","defeat","camera","smoke","performance","gallery","close","stress16","stress40"), default="wide")
parser.add_argument("--size",choices=("1280x720","1920x1080","2560x1440"),default="1920x1080")
parser.add_argument("--seconds",type=int,default=425)
parser.add_argument("--ranges")
parser.add_argument("--stride",type=int,default=1)
parser.add_argument("--exe",type=Path,default=ROOT/"Build/Release/Honeybrook.exe")
parser.add_argument("--variant",type=int,default=0)
parser.add_argument("--dry",action="store_true")
parser.add_argument("--audio",action="store_true")
parser.add_argument("--realtime",action="store_true")
parser.add_argument("--expect",choices=("win","loss","either","none"),default="either")
opts=parser.parse_args()

out=ROOT/"Evidence"/"Runs"/opts.name
out.mkdir(parents=True,exist_ok=False)
frames=out/"Frames"
log=out/"Player.log"
width,height=map(int,opts.size.split("x"))
status=run(opts.exe,["-force-d3d11","-screen-fullscreen","0","-screen-width",width,"-screen-height",height,
              "-popupwindow","-logFile",log,"-cropCapture",opts.mode,frames,opts.seconds,opts.stride,"-cropVariant",opts.variant,
              *(["-cropRanges",opts.ranges] if opts.ranges else []),
              *(["-cropDry"] if opts.dry else []),
              *(["-cropAudioRealtime",out/"Runtime.wav"] if opts.audio else []),
              *(["-cropRealtime"] if opts.realtime else [])],timeout=1250)
content=log.read_text(encoding="utf-8",errors="replace")
assert status==0 and "GPU_CROP Direct3D11 NVIDIA" in content, content[-2000:]
assert "Exception:" not in content, tuple(x for x in content.splitlines() if "Exception:" in x)[:10]
assert "CAPTURE_CROP_DONE" in content, content[-2000:]
results=re.findall(r"^RESULT .*", content, re.M)
if opts.expect=="win":assert any("win=True" in x for x in results), results
if opts.expect=="loss":assert any("win=False" in x for x in results), results
if opts.expect=="either":assert results, content[-1000:]
files=sorted(frames.glob("frame_*.png"))
if not opts.dry:
    assert len(files)>3, len(files)
    ix=[int(p.stem.split("_")[-1]) for p in files]
    assert opts.ranges or all(b-a==opts.stride for a,b in zip(ix,ix[1:])), "Capture dropped a frame"
    for i in (0,len(files)//2,len(files)-1):
        with Image.open(files[i]) as image:
            assert image.size==(width,height) and image.convert("RGB").getcolors(64) is None
audio=(out/"Runtime.wav")
record=dict(mode=opts.mode,screen=opts.size,simulationHz=None if opts.realtime else 60,
    stride=opts.stride, ranges=opts.ranges, imageCount=len(files), audioBytes=audio.stat().st_size if audio.exists() else 0,
    results=results, completion=re.search(r"^CAPTURE_CROP_DONE .*",content,re.M).group(0))
(out/"Run.json").write_text(json.dumps(record,indent=2),encoding="utf-8")
print(json.dumps(record,ensure_ascii=False),flush=True)
