"""Audit recorder evidence, authoring scale, and 08 strategy and economy traces."""
from array import array
from collections import Counter
import csv
from pathlib import Path
import hashlib
import json
import math
import re
import wave

ROOT=Path(__file__).resolve().parents[1]
E=ROOT/"Evidence"; R=E/"Runs"

def read(name):
    s=(R/name/"Player.log").read_text(encoding="utf-8",errors="replace")
    for value in ("GPU_CROP Direct3D11 NVIDIA","CAPTURE_CROP_DONE"):
        assert value in s,(name,value)
    assert "Exception:" not in s,name
    return s

def properties(line):
    return dict(re.findall(r"([A-Za-z_][A-Za-z_0-9]*)=([^ ]+)",line))

def records(s,name):
    return [properties(line) for line in s.splitlines() if line.startswith(name+" ")]

def need(s,*values):
    for value in values: assert value in s,value

preserved=0
for p in sorted(E.glob("Preserved-*.json")):
    for row in json.loads(p.read_text(encoding="utf-8-sig")):
        with open(row["Path"],"rb") as f:
            assert hashlib.file_digest(f,"sha256").hexdigest().upper()==row["Hash"],row["Path"]
        preserved+=1

configs=json.loads((ROOT/"Assets/Resources/Crop07/Rules.json").read_text(encoding="utf-8"))
assert configs["initial"]==80 and configs["cap"]==40 and len(configs["waves"])==6
capabilities={"shield","charge","pierce","burn"}

def play(name):
    s=read(name)
    results=records(s,"RESULT")
    scene=records(s,"CROP_MAP")[0]["id"]
    cues=records(s,"CUE")
    e=[r for r in cues if r["key"]=="reward"]
    d=[r for r in cues if r["key"]=="death" and int(r["kind"])>=12]
    assert len({(r["match"],r["id"]) for r in e})==len(e),name
    assert {(r["match"],r["id"]) for r in d}=={(r["match"],r["id"]) for r in e},name
    actual=records(s,"PRODUCE")
    assert all(int(r["allies"])<=40 for r in actual),name
    assert all(abs(float(r["x"]))<.3 for r in cues if r["key"]=="spawn"),name
    assert all(abs(float(r["x"])-23.3)<.3 for r in cues if r["key"]=="enemy"),name
    growth=records(s,"GROW")
    assert all(x["progress"].split("->")[0]==x["progress"].split("->")[1] for x in growth)
    plants=records(s,"PLANT")
    updates=records(s,"REPLACE")
    ticks=records(s,"PRIORITY")+records(s,"PRODUCTION_MODE")
    for result in results:
        m=result["match"]
        amount=lambda data,key:sum(int(r[key]) for r in data if r["match"]==m)
        earned=amount(e,"amount");spent=amount(plants+growth+updates,"cost");refund=amount(updates,"refund")
        assert (earned,spent,refund)==tuple(int(result[k]) for k in ("earned","spent","refunded")),(name,result)
        assert configs["initial"]+earned+refund-spent==int(result["leaf"]),name
        assert result["scene"]==scene,name
    layout=records(s,"FIELD_RESULT")
    bykey=Counter(x["key"] for x in cues)
    times=sorted((float(r["t"]) for r in plants+growth+updates+ticks if r["match"]=="1"))
    finish=float(results[0]["t"]) if results else (max(times) if times else 0)
    windows=[sum(a<=t<b for t in times) for a,b in ((0,130),(130,250),(250,460))]
    spans=[130,120,max(finish-250,.01)]
    quiet=[float(x["t"]) for x in cues if x["key"]=="wave"]
    finish_waves={int(x["amount"]):float(x["t"]) for x in cues if x["key"]=="wave_end"}
    wave_rows=[dict(wave=i+1,begin=t,finish=finish_waves.get(i+1)) for i,t in enumerate(quiet)]
    return dict(results=results,layout=layout,cues=dict(bykey),plants=plants,changes=updates,management=ticks,growth=growth,
      waves=wave_rows,cropImpact=records(s,"CROP_IMPACT"),firstProduced=float(actual[0]["t"]) if actual else None,
      stageKinds=sorted({f'{p["crop"]}:{p["tier"]}' for p in actual}),windows=windows,
      perMinute=[round(n*60/dur,2) for n,dur in zip(windows,spans)],
      maxInvestmentGap=round(max((b-a for a,b in zip([0]+times,times+[finish])),default=0),2),
      maxQuietWaveGap=round(max([0]+[quiet[i]-finish_waves[i] for i in range(1,len(quiet)) if i in finish_waves]),2))

plays={name:play(name) for name in ("strategy-a","strategy-b","adapt","defeat","runtime-qa")}
for name in ("strategy-a","strategy-b","adapt"):
    need(read(name),"UNLOCK match=1 wave=3 active=6","UNLOCK match=1 wave=5 active=8","POINTER route=ui id=resultDetails","CAP_WAIT")
    assert len(plays[name]["waves"])==6,(name,plays[name]["waves"])
