"""Synthesize the original Crop Defense 07 audio set without external samples."""
import array
import hashlib
import json
import math
import random
import wave
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
GAME = ROOT / "Assets/Resources/Crop07/Audio"
EVIDENCE = ROOT / "Evidence/Audio"
RATE = 32000
TAU = 2 * math.pi


def buffer(seconds):
    return [0.0] * round(seconds * RATE)


def add(target, at, note):
    offset = round(at * RATE)
    for i, value in enumerate(note):
        target[(i + offset) % len(target)] += value


def tone(hz, seconds, gain, *, end=None, attack=.006, decay=5, partials=(1, .21, .08), wobble=0):
    out = []
    phase = 0.
    for i in range(round(seconds * RATE)):
        t = i / RATE
        x = t / seconds
        f = hz if end is None else hz * (end / hz) ** x
        phase += TAU * f * (1 + wobble * math.sin(TAU * 4 * t)) / RATE
        env = min(t / attack, 1.) * math.exp(-decay * x) * min((1 - x) * 8, 1)
        out.append(gain * env * sum(amplitude * math.sin((j + 1) * phase)
                                    for j, amplitude in enumerate(partials)))
    return out


def texture(rng, seconds, gain, *, tail=6, low=.06, high=.42, attack=.004):
    a = b = 0.
    out = []
    for i in range(round(seconds * RATE)):
        t = i / RATE
        x = t / seconds
        white = rng.uniform(-1, 1)
        a += low * (white - a)
        b += high * (white - b)
        env = min(t / attack, 1.) * math.exp(-tail * x) * min((1 - x) * 8, 1)
        out.append(gain * (b - a) * env)
    return out


def bell(hz, seconds, gain):
    out = []
    for i in range(round(seconds * RATE)):
        t = i / RATE
        x = t / seconds
        env = min(t / .003, 1.) * min((1 - x) * 6, 1)
        clear = math.sin(TAU * hz * t) * math.exp(-4.5 * x)
        bright = math.sin(TAU * hz * 2.35 * t) * math.exp(-9 * x) * .30
        out.append(gain * env * (clear + bright))
    return out


def grain(target, rng, times, gain, bands=(.06, .45)):
    for when in times:
        add(target, when, texture(rng, rng.uniform(.045, .10), gain * rng.uniform(.65, 1.0),
                                  low=bands[0], high=bands[1]))


def motif(target, melody, beat, gain, length=.30, timber=bell):
    for i, hz in enumerate(melody):
        if hz:
            add(target, i * beat, timber(hz, length, gain * (1 if i == 0 else .78)))


