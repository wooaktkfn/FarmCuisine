"""Draw the original Crop Defense 11 attack poses, wheat kernels and release sounds."""

import argparse
import io
import random
import tempfile
import uuid
from pathlib import Path

from PIL import Image, ImageDraw

from draw_crop07 import ALLIES, CELL, HERB, INK, LEAF, LIGHT, PALETTES, PIVOT, SCALE, Brush, canvas
from make_crop_audio import add, buffer, describe, pcm_write, texture, tone


ROOT = Path(__file__).resolve().parents[1]
RES = ROOT / "Assets/Resources"
ROLE_NAMES = ("potato", "carrot", "wheat", "pepper")
WARM = "#ffb562"
BRASS = "#d49354"
RED = "#b94b3f"
HOT = "#fc8652"

# Each row describes windup, loaded, release, recoil, and return. Foot height stays fixed.
BODY = (
    ((-1, .99, 1.02), (-2, 1.07, .79), (2, 1.06, 1.05), (1, 1.01, .91), (0, 1, .99)),
    ((-1, .94, 1.02), (-2, 1.00, .84), (2, 1.10, .99), (1, 1.04, .88), (0, 1, .99)),
    ((-1, .96, 1.03), (-2, 1.00, .85), (1, 1.02, 1.11), (-1, .93, .92), (0, 1.00, .99)),
    ((-1, .91, 1.07), (-2, 1.06, .81), (1, 1.10, 1.02), (-1, 1.02, .88), (0, 1.00, .99)),
)


def potato_arm(brush, tier, pose):
    outer, dark, local, light = PALETTES[0]
    reach = (9, 8, 13 + tier * 2, 12, 9)[pose]
    high = (-14, -17, -12, -10, -12)[pose]
    height = 4 + tier
    brush.poly(((5, -10), (reach - 2, high - 1), (reach, high - 2), (reach + 3, high),
                (reach + 3, high + height - 2), (reach, high + height), (6, -7)), outer)
    brush.poly(((reach - 2, high), (reach, high - 1), (reach + 2, high),
                (reach + 2, high + height - 3), (reach - 2, high + height - 2)), local)
    brush.line(((reach - 2, high + 1), (reach, high), (reach + 1, high + 1)), light)
    if tier >= 1:
        brush.line(((reach - 2, high + height - 1), (reach + 2, high + height - 2)), dark)
    if tier == 2:
        brush.line(((reach - 2, high + 2), (reach - 1, high), (reach + 1, high)), LIGHT)


def carrot_root(brush, tier, pose):
    # Shaped root extends along the owned attack direction with no second actor or projectile.
    reach = (8, 7, 14 + tier * 2, 10 + tier, 8)[pose]
    point_y = (-9, -18, -12, -8, -8)[pose]
    outer, dark, local, light = PALETTES[1]
    brush.poly(((3, -11), (reach - 3, point_y - 2), (reach + 2, point_y),
                (reach - 2, point_y + 2), (4, -7)), outer)
    brush.line(((5, -10), (reach - 3, point_y - 1), (reach, point_y)), light, 2 if tier else 1)
    brush.line(((5, -8), (reach - 2, point_y + 1)), local)
    if tier >= 1:
        brush.line(((reach - 5, point_y), (reach - 4, point_y + 1)), dark)
    if tier == 2 and pose in (1, 2):
        brush.line(((-5, -16), (-2, -14), (1, -13)), WARM)


def wheat_launch(brush, tier, pose):
    # Windup holds grain next to the arm. The real CropShot owns the airborne grain.
    hand = ((5, -11), (5, -15), (12 + tier, -12), (8, -10), (5, -9))[pose]
    brush.line(((1, -8), (5, -10), hand), LEAF, 2)
    brush.line(((hand[0] - 1, hand[1] + 1), hand), HERB, 2 if tier else 1)
    if pose < 2:
        x, y = hand
        brush.poly(((x - 1, y), (x, y - 2 - tier), (x + 3, y - 2), (x + 2, y + 1)), BRASS)
        brush.line(((x, y - 1), (x + 2, y - 2)), LIGHT)
    elif pose == 2:
        brush.dot(hand, LIGHT)


def pepper_breath(brush, tier, pose):
    # A small hot throat belongs to the sprite. The instantaneous plume is rendered from the cue.
    x = (5, 5, 11, 8, 5)[pose]
    y = (-10, -10, -10, -8, -9)[pose]
    brush.poly(((x - 3, y - 1), (x - 1, y - 3), (x + 2, y - 1), (x + 1, y + 2),
                (x - 3, y + 2)), "#813c45")
    brush.line(((x - 2, y), (x + 1, y - 1)), HOT)
    if pose in (1, 2):
        brush.dot((x + 1, y), LIGHT)
    if tier >= 1 and pose in (1, 2, 3):
        brush.line(((x - 6, y - 1), (x - 4, y - 3), (x - 3, y - 2)), WARM)
    if tier == 2 and pose == 2:
        brush.line(((x - 5, y + 3), (x - 3, y + 2), (x - 1, y + 2)), HOT)


