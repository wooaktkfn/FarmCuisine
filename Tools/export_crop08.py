"""Encode 08's real GPU capture frames and build labeled version comparisons."""
import argparse
import re
import subprocess
from pathlib import Path
from PIL import Image,ImageDraw,ImageFont
import imageio_ffmpeg

ROOT=Path(__file__).resolve().parents[1]
E=ROOT/"Evidence"
R=E/"Runs"
OLD=ROOT.parent/"FarmCuisineDefense_CropDefense07/Evidence/Runs"
V=E/"Videos"
V.mkdir(exist_ok=True)
F=imageio_ffmpeg.get_ffmpeg_exe()
N=["01_07_vs_08_Comparison","02_Combat_Formation_and_Abilities","03_Farm_Management_and_UI",
   "04_Full_Battle_Strategy_A","05_Full_Battle_Strategy_B","06_Defeat_Retry_and_Recovery"]
CODEC=["-c:v","libx264","-preset","veryfast","-crf","17","-pix_fmt","yuv420p","-threads","5","-movflags","+faststart"]

def ff(*args):
    subprocess.run([F,"-hide_banner","-loglevel","error",*map(str,args)],check=True)

def img(run,frame,base=R):
    return base/run/"Frames"/f"frame_{frame:05}.png"

def log(run):
    return (R/run/"Player.log").read_text(encoding="utf-8",errors="replace")

def first(run):
    return int(min((R/run/"Frames").glob("frame_*.png")).stem.split("_")[-1])

def clock(run,key,prefix="CUE"):
    p=fr"^{prefix} .*"+ (fr"key={key} " if key else "") +r".* t=([.\d]+)"
    match=re.search(p,log(run),re.M)
    return int((float(match.group(1))+1.22)*60) if match else None

def overlay(title):
    return r"drawtext=fontfile='C\:/Windows/Fonts/arial.ttf':text='"+title+"'"+":fontsize=19:fontcolor=0xfff2d0:box=1:boxcolor=0x293b3a:boxborderw=5:x=(w-tw)/2:y=h-26"

def chunk(run,dest,start=0,seconds=None,title="Inactive GPU | scripted actual input | 60 Hz 1x | audio separate"):
    start=max(first(run),start)
    args=["-y","-framerate",60,"-start_number",start,"-i",R/run/"Frames/frame_%05d.png"]
    if seconds is not None:args.extend(["-frames:v",round(60*seconds)])
    ff(*args,"-vf","scale=1280:720:flags=neighbor,"+overlay(title),*CODEC,dest)

def combine(index,sections,target):
    parts=[]
    for i,(run,start,seconds,title) in enumerate(sections):
        dest=V/f".crop08-{index}-{i}.mp4"
        chunk(run,dest,start,seconds,title);parts.append(dest)
    listing=V/f".crop08-{index}-concat.txt"
    listing.write_text("".join(f"file '{p.name}'\n" for p in parts),encoding="utf-8")
    ff("-y","-f","concat","-safe",0,"-i",listing,"-c","copy","-movflags","+faststart",target)
    for f in parts+[listing]:f.unlink()

def paired(target):
    # Nearest-neighbor isn't used on the paired combat crops: each unit keeps the same 6-pixel multiplier.
    old=OLD/"near-dist/Frames/frame_%05d.png"
    new=R/"near/Frames/frame_%05d.png"
    title=overlay("07 | Left          Matched 6x pixel scale  -  separate normal encounters          Right | 08")
    graph="[0:v]crop=640:480:640:300[l];[1:v]crop=640:480:640:300[r];[l][r]hstack,pad=1280:720:0:120:0x293b3a,"+title+"[v]"
    compare=V/".crop08-compare.mp4"
    ff("-y","-framerate",60,"-start_number",2320,"-i",old,"-framerate",60,"-start_number",2320,"-i",new,
       "-frames:v",480,"-filter_complex_threads",2,"-filter_complex",graph,"-map","[v]",*CODEC,compare)
    cuts=V/".crop08-baseline.mp4"
    still=E/"Stills/01-Baseline-Camera.png"
    ff("-y","-loop",1,"-framerate",60,"-i",still,"-t",4,"-vf","scale=1280:720:flags=neighbor",*CODEC,cuts)
    listing=V/".crop08-comparison-list.txt"
    listing.write_text(f"file '{cuts.name}'\nfile '{compare.name}'\n",encoding="utf-8")
    ff("-y","-f","concat","-safe",0,"-i",listing,"-c","copy","-movflags","+faststart",target)
    for f in (cuts,compare,listing):f.unlink()

def encode(index):
    dest=V/(N[index]+".mp4")
    if index==0:paired(dest)
    elif index==1:
        rows=[]
        for key in ("shield","charge","pierce","burn","telegraph"):
            at=clock("strategy-a",key)
            if at is not None:
                rows.append(("strategy-a",max(1,at-70),5,"Normal combat | "+key+" | 60 Hz | separate audio"))
        rows.append(("near",2320,8,"Close camera | normal combat"))
        rows.append(("stress40",520,6,"Diagnostic | controlled density | independent of normal play"))
        combine(index,rows,dest)
    elif index==2:
        rows=[("controls720",first("controls720"),14,"720p | click selection and world input guards")]
        for key in ("UNLOCK","REPLACE","PRIORITY","PRODUCTION_MODE"):
            at=clock("adapt",None,key)
            if at is not None:
                rows.append(("adapt",max(1,at-95),7,key+" | adaptive policy | normal input"))
        combine(index,rows,dest)
    else:
        run={3:"strategy-a",4:"strategy-b",5:"defeat"}[index]
        chunk(run,dest,title="1x normal rules | automated pointer and keys | 60 Hz | audio separate")
    ff("-i",dest,"-f","null","-")
    print(dest.name,dest.stat().st_size,flush=True)

if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("index",type=int)
    encode(p.parse_args().index-1)