def fx(key, variant):
    rng = random.Random(f"crop-defense-07-{key}-{variant}")
    duration = dict(start=.61,select=.10,plant=.27,reject=.24,grow2=.55,grow3=.83,
                    harvest=.23,spawn=.25,melee=.18,ranged=.18,splash=.36,hit=.13,
                    death=.34,reward=.31,base=.62,wave=.72,boss=1.03,victory=1.48,
                    defeat=1.22,ui=.16,wood=.12,shell=.16,whiff=.14)
    out = buffer(duration[key])
    drift = rng.uniform(.97, 1.03)

    def thud(hz, at, seconds, gain, floor):
        add(out, at, tone(hz * drift, seconds, gain, end=floor, decay=5, partials=(1, .24, .06)))

    def flutter(seconds, gain, low, high):
        add(out, 0, texture(rng, seconds, gain, low=low, high=high, attack=.018))

    if key == "select":
        motif(out, [777 * drift], .02, .28, .08)
    elif key == "ui":
        motif(out, [392 * drift, 550 * drift], .044, .28, .10)
    elif key == "reject":
        thud(327, 0, .13, .27, 249)
        thud(225, .082, .14, .18, 164)
    elif key == "plant":
        thud(142, .011, .15, .36, 88)
        grain(out, rng, (.005, .033, .057, .085, .131), .64, (.05, .31))
    elif key in ("grow2", "grow3"):
        notes = [330, 440, 554, 660] if key == "grow2" else [294, 392, 494, 587, 784, 880]
        motif(out, [n * drift for n in notes], .067, .27, .28 if key == "grow2" else .43)
        flutter(.24, .38, .16, .70)
        if key == "grow3":
            add(out, .22, tone(294, .50, .14, partials=(1, .13, .10), attack=.03))
    elif key == "harvest":
        grain(out, rng, (.0, .038, .083, .12), .56, (.14, .55))
        thud(345, .019, .137, .33, 174)
    elif key == "spawn":
        add(out, 0, tone(111 * drift, .18, .31, end=280, partials=(1, .25, .16), decay=3))
        add(out, .061, bell(510 * drift, .16, .19))
    elif key == "melee":
        flutter(.083, .74, .075, .64)
        thud(143, .024, .147, .45, 75)
    elif key == "ranged":
        flutter(.12, .58, .19, .77)
        add(out, .016, tone(661 * drift, .129, .34, end=1090, decay=4, partials=(1,.10)))
    elif key == "splash":
        thud(94, .0, .24, .64, 48)
        grain(out, rng, (.0, .038, .093, .144,.205,.256), .80, (.08, .75))
        add(out, .012, tone(322 * drift, .20, .28, end=106, partials=(1,.20,.33)))
    elif key in ("hit", "wood", "shell"):
        if key == "hit":
            thud(204, .003, .105, .43, 126)
            flutter(.068, .45, .10, .63)
        elif key == "wood":
            thud(135, .0, .109, .54, 72)
            flutter(.083, .37, .04, .26)
        else:
            add(out, .002, bell(899 * drift, .115, .28))
            flutter(.097, .69, .20, .72)
    elif key == "whiff":
        flutter(.11, .53, .09, .51)
    elif key == "death":
        thud(116, .04, .22, .37, 46)
        grain(out, rng, (.0,.05,.115,.186,.235), .52, (.15, .48))
    elif key == "reward":
        motif(out, [849 * drift,1070 * drift,1269 * drift], .040,.36,.21)
    elif key in ("wave", "boss", "base"):
        if key == "base":
            thud(112, 0, .19, .45, 55)
            flutter(.18,.52,.045,.5)
            for i, hz in enumerate((299,250)):
                add(out,.075+i*.14,tone(hz * drift,.22,.39,attack=.024,decay=3,partials=(1,.29,.24)))
        elif key == "wave":
            for i, hz in enumerate((294, 294, 440)):
                add(out,i*.145,tone(hz*drift,.32,.29,attack=.025,decay=2.8,partials=(1,.34,.13,.05)))
        else:
            thud(78, .0, .75, .40, 43)
            for i, hz in enumerate((164,147,110)):
                add(out,i*.21,tone(hz*drift,.60,.40,attack=.027,decay=2.8,partials=(1,.25,.27,.08),wobble=.014))
    else:
        notes = {"start": (329, 440, 587),
                 "victory": (392, 494, 587, 784, 988),
                 "defeat": (440, 392, 311, 196)}[key]
        motif(out, [note * drift for note in notes], .105 if key == "start" else .14, .36, .32 if key == "start" else .72)
        if key != "start":
            for j, hz in enumerate((196,294,392) if key == "victory" else (130,156,196)):
                add(out,.31+j*.035,tone(hz*drift, .77,.18,attack=.04,decay=2,partials=(1,.24,.10)))
    return out


