"""Check native atlas footprints and the original multitrack library."""
from pathlib import Path
import hashlib
import json

from PIL import Image, ImageChops
from make_crop_audio import describe
from make_crop08_audio import KEYS

ROOT=Path(__file__).resolve().parents[1]
ASSETS=ROOT/"Assets/Resources"
E=ROOT/"Evidence"
unit_path=ASSETS/"Crop07/Units.png"
map_path=ASSETS/"Cozy/Integrated.png"
new_path=ASSETS/"Crop08/MatureAccents.png"
audio=ASSETS/"Crop08/Audio"
old=ROOT.parent/"FarmCuisineDefense_CropDefense07/Assets/Resources"


def image(path):
    with Image.open(path) as source:
        return source.convert("RGBA")


def hash_file(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


old_units=image(unit_path)
variant=image(new_path)
assert variant.size==(320,256)
assert image(map_path).size==(960,540)
field=image(map_path).crop((264,118,456,214))
assert hashlib.sha256(field.tobytes()).hexdigest()=="5054218298cff68576dd729491d040d4b14880868858d0386b982b5bfc36a314"
assert hash_file(unit_path)=="30908dd97812cb6cb0c1ebaac905c4099712bc62dbf9d9ab826d3064f7b22203"
assert hash_file(ASSETS/"Crop07/Crop.png")=="0d4b95446bb454d4f5ca602d817a2a5a8bf3ed38b8162032ebbfcc79f74cc2d2"
if old.is_dir():
    assert hash_file(unit_path)==hash_file(old/"Crop07/Units.png")
    assert hash_file(ASSETS/"Crop07/Crop.png")==hash_file(old/"Crop07/Crop.png")
for kind in range(4):
    row=kind*3+2
    for pose in range(5):
        col=pose+5
        base=old_units.crop((col*64,row*64,(col+1)*64,(row+1)*64))
        accent=variant.crop((pose*64,kind*64,(pose+1)*64,(kind+1)*64))
        assert ImageChops.difference(base.getchannel("A"),accent.getchannel("A")).getbbox() is None
        assert ImageChops.difference(base,accent).getbbox(alpha_only=False) is not None

manifest=json.loads((E/"Audio/Crop08/Audio08.json").read_text(encoding="utf-8"))
for cue in KEYS:
    for alternate in range(2):
        assert describe(audio/f"{cue}_{alternate}.wav")==manifest[cue][alternate]
for stem in ("calm","surge"):
    assert describe(audio/f"{stem}.wav")==manifest[stem]
    assert manifest[stem]["duration"]==38.4 and manifest[stem]["channels"]==2

print("20 mature alpha masks, 2 invariant 07 atlases, native map and 20 new audio WAVs match.")
