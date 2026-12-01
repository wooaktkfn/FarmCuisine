"""Package the Windows player, editable source and review evidence."""
import argparse
import hashlib
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "Build"
E = ROOT / "Evidence"
OUT = ROOT / "Builds/CropDefense08"
OUT.mkdir(exist_ok=True, parents=True)
PREFIX = "FarmCuisineDefense-CropDefense08-"

def entries(paths):
    for p in paths:
        if not p.exists():
            raise FileNotFoundError(p)
        for f in (p.rglob("*") if p.is_dir() else (p,)):
            if f.is_file() and not f.name.startswith(("Probe-Runtime","Probe-Second")) and not any(x in ("__pycache__","obj","bin") or "DoNotShip" in x for x in f.parts):
                yield f

def write(name, paths, strip):
    target = OUT / (PREFIX+name+".zip")
    with ZipFile(target, "w", ZIP_DEFLATED, compresslevel=3) as archive:
        seen=set()
        for file in paths:
            local=file.relative_to(strip if file.is_relative_to(strip) else ROOT).as_posix()
            if local not in seen:
                seen.add(local);archive.write(file,local)
    with ZipFile(target) as archive:
        assert archive.testzip() is None, target
    print(name,len(seen),target.stat().st_size,flush=True)
    return target

p=argparse.ArgumentParser()
p.add_argument("part",choices=("windows","remaining"))
opts=p.parse_args()
if opts.part=="windows":
    release=BUILD/"Release"
    zip_path=write("Windows",entries([release,ROOT/"README.md"]),release)
    dest=BUILD/"ZipFinal08"
    dest.mkdir(exist_ok=False)
    with ZipFile(zip_path) as archive:
        assert archive.read("Honeybrook.exe")[:2]==b"MZ"
        archive.extractall(dest)
else:
    docs=[ROOT/x for x in ("README.md","Report.ko.md","ArtGuide.ko.md","RulesGuide.ko.md","AudioGuide.ko.md")]
    write("Unity-Source",entries([ROOT/x for x in ("Assets","ProjectSettings","Packages","Tools","BuildReset.ps1",".gitignore")]+
                                docs+[E/"Sprites/Direct06_Props_Reference.png",E/"CC0-Attribution.md",E/"Baseline07/Rules.json",E/"Baseline07/CropCombat.cs"]),ROOT)
    summary=[x for x in E.iterdir() if x.is_file()]
    runs=[p for folder in (E/"Runs").iterdir() for p in folder.iterdir() if p.is_file() and not (folder.name=="runtime" and p.name=="Runtime.wav")]
    proof=[E/"Videos",E/"Stills",E/"Sprites",E/"Audio/Crop08",E/"Audio/Events",E/"Baseline07",
           ROOT/"Assets/Resources/Crop08",ROOT/"Assets/Resources/Crop07/Rules.json",
           ROOT/"Assets/Resources/Cozy/Integrated.png",ROOT/"build-crop08.log"]
    write("VisualAudioEvidence",entries(summary+docs+proof+runs),ROOT)
    with (OUT/"SHA256SUMS.txt").open("w",encoding="utf-8") as hashes:
        for f in sorted(OUT.glob("*.zip")):
            with f.open("rb") as stream: value=hashlib.file_digest(stream,"sha256").hexdigest()
            hashes.write(f"{value}  {f.name}\n")