def pose_atlas():
    accents = (potato_arm, carrot_root, wheat_launch, pepper_breath)
    atlas = Image.new("RGBA", (CELL * 5, CELL * 12))
    identities = set()
    for crop, draw_body in enumerate(ALLIES):
        for tier, (sx, sy) in enumerate(SCALE[crop]):
            for pose, (shift, wide, stretch) in enumerate(BODY[crop]):
                frame = canvas()
                x = PIVOT[0] + shift
                brush = Brush(frame, x, PIVOT[1], sx * wide, sy * stretch)
                draw_body(brush, tier, -1, 0)
                accents[crop](brush, tier, pose)
                left, top, right, bottom = frame.getbbox()
                assert 0 < left < right < CELL and 0 < top < bottom == PIVOT[1] + 1
                assert set(frame.getchannel("A").tobytes()) == {0, 255}
                identities.add(frame.tobytes())
                atlas.paste(frame, (CELL * pose, CELL * (crop * 3 + tier)))
    assert len(identities) == 60, "All twelve attacks must have five distinct poses"
    return atlas


def attack_icons():
    atlas = Image.new("RGBA", (64, 16))
    brush = ImageDraw.Draw(atlas)
    for tier in range(3):
        base = 16 * tier
        rear, tip = base + 5 - tier, base + 10 + tier
        brush.polygon(((rear, 8), (rear + 2, 6), (tip - 2, 6), (tip, 7), (tip - 2, 9), (rear + 2, 9)), INK)
        brush.line(((rear + 1, 8), (tip - 3, 8)), WARM)
        brush.line(((rear + 2, 7), (tip - 1, 7)), LIGHT)
        if tier == 2:
            brush.point((rear, 8), "#91a46b")
    brush.polygon(((53, 10), (52, 7), (55, 3), (56, 6), (59, 5), (60, 9), (59, 11), (55, 12)), RED)
    brush.polygon(((54, 10), (54, 7), (55, 6), (57, 8), (59, 7), (58, 10), (56, 11)), HOT)
    brush.line(((55, 10), (56, 8), (57, 10)), LIGHT)
    return atlas


def release(name, take):
    rng = random.Random(f"crop11-{name}-{take}")
    tune = .96 + .08 * take
    if name == "potato":
        out = buffer(.15)
        add(out, 0, tone(183 * tune, .13, .44, end=91, decay=6, partials=(1, .31, .10)))
        add(out, 0, texture(rng, .065, .29, low=.18, high=.40, tail=7))
    elif name == "carrot":
        out = buffer(.15)
        add(out, 0, texture(rng, .105, .47, low=.08, high=.81, attack=.013, tail=4))
        add(out, .021, tone(843 * tune, .081, .29, end=361, decay=8))
    elif name == "wheat":
        out = buffer(.15)
        add(out, 0, tone(626 * tune, .115, .33, end=434, decay=6, partials=(1, .52, .23)))
        add(out, .011, tone(1156 * tune, .084, .23, end=852, decay=6))
    else:
        out = buffer(.22)
        add(out, 0, texture(rng, .19, .48, low=.11, high=.76, attack=.021, tail=4))
        add(out, .013, tone(392 * tune, .16, .28, end=173, decay=6, partials=(1, .38, .18)))
        add(out, .031, texture(rng, .10, .16, high=.81, attack=.008, tail=6))
    return out


def importer(original, filename):
    directory = original.read_text(encoding="utf-8").splitlines()
    guid = uuid.uuid5(uuid.NAMESPACE_URL, f"FarmCuisine/CropDefense11/{filename}").hex
    directory[1] = "guid: " + guid
    return ("\n".join(directory) + "\n").encode()


def png_bytes(image):
    output = io.BytesIO()
    image.save(output, format="PNG", optimize=True)
    return output.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="verify shipped asset bytes without changing them")
    options = parser.parse_args()
    assets = RES / "Crop07"

    def write(relative, contents):
        path = assets / relative
        if options.check:
            assert path.read_bytes() == contents, f"Unexpected generated asset bytes: {relative}"
        else:
            path.write_bytes(contents)

    for name, image in (("AttackPoses.png", pose_atlas()), ("AttackIcons.png", attack_icons())):
        write(name, png_bytes(image))
        write(name + ".meta", importer(assets / "Units.png.meta", name))

    with tempfile.TemporaryDirectory(prefix="crop11-attack-audio-") as root:
        for name in ROLE_NAMES:
            for take in range(2):
                filename = f"attack_{name}_{take}.wav"
                sound = Path(root) / filename
                pcm_write(sound, [release(name, take)])
                stats = describe(sound)
                assert .08 < stats["peak"] < .90 and stats["channels"] == 1
                write("Audio/" + filename, sound.read_bytes())
                write("Audio/" + filename + ".meta", importer(assets / "Audio/melee_0.wav.meta", filename))
    print("Verified 60 original attack poses, 3 true wheat kernels, and 8 original release samples")


if __name__ == "__main__":
    main()
