"""Extend the original 07 score and synthesize original combat/management cues."""
from pathlib import Path
import json
import random

from make_crop_audio import add, bell, buffer, describe, grain, motif, pcm_write, texture, tone

ROOT=Path(__file__).resolve().parents[1]
GAME=ROOT/"Assets/Resources/Crop08/Audio"
OUT=ROOT/"Evidence/Audio/Crop08"
KEYS=("shield","charge","pierce","burn","replace","unlock","hold","priority","impact")


def effects(key, variant):
    rng=random.Random(f"crop-eight-{key}-{variant}")
    duren=dict(shield=.32,charge=.34,pierce=.29,burn=.29,replace=.34,unlock=.69,
               hold=.20,priority=.26,impact=.16)
    out=buffer(duren[key])
    tuning=1+rng.uniform(-.029,.029)

    if key=="shield":
        add(out,0,tone(230*tuning,.20,.33,end=163,decay=4,partials=(1,.38,.20,.08)))
        add(out,.026,bell(612*tuning,.26,.22))
        add(out,.041,bell(939*tuning,.17,.09))
    elif key=="charge":
        add(out,.015,tone(117*tuning,.26,.29,end=223,attack=.015,partials=(1,.38,.15),decay=3))
        grain(out,rng,(0,.041,.087,.136,.201),.54,(.075,.36))
    elif key=="pierce":
        add(out,0,tone(950*tuning,.16,.22,end=1200,attack=.02,decay=5))
        add(out,.063,bell(1280*tuning,.20,.20))
        add(out,.141,bell(1648*tuning,.12,.10))
    elif key=="burn":
        add(out,0,texture(rng,.25,.43,low=.18,high=.64,tail=5,attack=.014))
        grain(out,rng,(.025,.064,.11,.139,.195),.52,(.18,.71))
        add(out,.025,tone(665*tuning,.12,.12,end=426,decay=5))
    elif key=="replace":
        grain(out,rng,(.005,.055,.11,.195),.64,(.046,.42))
        add(out,.018,tone(111*tuning,.16,.27,end=83,decay=4))
        add(out,.140,bell(439*tuning,.18,.21))
    elif key=="unlock":
        motif(out,[392*tuning,494*tuning,587*tuning,784*tuning],.113,.31,.33)
        grain(out,rng,(.015,.089,.168),.19)
    elif key=="hold":
        add(out,0,tone(368*tuning,.13,.31,end=268,decay=5,partials=(1,.38,.16)))
        add(out,.053,bell(249*tuning,.14,.17))
    elif key=="priority":
        motif(out,[430*tuning,620*tuning],.059,.28,.165)
        grain(out,rng,(.029,),.25,(.093,.43))
    elif key=="impact":
        add(out,0,tone(324*tuning,.11,.32,end=266,decay=8,partials=(1,.32,.09,.045)))
        add(out,.018,texture(rng,.109,.32,low=.12,high=.59,tail=7))
    return out


def score():
    pace=.60
    rng=random.Random("crop08-score-alternating-cadence")
    stems=[[buffer(pace*64),buffer(pace*64)] for _ in range(2)]
    chords=[(48,55,60,64,67),(45,52,57,60,64),(41,48,53,57,60),(43,50,55,59,62),
            (48,55,60,64,67),(45,52,57,60,64),(41,48,53,57,60),(43,50,55,59,62),
            (45,52,57,60,64),(40,47,52,55,59),(41,48,53,57,60),(43,50,55,59,62),
            (48,55,60,64,67),(40,47,52,55,59),(41,48,53,57,60),(43,50,55,59,62)]
    melody=[(72,76,79),(76,74,72),(69,72,74),(71,74,67),
            (72,76,84),(79,76,72),(69,72,77),(74,71,67),
            (69,72,76),(71,67,64),(65,69,72),(74,71,67),
            (72,76,79),(71,76,79),(77,76,72),(67,71,74)]

    def freq(midi):
        return 440 * 2**((midi-69)/12)

    def stereo(track, when, note, side):
        add(track[0],when,[s*(.65+.35*side) for s in note])
        add(track[1],when+.012,[s*(1-.35*side) for s in note])

    for i,harmony in enumerate(chords):
        at=i*pace*4
        for j,midi in enumerate(harmony):
            spacing=.47 if i<8 else .57+(i%2)*.08
            stereo(stems[0],at+j*pace*spacing,tone(freq(midi),1.39,.18 if j<2 else .105,
                   attack=.015,decay=4,partials=(1,.29,.11,.065)),j/4)
        for j,midi in enumerate(melody[i]):
            pulse=.77 if i<8 else .72+(j%2)*.20
            stereo(stems[0],at+(pulse+j*.80)*pace,bell(freq(midi),.71,.112),.22+(j%2)*.45)
        for j in range(8):
            foot=(j%2==0 if i%4<2 else j in (0,3,4,7))
            if foot or i<8:
                midi=harmony[j%2]-12
                hz=freq(midi)
                stereo(stems[1],at+j*pace*.5,tone(hz,.29,.24 if j in (0,4) else .105,
                    end=hz*.94,decay=5,partials=(1,.37,.15,.08)),.52)
            if not foot:
                stereo(stems[1],at+j*pace*.5,texture(rng,.14,.176,low=.23,high=.65),j/8)
            if j in (2,6) and i%2==1:
                stereo(stems[1],at+j*pace*.5,tone(freq(harmony[3]+12),.19,.09,
                     attack=.023,decay=4,partials=(1,.37,.21)),.38)
    return stems


def main():
    OUT.mkdir(parents=True,exist_ok=True)
    samples=buffer(len(KEYS)*1.20)
    manifest={}
    for i,key in enumerate(KEYS):
        variants=[]
        for v in range(2):
            sound=effects(key,v)
            filename=f"{key}_{v}.wav"
            pcm_write(GAME/filename,[sound])
            variants.append(describe(GAME/filename))
            if v==0:
                pcm_write(OUT/"Events"/f"{i+1:02}_{key}.wav",[sound])
                add(samples,i*1.20,sound)
        assert variants[0]["sha256"]!=variants[1]["sha256"]
        assert all(.04<take["peak"]<.95 and take["sampleRate"]==32000 for take in variants)
        manifest[key]=variants
    for name,layer in zip(("calm","surge"),score()):
        pcm_write(GAME/f"{name}.wav",layer,2)
        manifest[name]=describe(GAME/f"{name}.wav")
        assert manifest[name]["duration"]==38.4 and manifest[name]["channels"]==2
    pcm_write(OUT/"Cue-Preview.wav",[samples])
    (OUT/"Audio08.json").write_text(json.dumps(manifest,indent=2),encoding="utf-8")
    print("18 event takes and two 38.4-second layers verified")


if __name__=="__main__":
    main()
