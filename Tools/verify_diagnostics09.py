"""Run the inherited production, balance and density probes under the gate."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
RULES = ROOT/"Assets/Resources/Crop07/Rules.json"
TOOLS = ROOT/"Tools"
POLICIES = "wide,line,rush,focus,adapt,adapt-static,carrot,wheat,empty"


def verify_source_baseline(path, digest):
    if hashlib.sha256(path.read_bytes()).hexdigest()!=digest:
        raise ValueError("Pinned Crop Defense 08 benchmark bytes changed")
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
    log = run_tool("DensityProbe",attempt,RULES,"Crop Defense 09 candidate")
    cases = json.loads(log.read_text(encoding="utf-8"))
    assert {row["teamSize"] for row in cases}=={16,40},cases
    for row in cases:
        assert row["attacks"]>0 and row["engagedObservations"]>0,row
        assert all(count>0 for count in row["abilities"]),row
        assert row["ally"]["persistent"]==row["enemy"]["persistent"]==0,row
    print("16 and 40 per team. No continuous severe overlap under the inherited 18-tick definition.")


def check_balance(attempt, baseline, digest):
    old = verify_source_baseline(baseline,digest)
    results = attempt/"candidate-balance09.json"
    telemetry = attempt/"candidate-balance09.ndjson"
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
                    str(results),str(telemetry),str(RULES),str(attempt/"comparison"),
                    "--baseline-observed",str(baseline)],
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
    (attempt/"paired09.json").write_text(json.dumps(
        {"global_outcome_advantage":qualified_global,"wave_5_loss_advantage_variants":local_wins,
         "full_battle_deltas":paired},indent=2)+"\n",encoding="utf-8")
    assert qualified_global or len(local_wins)>=2,paired
    print(f"Validated {len(new)} C# fixtures. Read {len(old)} original observed 08 comparison cases.")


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
