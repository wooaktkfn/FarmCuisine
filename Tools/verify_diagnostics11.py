"""Run isolated economy, balance and movement probes and publish their review receipts."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

from package_crop11 import ROOT, sha, write_json
from verify_crop11 import complete_text, evidence, metadata, reference, require, show_evidence

TOOLS = ROOT / "Tools"
RULES = ROOT / "Assets/Resources/Crop07/Rules.json"
OLD = ROOT.parent / "FarmCuisineDefense_CropDefense10"
OLD_RULES = OLD / RULES.relative_to(ROOT)
OLD_RULES_SHA = "fd770e16d389db8011e363d7dea3ac6066da41c7520da352618145df1583ae71"
OLD_BALANCE = ROOT.parent / "QualityGate/Runs/CropDefense10/attempt-1/candidate-balance10.json"
OLD_BALANCE_SHA = "888756cfbe31a074538d1f6ded33e9c7f1ed537abc366caada0c4409195e4b0c"
POLICIES = "wide,line,novice,novice2,novice-static,carrot,wheat,empty"


def run_tool(directory, project, label, *args):
    directory.mkdir(parents=True, exist_ok=True)
    artifacts = directory / "dotnet"
    build = ["dotnet", "build", str(project), "-c", "Release", "--artifacts-path", str(artifacts)]
    dll = artifacts / "bin" / project.stem / "release" / f"{project.stem}.dll"
    run = ["dotnet", str(dll), *(str(arg) for arg in args)]
    write_json(directory / f"{label}-commands.json", {"build": build, "run": run, "cwd": str(ROOT)})
    with (directory / f"{label}-build.log").open("wb") as console:
        subprocess.run(build, cwd=ROOT, stdout=console, stderr=subprocess.STDOUT, check=True)
    stdout = directory / f"{label}.stdout"
    with stdout.open("wb") as console, (directory / f"{label}.stderr").open("wb") as errors:
        subprocess.run(run, cwd=ROOT, stdout=console, stderr=errors, check=True)
    return stdout


def old_density_project(scratch):
    require(sha(OLD_RULES) == OLD_RULES_SHA, "Protected 10 rules differ from pinned bytes")
    sandbox = scratch / "Baseline10Mirror"
    farm = sandbox / "Assets/Farm"
    farm.mkdir(parents=True, exist_ok=True)
    for name in ("CropCombat", "CropSpace", "CropRules", "CropPlots"):
        src = OLD / "Assets/Farm" / f"{name}.cs"
        shutil.copy2(src, farm / src.name)
    source = OLD / "Tools/DensityProbe"
    mirror = sandbox / "Tools/DensityProbe"
    mirror.mkdir(parents=True, exist_ok=True)
    project = mirror / "DensityProbe.csproj"
    shutil.copy2(source / project.name, project)
    program = (source / "Program.cs").read_text(encoding="utf-8-sig")
    require(program.count("new[]{16,40}") == 1, "Protected baseline density scenario format changed")
    (mirror / "Program.cs").write_text(program.replace("new[]{16,40}", "new[]{16,20,40}"), encoding="utf-8")
    write_json(scratch / "baseline-source.json", {
        "protected_rules": OLD_RULES_SHA,
        "protected_program": sha(source / "Program.cs"),
        "isolated_program": sha(mirror / "Program.cs"),
        "sole_change": "Add 20 to the existing controlled team-size iteration. Uses exact 10 combat code and rule bytes.",
        "combat": {path.name: sha(path) for path in sorted(farm.iterdir())}})
    return project


def movement_cases(path):
    rows = json.loads(path.read_text(encoding="utf-8"))
    require(len(rows) == 3 and {r["teamSize"] for r in rows} == {16, 20, 40}, f"Incomplete density series {path}")
    return {str(r["teamSize"]): r for r in rows}


def verify_stress(attempt, out):
    baseline_input = old_density_project(out)
    old = run_tool(out / "baseline", baseline_input, "Density10", OLD_RULES, "Crop Defense 10 readonly 16/20/40")
    probe = TOOLS / "DensityProbe/DensityProbe.csproj"
    match_trace = out / "against-10-rules" / "actor-motion.ndjson"
    candidate_trace = out / "against-11-rules" / "actor-motion.ndjson"
    comparable = run_tool(out / "against-10-rules", probe, "Density11Rules10", OLD_RULES,
                          "Crop Defense 11 code and exact protected Crop Defense 10 rules", match_trace)
    current = run_tool(out / "against-11-rules", probe, "Density11Rules11", RULES,
                       "Crop Defense 11 candidate", candidate_trace)
    baseline, inherited, measured = (movement_cases(path) for path in (old, comparable, current))
    require(baseline["40"]["abruptReversalObservations"] == 14
            and baseline["40"]["stationaryUnderPressurePct"] == 2.031, "Protected 40v40 measurement did not reproduce")
    path = out / "movement-full.json"
    fields = ("maxConcurrent", "durationSeconds", "longestOverlapTicks", "attacks", "engagedObservations",
              "stationaryUnderPressurePct", "abruptReversalObservations", "longestStallSeconds", "ally", "enemy",
              "targetAttackStarts", "targetAttackHits", "facingJitterEpisodes", "blockedApproachEpisodes",
              "slotChanges", "targetChanges", "maxBlockedSeconds")
    proof = {**metadata(), "basis": "Independent C# at 60Hz. Counts are per team-size scenario, not interchangeable.",
             "definition": {"severeRadiusFactor": .65, "nearRadiusFactor": 1.25, "continuousTicks": 18,
                            "newJitter": "At least three reversals in <=1s with net x <.15, movement only",
                            "newBlocked": "Unplanned stationary pressured progress >2s without attack or valid intentional standby"},
             "thresholds": {"persistentAll": 0, "rapid40": 14, "stationary40RoundedPct": 2.03,
                            "jitter20": 0, "blocked20": 0},
             "sameRulesSHA256": OLD_RULES_SHA, "baselineRaw": reference(attempt, old),
             "candidateSameRulesRaw": reference(attempt, comparable), "candidateRaw": reference(attempt, current),
             "baselineSource": reference(attempt, out / "baseline-source.json"),
             "actorTraces": [reference(attempt, path) for path in (match_trace, candidate_trace)]}
    for label, grid in (("baseline10", baseline), ("candidate11Rules10", inherited), ("candidate11", measured)):
        proof[label] = {n: {key: row.get(key) for key in fields} for n, row in grid.items()}
    complete_text(path, proof)
    show_evidence(attempt, "stress", [evidence(attempt, "complete-movement", "16-20-40-per-team", path,
                  ["movement-full"], "Complete sample denominators, overlap, motion and pressure definitions and results", proof)])
    for row in [*inherited.values(), *measured.values()]:
        require(row["attacks"] > 0 and row["engagedObservations"] > 0
                and row["ally"]["persistent"] == row["enemy"]["persistent"] == 0,
                f"Persistent intersection or no engagement in controlled {row['teamSize']}v{row['teamSize']}")
        require(all(row[key] == value for key, value in (
            ("severeThreshold", .65), ("nearDistanceThreshold", 1.25), ("persistentTicks", 18))),
            "Current density definition differs from protected 10")
    row = inherited["40"]
    require(row["abruptReversalObservations"] <= 14 and round(row["stationaryUnderPressurePct"], 2) <= 2.03,
            "Controlled 40v40 rapid reversals or stationary pressure exceed 10")
    for grid in (inherited, measured):
        row = grid["20"]
        require(row.get("facingJitterEpisodes") == row.get("blockedApproachEpisodes") == 0,
                "20v20 had a repeated near-stationary reversal or persistent approach blockage")
    print(f"16/20/40 density validated: {path}", flush=True)


def verify_balance(attempt, out):
    require(sha(OLD_BALANCE) == OLD_BALANCE_SHA, "Protected 10 balance data differs from pinned bytes")
    measured = out / "Balance11.json"
    timeline = out / "Balance11.ndjson"
    run_tool(out, TOOLS / "Balance08/Balance08.csproj", "Balance11", RULES, measured, POLICIES, timeline)
    rows = json.loads(measured.read_text(encoding="utf-8"))
    index = {(row["name"], row["variant"]): row for row in rows}
    require(len(rows) == len(index) and all(row["rules_sha256"] == metadata()["rules_sha256"] for row in rows),
            "Duplicate or rule-mismatched source C# policy results")
    failures = []
    if index["empty", 0]["status"] != "LOSS":
        failures.append("No-sow did not defeat the vault")
    skilled = {policy: [index[policy, i] for i in range(3)] for policy in ("wide", "line")}
    for policy, cases in skilled.items():
        if sum(r["status"] == "WIN" for r in cases) < 2:
            failures.append(f"Skilled policy {policy} did not win in at least two C# settings")
    if index["wide", 0]["layout"] == index["line", 0]["layout"]:
        failures.append("Skilled cohorts have the same final crop composition")
    novice = [index[name, variant] for name in ("novice", "novice2") for variant in range(3)]
    if sum(row["status"] == "WIN" for row in novice) < 4:
        failures.append("Fewer than four delayed novice policy wins in six")
    if not all(row["investments"] and 5 <= row["investments"][0]["t"] <= 10 for row in novice):
        failures.append("Scripted novice cohort did not genuinely delay first sow 5–10 seconds")
    pairs = []
    matched = {row["match"] for row in rows if row["name"] in ("novice", "novice-static")}
    timelines = {match: [] for match in matched}
    with timeline.open(encoding="utf-8-sig") as stream:
        for line in stream:
            observed = json.loads(line.split(" ", 1)[1] if line.startswith("CROP") else line)
            if observed["match"] in timelines:
                timelines[observed["match"]].append(observed)
    for variant in range(3):
        recovery, static = (index[policy, variant] for policy in ("novice", "novice-static"))
        recovered_rows, static_rows = (timelines[case["match"]] for case in (recovery, static))
        sale = next((row for row in recovered_rows if row["type"] == "ECONOMY" and row.get("event") == "SELL"), None)
        window = None
        if sale:
            effective = sale["t"]
            choices = [row for row in recovered_rows if row["type"] == "DECISION"
                       and row["tick"] == sale["tick"]-3 and row["slot"] == sale["slot"] and row["order"] >= 10]
            require(len(choices) == 1, "Confirmed sale lacks its preceding policy decision")
            choice, = choices
            controls = [row for row in static_rows if row["type"] == "DECISION" and row["tick"] == choice["tick"]]
            require(len(controls) == 1 and controls[0]["order"] < 10, "Static control did not reach a matched decision")
            # The policies can diverge on the decision before the popup sale confirmation commits.
            prefix = lambda rows: [row for row in rows if row["tick"] < choice["tick"]
                                   and row["type"] in {"FRAME","CAP","JOB","ECONOMY","CUE"}]
            def get_state(raw):
                state = {k:v for k,v in raw.items() if k != "match"}
                if "job_id" in state:
                    state["job_id"] = str(state["job_id"]).split(":", 1)[-1]
                return state
            same = [get_state(row) for row in prefix(recovered_rows)] == [get_state(row) for row in prefix(static_rows)]
            if not same:
                failures.append(f"Sale/static variant {variant} did not share a pre-intervention timeline")
            def survivors(series):
                frames = [row for row in series if row["type"] == "FRAME"]
                opening = next(row for row in reversed(frames) if row["t"] < effective)
                ending = next((row for row in frames if row["t"] >= effective + 40), frames[-1])
                alive = lambda row: {pawn[0] for pawn in row["pawns"] if not pawn[2] and pawn[5] > 0}
                return {"openingCohort": len(alive(opening)), "survivingCohort": len(alive(opening)&alive(ending)),
                        "initialSample": opening["t"], "endingSample": ending["t"]}
            window = {"decisionTime": choice["t"], "decisions": [choice, *controls],
                      "saleAt": effective, "credit": sale["credit"], "samePreInterventionState": same,
                      "recovery": survivors(recovered_rows), "static": survivors(static_rows)}
        pairs.append({"variant": variant, "recovery": recovery["match"], "static": static["match"], "cohortWindow": window,
                      "status": [r["status"] for r in (recovery, static)],
                      "hp": [r["hp"] for r in (recovery, static)],
                      "deployments": [r["produced"] for r in (recovery, static)],
                      "leaf": [r["leaf"] for r in (recovery, static)],
                      "netSpending": [r["spent"]-r["refunded"] for r in (recovery, static)]})
    if not any(row["cohortWindow"] for row in pairs):
        failures.append("No actual sale to evaluate against the matched non-sale control")
    proof = {**metadata(), "failures": failures, "cohortCounts": {"skilled": 6, "novice": len(novice)}, "raw": reference(attempt, timeline),
             "summary": reference(attempt, measured), "oldBalanceSHA256": OLD_BALANCE_SHA,
             "noviceOutcomes": [{"policy": row["name"], "variant": row["variant"], "outcome": row["status"],
                                 "hp": row["hp"], "firstPlant": row["investments"][0]["t"] if row["investments"] else None}
                                for row in novice],
             "skilledOutcomes": {policy: [row["status"] for row in cases] for policy,cases in skilled.items()},
             "recoveryPairs": pairs}
    path = out / "balance-full.json"
    complete_text(path, proof)
    show_evidence(attempt, "baseline", [evidence(attempt, "complete-balance", "csharp-policies", path,
                  ["csharp-balance"], "Cohort outcomes, recruitment/recovery comparisons and complete raw hashes", proof)])
    print(f"Completed {len(rows)} independently clocked policy diagnostics: {path}", flush=True)
    require(not failures, "\n".join(failures))


def verify_diagnostics(attempt, check):
    output = attempt / "game-evidence" / "Diagnostics" / check
    if check == "baseline":
        verify_balance(attempt, output)
    elif check == "stress":
        verify_stress(attempt, output)
    else:
        run_log = run_tool(output, TOOLS / "test_plots/test_plots.csproj", "Economy11")
        print(run_log.read_text(encoding="utf-8"), flush=True)
        with (output / "attack-assets-check.log").open("wb") as output_log:
            subprocess.run([sys.executable, "-B", str(TOOLS/"build_crop11_attacks.py"), "--check"],
                           cwd=ROOT, stdout=output_log, stderr=subprocess.STDOUT, check=True)
        rules = json.loads(RULES.read_text(encoding="utf-8"))
        require(rules["cap"] == 20 and len(rules["crops"]) == 4 and len(rules["waves"]) == 6,
                "Catalog does not contain 4 crops, 6 waves and 20 active allies")