# Eight 2.4-second bars. Both layers use the same harmony and start in sync.
def score():
    rng = random.Random("crop-defense-07-score")
    pace = .60
    beds = []
    for _ in range(2):
        beds.append([buffer(pace * 4 * 8), buffer(pace * 4 * 8)])
    bars = [(48,55,60,64,67),(45,52,57,60,64),(41,48,53,57,60),(43,50,55,59,62),
            (48,55,60,64,67),(45,52,57,60,64),(41,48,53,57,60),(43,50,55,59,62)]
    lead = [(72,76,79),(76,74,72),(69,72,74),(71,74,67),(72,76,84),(79,76,72),(69,72,77),(74,71,67)]

    def freq(midi):
        return 440 * 2 ** ((midi - 69) / 12)

    def stereo(pair, at, sound, left):
        add(pair[0], at, [v * (.65 + .35 * left) for v in sound])
        add(pair[1], at + .012, [v * (1 - .35 * left) for v in sound])

    for i, harmony in enumerate(bars):
        t = i * pace * 4
        for j, note in enumerate(harmony):
            stereo(beds[0], t + j * pace * .49, tone(freq(note), 1.46, .18 if j < 2 else .105,
                    attack=.012,decay=4,partials=(1,.29,.11,.065)), j / 4)
        for j, note in enumerate(lead[i]):
            stereo(beds[0], t + (.80 + j * .79) * pace, bell(freq(note), .84, .115), .22 + (j % 2) * .45)
        for j in range(8):
            k = harmony[j % 2] - 12
            stereo(beds[1],t + j * pace * .5,tone(freq(k),.34,.21 if j in (0,4) else .094,
                    end=freq(k)*.95,decay=4,partials=(1,.51,.13,.08)),.54)
            if j % 2 == 1:
                stereo(beds[1],t + j * pace * .5,texture(rng,.16,.19,low=.23,high=.68),j / 8)
            if j in (2,6):
                stereo(beds[1],t+j*pace*.5,tone(freq(harmony[3]+12),.20,.10,
                        attack=.021,decay=4,partials=(1,.38,.24)),.35)
    return beds


def pcm_write(path, samples, channels=1):
    path.parent.mkdir(parents=True, exist_ok=True)
    interleaved = samples[0] if channels == 1 else (value for pair in zip(*samples) for value in pair)
    normalized = array.array("h", (round(max(-.98, min(.98, s)) * 32767) for s in interleaved))
    with wave.open(str(path), "wb") as writer:
        writer.setparams((channels, 2, RATE, 0, "NONE", "not compressed"))
        writer.writeframes(normalized.tobytes())


def describe(path):
    with wave.open(str(path), "rb") as audio:
        frames = audio.getnframes()
        samples = array.array("h", audio.readframes(frames))
        return dict(frames=frames, channels=audio.getnchannels(), sampleRate=audio.getframerate(),
                    peak=round(max(map(abs, samples)) / 32767, 5),
                    duration=round(frames / audio.getframerate(), 4),
                    sha256=hashlib.sha256(path.read_bytes()).hexdigest())


def main():
    events = "start select plant reject grow2 grow3 harvest spawn melee ranged splash hit wood shell death reward base wave boss victory defeat ui whiff".split()
    manifest = {}
    preview = buffer(len(events) * 1.54 + 4.3)
    for index, key in enumerate(events):
        for variant in range(2):
            sound = fx(key, variant)
            pcm_write(GAME / f"{key}_{variant}.wav", [sound])
            if variant == 0:
                pcm_write(EVIDENCE / "Events" / f"{index+1:02}_{key}.wav", [sound])
                add(preview,index * 1.54,sound)
        manifest[key] = [describe(GAME / f"{key}_{v}.wav") for v in range(2)]
    layers = score()
    for name, channels in zip(("calm","surge"),layers):
        pcm_write(GAME / f"{name}.wav", channels, 2)
        pcm_write(EVIDENCE / f"{name}.wav", channels, 2)
        manifest[name] = describe(GAME / f"{name}.wav")
    add(preview,len(events) * 1.54,layers[0][0][:4*RATE])
    pcm_write(EVIDENCE / "Preview.wav", [preview])
    (EVIDENCE / "Original-Audio.json").write_text(json.dumps(manifest, indent=2),encoding="utf-8")
    print(f"{len(events) * 2} original sound effects and two synchronized loops")


if __name__ == "__main__":
    main()
