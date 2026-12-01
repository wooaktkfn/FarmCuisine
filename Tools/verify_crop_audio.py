"""Verify synthesized assets, and optionally check a recorded game mix."""
import argparse
import array
import hashlib
import json
import math
import wave
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EVIDENCE = ROOT / "Evidence/Audio"
ASSETS = ROOT / "Assets/Resources/Crop07/Audio"


def metrics(path):
    with wave.open(str(path), "rb") as audio:
        frames = audio.getnframes()
        values = array.array("h", audio.readframes(frames))
        rate, channels = audio.getframerate(), audio.getnchannels()
    normalized = [value / 32767 for value in values]
    return dict(
        samples=len(values),
        frames=frames,
        sampleRate=rate,
        channels=channels,
        seconds=round(frames/rate, 4),
        peak=round(max((abs(value) for value in normalized), default=0), 5),
        rms=round(math.sqrt(sum(value*value for value in normalized) / max(1,len(values))), 5),
        clippedSamples=sum(abs(value) >= 32760 for value in values),
    )


def main():
    cli = argparse.ArgumentParser()
    cli.add_argument("--runtime", type=Path)
    cli.add_argument("--seconds", type=float)
    args = cli.parse_args()
    manifest = json.loads((EVIDENCE/"Original-Audio.json").read_text(encoding="utf-8"))
    source = {}
    for name, records in manifest.items():
        items = [(f"{name}_{i}.wav", record) for i, record in enumerate(records)] if isinstance(records, list) else [(f"{name}.wav", records)]
        for file, expected in items:
            path = ASSETS / file
            result = metrics(path)
            assert expected["sha256"] == hashlib.sha256(path.read_bytes()).hexdigest(), file
            assert expected["duration"] == result["seconds"], file
            assert expected["peak"] == result["peak"] and .03 <= result["peak"] < .99, file
            assert result["clippedSamples"] == 0 and result["rms"] > .005, file
            source[file] = result
        if isinstance(records, list):
            assert records[0]["sha256"] != records[1]["sha256"], name
    assert source["calm.wav"]["frames"] == source["surge.wav"]["frames"]
    output = dict(originalAssets=source)
    if args.runtime:
        mixed = metrics(args.runtime)
        assert mixed["peak"] > .01 and mixed["rms"] > .001, f"Silent runtime WAV: {mixed}"
        assert mixed["clippedSamples"] == 0, f"Clipped runtime WAV: {mixed}"
        if args.seconds is not None:
            assert math.isclose(mixed["seconds"], args.seconds, abs_tol=.040), mixed
        output["runtime"] = mixed
    (EVIDENCE/"Audio-QA.json").write_text(json.dumps(output,indent=2),encoding="utf-8")
    print(f"{len(source)} original WAVs passed PCM/peak/hash/variant checks.")
    if args.runtime:
        print(f"Runtime mix verified: {mixed}")


if __name__ == "__main__":
    main()