assert all(plays[n]["results"][0]["win"]=="True" for n in ("strategy-a","strategy-b")),plays
assert plays["strategy-a"]["layout"]!=plays["strategy-b"]["layout"],plays
for captured, final in (("strategy-a","final-a"),("strategy-b","final-b")):
    expected=plays[captured]["results"]
    packed=records(read(final),"RESULT")
    assert [{k:v for k,v in r.items() if k!="scene"} for r in expected]==[
        {k:v for k,v in r.items() if k!="scene"} for r in packed],final
assert len(plays["strategy-a"]["stageKinds"])==12,plays["strategy-a"]["stageKinds"]
assert capabilities<=set(plays["strategy-a"]["cues"])|set(plays["strategy-b"]["cues"]),plays
need(read("adapt"),"REPLACE match=1","PRIORITY match=1","PRODUCTION_MODE match=1","id=replaceConfirm")
assert any(r["paused"]=="True" for r in plays["adapt"]["management"] if "paused" in r)
assert any(r["paused"]=="False" for r in plays["adapt"]["management"] if "paused" in r)
assert plays["defeat"]["results"][0]["win"]=="False"
need(read("defeat"),"next=2 leaf=0 plots=8_empty hp=100 units=0 shots=0 t=0.00","START match=2","PRODUCE match=2")

for name,scale in (("controls720",2),("controls1080",3),("controls1440",4)):
    s=read(name)
    need(s,f"view=640",f"scale={scale}","CAM_VIEW wheel","POINTER route=overview","PAUSE True","PAUSE False",
        "POINTER route=blocked-ui","PLANT match=1 slot=0","PLANT match=1 slot=1","REJECT")
    if name!="controls1080":need(s,"POINTER route=letterbox")
    assert sum(r["slot"]=="1" for r in records(s,"PLANT"))==1
for name in ("stress16","stress40"):
    need(read(name),"STRESS_DIAGNOSTIC","not_normal_play=true")
need(read("near"),"CAM_VIEW wheel native=320x180")

runtime=read("runtime-qa")
need(runtime,"hardware_muted=true","CROP_AUDIO_CAPTURE_END","PERFORMANCE denseFrames=")
with wave.open(str(R/"runtime-qa/Runtime.wav"),"rb") as wav:
    assert (wav.getframerate(),wav.getnchannels(),wav.getsampwidth())==(48000,2,2)
    count=wav.getnframes(); samples=array("h");samples.frombytes(wav.readframes(count))
    dt=count/48000
    peak=max(abs(max(samples)),abs(min(samples)))/32768
    rms=math.sqrt(sum(v*v for v in samples)/len(samples))/32768
    assert 200<dt<440 and .04<peak<.97 and rms>.001
    dropped=int(re.search(r"CROP_AUDIO_CAPTURE_END .* dropped=(\d+)",runtime).group(1))
    clipped=sum(abs(v)>=32767 for v in samples)
    assert not dropped and not clipped
    del samples
audio=dict(duration=dt,peak=peak,rms=rms,dropped=dropped,clipped=clipped,
  cueNames=sorted(set(re.findall(r"CROP_AUDIO_EVENT key=(\w+)",runtime))),
  performance=records(runtime,"PERFORMANCE"))
(E/"AudioRuntime08.json").write_text(json.dumps(audio,indent=2),encoding="utf-8")

matrix=json.loads((E/"Balance08.json").read_text(encoding="utf-8"))
assert all(sum(x["name"]==strategy for x in matrix)==3 for strategy in ("wide","line","rush","focus","adapt","carrot","wheat"))
assert len({r["layout"] for r in matrix if r["status"]=="WIN"})>=2
with (E/"Balance08.csv").open("w",newline="",encoding="utf-8-sig") as stream:
    fields="name variant status seconds layout hp kills earned spent refunded leaf produced waiting peak mean firstDeploy firstContact firstMature regions longestOrderGap longestQuietWaveGap".split()
    writer=csv.DictWriter(stream,fieldnames=fields,extrasaction="ignore")
    writer.writeheader();writer.writerows(matrix)

with (E/"GPU-Orders08.csv").open("w",newline="",encoding="utf-8-sig") as stream:
    fields="run command match slot crop from tier cost refund net progress waiting leaf paused priority t".split()
    writer=csv.DictWriter(stream,fieldnames=fields)
    writer.writeheader()
    for name in plays:
        source=read(name)
        for command in ("PLANT","GROW","REPLACE","PRIORITY","PRODUCTION_MODE"):
            for r in records(source,command):writer.writerow(dict(run=name,command=command,**r))

(E/"QA08.json").write_text(json.dumps(dict(preserved=preserved,plays=plays,audio=audio),indent=2,ensure_ascii=False),encoding="utf-8")
for name,data in plays.items():
    print(name,data["results"],data["windows"],data["maxInvestmentGap"],data["maxQuietWaveGap"])
print("Preserved",preserved,"Audio",audio)
