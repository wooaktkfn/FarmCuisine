"""Compare adjacent decoded video frames and validate the final 720p exports."""
from io import BytesIO
from PIL import Image,ImageDraw,ImageFont
import re
import subprocess
from export_crop08 import F,V,E,N

at=((2.5,6.7),(9.0,29.0),(17.0,29.0),(28.0,363.0),(28.0,360.9),(49.0,58.0))
board=Image.new("RGB",(1305,1260),"#293b3a")
draw=ImageDraw.Draw(board);font=ImageFont.truetype("C:/Windows/Fonts/arial.ttf",15)
for row,(name,times) in enumerate(zip(N,at)):
    path=V/(name+".mp4")
    probe=subprocess.run([F,"-hide_banner","-i",str(path)],capture_output=True,text=True).stderr
    assert re.search(r"1280x720.*\b60 fps\b",probe),probe
    h,m,s=re.search(r"Duration: (\d+):(\d+):([.\d]+)",probe).groups()
    duration=int(h)*3600+int(m)*60+float(s)
    if row in (3,4):assert 355<duration<386
    print(name,f"{duration:.2f}s",flush=True)
    for i,t in enumerate((times[0],times[0]+1/60,times[1],times[1]+1/60)):
        data=subprocess.check_output([F,"-hide_banner","-loglevel","error","-ss",f"{t:.6f}","-i",str(path),
            "-frames:v","1","-vf","scale=316:178","-threads","1","-c:v","png","-f","image2pipe","-"])
        with Image.open(BytesIO(data)) as image:
            board.paste(image,(7+i*324,7+row*207))
        draw.text((7+i*324,189+row*207),f"{row+1:02}  {t:.3f}s",fill="#fff3d3",font=font)
board.save(E/"Stills/07-Encoded-Video-Frames.png")
