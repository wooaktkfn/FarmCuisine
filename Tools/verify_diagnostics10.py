"""Run the inherited production, balance and density probes under the gate."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys

from convert_crop09_telemetry import observed_records

ROOT = Path(__file__).resolve().parents[1]
RULES = ROOT/"Assets/Resources/Crop07/Rules.json"
TOOLS = ROOT/"Tools"
POLICIES = "wide,line,rush,focus,adapt,adapt-static,carrot,wheat,empty"


def verify_source_baseline(path, digest):
    if hashlib.sha256(path.read_bytes()).hexdigest()!=digest:
        raise ValueError("Pinned Crop Defense 09 benchmark bytes changed")
    return json.loads(path.read_text(encoding="utf-8"))


def run_tool(tool, attempt, *args):
    artifacts = attempt/"dotnet"/tool
    project = TOOLS/tool/(tool+".csproj")
    subprocess.run(["dotnet","build",str(project),"-c","Release","--artifacts-path",str(artifacts)],
                   cwd=ROOT,check=True)
    dll = artifacts/"bin"/tool/"release"/(tool+".dll")
    log = attempt/(tool+".console.txt")
    with log.open("wb") as output:
        subprocess.run(["dotnet",str(dll),*(str(arg) for arg in args)],cwd=ROOT,
                       stdout=output,stderr=subprocess.STDOUT,check=True)
    return log


def check_stress(attempt):
    log = run_tool("DensityProbe",attempt,RULES,"Crop Defense 10 candidate")
    cases = json.loads(log.read_text(encoding="utf-8"))
    assert {row["teamSize"] for row in cases}=={16,40},cases
    for row in cases:
        assert row["attacks"]>0 and row["engagedObservations"]>0,row
        assert all(count>0 for count in row["abilities"]),row
        assert row["ally"]["persistent"]==row["enemy"]["persistent"]==0,row
        if row["teamSize"]==40:
            assert row["abruptReversalObservations"]<=14 and round(row["stationaryUnderPressurePct"],2)<=2.03,row
    print("16 and 40 per team. No continuous severe overlap under the inherited 18-tick definition.")

def wave_cohort(raw,match,start):
    records=list(observed_records(raw,match))
    def live(at):
        frame=next(row for row in records if row["type"]=="FRAME" and row["t"]==at)
        return {pawn[0] for pawn in frame["pawns"] if not pawn[2] and pawn[5]>0}
    initial=live(start)
    final=live(start+40)
    cues=[row for row in records if row["type"]=="CUE" and start<=row["t"]<start+40]
    enemies=sum(row["key"]=="death" and row["kind"]>=12 for row in cues)
    deployments=sum(row["key"]=="spawn" for row in cues)
    return {"at_start":len(initial),"initial_survivors":len(initial&final),
            "kills":enemies,"deployments":deployments}


def check_balance(attempt, baseline, digest):
    old = verify_source_baseline(baseline,digest)
    results = attempt/"candidate-balance10.json"
    telemetry = attempt/"candidate-balance10.ndjson"
    run_tool("Balance08",attempt,RULES,results,POLICIES,telemetry)
    new = json.loads(results.read_text(encoding="utf-8"))
    assert len(new)==25 and len({(r["name"],r["variant"]) for r in new})==25
    index = {(row["name"],row["variant"]):row for row in new}
    assert index["empty",0]["status"]=="LOSS"
    for name,floor in (("wide",118),("line",111)):
        wins = [row for row in new if row["name"]==name and row["status"]=="WIN"]
        assert len(wins)>=2,(name,wins)
        assert all(row["produced"]>=floor and 285<=row["seconds"]<=455 for row in wins),(name,wins)
    assert index["wide",0]["layout"]!=index["line",0]["layout"]
    paired = []
    for seed in (0,1,2):
        active,static = index["adapt",seed],index["adapt-static",seed]
        active_late = [row for row in active["investments"] if row["order"]>=10]
        paired.append({"seed":seed,"adapt":active["status"],"static":static["status"],
                       "hp_delta":active["hp"]-static["hp"],"adapt_replace":len(active_late),
                       "seconds_delta":active["seconds"]-static["seconds"],
                       "produced_delta":active["produced"]-static["produced"]})
    subprocess.run([sys.executable,"-B",str(TOOLS/"summarize_crop09_diagnostics.py"),
                    str(results),str(telemetry),str(RULES),str(attempt/"comparison")],
                   cwd=ROOT,check=True)
    comparison = json.loads((attempt/"comparison/Comparison.json").read_text(encoding="utf-8"))
    qualified_global = any(row["adapt_replace"] and (
        row["adapt"]=="WIN" and row["static"]!="WIN" or row["hp_delta"]>=5 or
        row["adapt"]==row["static"]=="WIN" and row["hp_delta"]>=0 and row["seconds_delta"]<=-3)
        for row in paired)
    local_wins = [row["variant"] for row in comparison["adaptation_pairs"]
                  if row["replacement_events"] and row["prefix_actions_equal"] and
                  row["adaptive_outcome"]==row["static_outcome"]=="WIN" and row["base_hp_delta"]>=0 and
                  row["wave_5_opening_40s_adaptive_deaths"] is not None and
                  row["wave_5_opening_40s_static_deaths"] is not None and
                  row["wave_5_opening_40s_static_deaths"]-row["wave_5_opening_40s_adaptive_deaths"]>=3]
    windows=[]
    for row in comparison["adaptation_pairs"]:
        start=row["wave_5_opening_40s_start"]
        if start is None or row["wave_5_opening_40s_adaptive_deaths"] is None:
            continue
        adaptive=wave_cohort(telemetry,row["adaptive_match"],start)
        static=wave_cohort(telemetry,row["static_match"],start)
        net_payment=sum(event["cost"]-event["credit"] for event in row["replacement_events"])
        windows.append({"variant":row["variant"],"adaptive":adaptive,"static":static,
                        "net_replacement_leaf":net_payment})
    comparable = [row for row in windows if row["variant"] in local_wins
                  and row["adaptive"]["at_start"]==row["static"]["at_start"]
                  and row["adaptive"]["initial_survivors"]>=row["static"]["initial_survivors"]+3
                  and row["adaptive"]["kills"]>=row["static"]["kills"]*.95
                  and row["net_replacement_leaf"]>0]
    (attempt/"paired10.json").write_text(json.dumps(
        {"global_outcome_advantage":qualified_global,"wave_5_loss_advantage_variants":local_wins,
         "matched_initial_cohorts":windows,"qualified_cohort_variants":[r["variant"] for r in comparable],
         "full_battle_deltas":paired},indent=2)+"\n",encoding="utf-8")
    assert qualified_global or len(comparable)>=2,windows
    before={(row["name"],row["variant"]):row for row in old}
    fields=("status","seconds","produced","hp","spent","refunded","leaf","layout")
    comparisons=[{"policy":policy,"variant":variant,
                  "baseline_09":{key:before[policy,variant][key] for key in fields},
                  "candidate_10":{key:row[key] for key in fields}}
                 for (policy,variant),row in index.items()]
    (attempt/"comparison/Comparison09-10.json").write_text(
        json.dumps(comparisons,indent=2)+"\n",encoding="utf-8")
    tactical_dir=attempt/"comparison/tactical-diagnostic"
    tactical_dir.mkdir(parents=True,exist_ok=True)
    tactical=tactical_dir/"Tactical.json"
    run_tool("Balance08",tactical_dir,RULES,tactical,"ward-none,ward,ward-miss",tactical_dir/"Tactical.ndjson")
    observed={(row["name"],row["variant"]):row
              for row in json.loads(tactical.read_text(encoding="utf-8"))}
    assert len(observed)==9
    advantages=[]
    for variant in range(3):
        control, protected, misplaced=(observed[policy,variant] for policy in ("ward-none","ward","ward-miss"))
        source=[row["ward"] for row in (control,protected,misplaced)]
        assert len({(row["decision"],row["warning"],row["leaf"]) for row in source})==1,source
        assert [row["used"] for row in source]==[0,1,1],source
        assert source[0]["prevented"]==source[2]["prevented"]==0,source
        advantages.append(source[1]["prevented"])
    assert max(advantages)>=10,advantages
    print("Ward matched diagnostics actual prevention",advantages)
    print(f"Validated {len(new)} C# fixtures. Read {len(old)} original observed 09 comparison cases.")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("check",choices=("regression","baseline","stress"))
    parser.add_argument("--out",type=Path)
    parser.add_argument("--baseline",type=Path)
    parser.add_argument("--sha256")
    args = parser.parse_args()
    attempt = (args.out or Path(os.environ["PIXEL2D_ATTEMPT_DIR"])).resolve()
    attempt.mkdir(parents=True,exist_ok=True)
    if args.check=="baseline":
        check_balance(attempt,args.baseline,args.sha256)
    if args.check=="stress":
        check_stress(attempt)
    if args.check=="regression":
        log = run_tool("test_plots",attempt)
        print(log.read_text(encoding="utf-8"))
        rules = json.loads(RULES.read_text(encoding="utf-8"))
        assert rules["cap"]==40 and len(rules["waves"])==6 and len(rules["crops"])==4


if __name__=="__main__":
    main()
