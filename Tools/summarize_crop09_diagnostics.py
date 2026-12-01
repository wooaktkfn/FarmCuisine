"""Join standalone C# battle outcomes to raw 60 Hz telemetry and summarize scoped comparisons."""

import argparse
from bisect import bisect_right
from collections import defaultdict
import csv
from hashlib import file_digest
import json
from pathlib import Path
import statistics

from convert_crop09_telemetry import MARKER, project

POLICIES = ("wide", "line", "rush", "focus", "adapt", "adapt-static", "carrot", "wheat", "empty")
COUNTERS = ("damage_dealt", "damage_taken", "ability_contribution", "ability_uses", "deaths")


def interval_measure(records, start, end):
    frames = [r for r in records if r["type"] == "FRAME"]
    times = [r["t"] for r in frames]
    before, after = (frames[bisect_right(times, t) - 1] for t in (start, end))
    choices = [r for r in records if start <= r["t"] < end and r["type"] == "ECONOMY"
               and r["event"] in {"PLANT", "GROW", "REPLACE", "PRIORITY_ON", "PAUSE_PLOT", "RESUME_PLOT"}]
    attacks = [r for r in records if start <= r["t"] < end and r["type"] == "CUE"]
    fronts = [sorted(p[3] for p in r["pawns"] if not p[2] and p[5] > 0)
              for r in frames if start <= r["t"] < end]
    front = [xs[(len(xs) * 9 + 9) // 10 - 1] for xs in fronts if xs]
    return {
        "start": start, "end": end, "before_snapshot": before["t"], "after_snapshot": after["t"],
        "base_hp_change": after["hp"] - before["hp"], "leaf_change": after["leaf"] - before["leaf"],
        "ally_deaths": sum(r["key"] == "death" and r["kind"] < 12 for r in attacks),
        "enemy_deaths": sum(r["key"] == "death" and r["kind"] >= 12 for r in attacks),
        "deployments": sum(r["key"] == "spawn" for r in attacks),
        "boss_hits": sum(r["key"] == "boss_hit" for r in attacks),
        "effective_investment_and_management_events": len(choices),
        "front_x90_median": statistics.median(front) if front else None,
        "front_x90_min": min(front) if front else None, "front_x90_max": max(front) if front else None,
        "crop_impact_deltas": [
            {"crop": i, **{name: end_value - start_value
                          for name, start_value, end_value in zip(COUNTERS, a, b)}}
            for i, (a, b) in enumerate(zip(before["crop_impact"], after["crop_impact"]))
        ],
    }


def waves(records, summary):
    starts = [r for r in summary["wave_events"] if r["event"] == "wave"]
    ends = {r["wave"]: r["t"] for r in summary["wave_events"] if r["event"] == "wave_end"}
    result = []
    for index, wave in enumerate(starts):
        following = starts[index + 1]["t"] if index + 1 < len(starts) else summary["seconds"]
        result.append({"wave": wave["wave"], "clear_at": ends.get(wave["wave"]),
                       **interval_measure(records, wave["t"], following)})
    return result


def compare_adaptation(matches, raw):
    paired = []
    for variant in range(3):
        adaptive = matches["adapt", variant]
        static = matches["adapt-static", variant]
        a, b = raw[adaptive["match"]], raw[static["match"]]
        actions = {"PLANT", "REPLACE", "GROW", "PRIORITY_ON", "PAUSE_PLOT", "RESUME_PLOT"}
        adaptations = [r for r in a if r["type"] == "ECONOMY" and r["event"] == "REPLACE"]
        proposals = [r for r in a if r["type"] == "DECISION" and 10 <= r["order"] <= 13]
        intervention = proposals[0]["t"] if proposals else min(adaptive["seconds"], static["seconds"])

        def history(records):
            return [(r["t"], r["event"], r["slot"], r["crop"], r["tier"], r["cost"], r["leaf"])
                    for r in records if r["type"] == "ECONOMY" and r["event"] in actions and r["t"] < intervention]

        if history(a) != history(b):
            raise ValueError(f"Different pre-intervention actions in adaptive/static variant {variant}")
        a_phase = next((w for w in adaptive["windows"] if w["wave"] == 4), None)
        b_phase = next((w for w in static["windows"] if w["wave"] == 4), None)
        a_wave5 = next((w["start"] for w in adaptive["windows"] if w["wave"] == 5), None)
        b_wave5 = next((w["start"] for w in static["windows"] if w["wave"] == 5), None)
        if a_wave5 is not None and b_wave5 is not None and a_wave5 != b_wave5:
            raise ValueError(f"Different wave 5 start times in adaptive/static variant {variant}")
        a_pressure = (interval_measure(a, a_wave5, a_wave5 + 40)
                      if a_wave5 is not None and adaptive["seconds"] >= a_wave5 + 40 else None)
        b_pressure = (interval_measure(b, b_wave5, b_wave5 + 40)
                      if b_wave5 is not None and static["seconds"] >= b_wave5 + 40 else None)
        paired.append({
            "variant": variant, "replacement_events": adaptations, "prefix_actions_equal": True,
            "first_replacement_proposal_at": proposals[0]["t"] if proposals else None,
            "adaptive_match": adaptive["match"], "static_match": static["match"],
            "adaptive_outcome": adaptive["outcome"], "static_outcome": static["outcome"],
            "base_hp_delta": adaptive["final_hp"] - static["final_hp"],
            "ally_death_delta": sum(c["lost"] for c in adaptive["allied_survival"])
                              - sum(c["lost"] for c in static["allied_survival"]),
            "wait_seconds_delta": adaptive["wait_seconds"] - static["wait_seconds"],
            "cap_saturation_delta": adaptive["cap_saturation"] - static["cap_saturation"],
            "wave_4_allied_death_delta": a_phase["ally_deaths"] - b_phase["ally_deaths"] if a_phase and b_phase else None,
            "wave_4_front_x90_min_delta": (a_phase["front_x90_min"] - b_phase["front_x90_min"])
                if a_phase and b_phase and a_phase["front_x90_min"] is not None and b_phase["front_x90_min"] is not None
                else None,
            "wave_5_opening_40s_start": a_wave5 if a_wave5 == b_wave5 else None,
            "wave_5_opening_40s_adaptive_deaths": a_pressure["ally_deaths"] if a_pressure is not None else None,
            "wave_5_opening_40s_static_deaths": b_pressure["ally_deaths"] if b_pressure is not None else None,
            "wave_5_opening_40s_adaptive_front_x90_min": a_pressure["front_x90_min"] if a_pressure is not None else None,
            "wave_5_opening_40s_static_front_x90_min": b_pressure["front_x90_min"] if b_pressure is not None else None,
        })
    return paired


def summarize(outcomes, raw):
    matches = {}
    for row in outcomes:
        key = row["name"], row["variant"]
        if key in matches or row["match"] not in raw:
            raise ValueError(f"Missing or duplicate match for {key}")
        records = raw[row["match"]]
        _, _, summary = project(records)
        if (row["status"] != summary["outcome"]
                or records[0]["rules_sha256"] != row["rules_sha256"] or records[0]["rules_override"] is not False
                or row["leaf"] != summary["final_leaf"]
                or abs(row["hp"] - summary["final_hp"]) > 1e-5
                or row["produced"] != sum(item["count"] for item in summary["deployments"])):
            raise ValueError(f"Standalone outcome mismatch for {key}")
        matches[key] = {"match": row["match"], "policy": key[0], "variant": key[1], **summary,
                        "longest_order_gap": row["longestOrderGap"], "windows": waves(records, summary)}

    expected = {(p, i) for p in POLICIES for i in range(1 if p == "empty" else 3)}
    if set(matches) != expected or len(raw) != len(matches):
        raise ValueError("Missing declared policy/variant runs or extra telemetry matches")
    groups = []
    for name in POLICIES:
        group = [m for (policy, _), m in matches.items() if policy == name]
        groups.append({
            "policy": name, "runs": len(group), "wins": sum(m["outcome"] == "WIN" for m in group),
            "median_base_hp": statistics.median(m["final_hp"] for m in group),
            "median_cap_saturation": statistics.median(m["cap_saturation"] for m in group),
            "median_wait_seconds": statistics.median(m["wait_seconds"] for m in group),
        })
    groups.sort(key=lambda g: (-g["wins"] / g["runs"], -g["median_base_hp"], g["median_wait_seconds"]))
    return list(matches.values()), groups, compare_adaptation(matches, raw)


def digest(path):
    with path.open("rb") as stream:
        return file_digest(stream, "sha256").hexdigest()


def baseline_comparison(path, matches):
    archived = json.loads(path.read_text(encoding="utf-8-sig"))
    before = {(row["name"], row["variant"]): row for row in archived}
    rows = []
    for after in matches:
        key = after["policy"], after["variant"]
        if key[0] not in {"wide", "line"}:
            continue
        old = before[key]
        active = old["observedActive"]
        cap = old["observedCap"] / active
        ready = old["observedReadyWait"]
        wait = after["wait_seconds"] - after["wait_seconds_by_current_reason"].get("PLOT_PAUSED", 0)
        rows.append({
            "policy": key[0], "variant": key[1], "baseline_outcome": old["status"],
            "candidate_outcome": after["outcome"], "baseline_seconds": old["seconds"],
            "candidate_seconds": after["seconds"], "baseline_hp": old["hp"], "candidate_hp": after["final_hp"],
            "baseline_layout": old["layout"], "candidate_layout": ",".join(after["end_layout"]),
            "baseline_cap_ratio_tick_sampled": cap, "candidate_cap_ratio_integrated": after["cap_saturation"],
            "observed_cap_ratio_delta": after["cap_saturation"] - cap,
            "baseline_ready_wait_tick_sampled_job_s": ready,
            "candidate_unpaused_blocked_job_s": wait, "observed_wait_delta_job_s": wait - ready,
            "baseline_deployments": old["produced"],
            "candidate_deployments": sum(row["count"] for row in after["deployments"]),
            "baseline_earned": old["earned"], "candidate_earned": after["earned"],
            "baseline_spent": old["spent"], "candidate_spent": after["spent"],
            "baseline_longest_order_gap": old["longestOrderGap"],
            "candidate_longest_order_gap": after["longest_order_gap"],
        })
    notes = (
        "Deterministic input variant indices and layout targets match, while changed rules can alter decisions. "
        "Baseline 08 sampled waiting unpaused beds once per tick. Candidate 09 integrates ready-job lifecycles "
        "and removes independently blocked PLOT_PAUSED time for this side-by-side diagnostic estimate. "
        "Archived GPU 08 cap and wait durations are UNKNOWN and excluded from these deltas."
    )
    return {"scope": notes, "observed_baseline_sha256": digest(path), "rows": rows}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("outcomes", type=Path)
    parser.add_argument("raw", type=Path)
    parser.add_argument("rules", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--baseline-observed", type=Path)
    args = parser.parse_args()
    outcomes = json.loads(args.outcomes.read_text(encoding="utf-8-sig"))
    rules_sha = digest(args.rules)
    if any(row["rules_sha256"] != rules_sha for row in outcomes):
        raise ValueError("Rules do not match the bytes read by the diagnostic executable")
    raw = defaultdict(list)
    with args.raw.open(encoding="utf-8-sig") as stream:
        for line in stream:
            if line.startswith(MARKER):
                row = json.loads(line[len(MARKER):])
                raw[row["match"]].append(row)
    matches, groups, paired = summarize(outcomes, raw)
    args.output.mkdir(parents=True, exist_ok=True)
    result = {
        "environment": "NET10_DIAGNOSTIC_60HZ", "timing": "Fixed combat clock; no Unity input/GPU/audio",
        "rules_sha256": rules_sha, "raw_sha256": digest(args.raw), "outcomes_sha256": digest(args.outcomes),
        "matches": matches, "groups": groups, "adaptation_pairs": paired,
    }
    if args.baseline_observed:
        result["diagnostic_08_09"] = baseline_comparison(args.baseline_observed, matches)
        comparison = result["diagnostic_08_09"]["rows"]
        with (args.output / "Comparison08-09.csv").open("w", newline="", encoding="utf-8-sig") as stream:
            writer = csv.DictWriter(stream, fieldnames=list(comparison[0]))
            writer.writeheader()
            writer.writerows(comparison)
    (args.output / "Comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    fields = ["policy", "variant", "outcome", "seconds", "final_hp", "final_leaf", "earned", "spent", "refunded",
              "cap_saturation", "cap_saturation_from_130s", "wait_seconds", "wait_seconds_per_active_minute", "ready_jobs",
              "unique_blocked_jobs", "sampled_contact_seconds", "median_allied_front_x90", "longest_order_gap", "end_layout"]
    with (args.output / "Comparison.csv").open("w", newline="", encoding="utf-8-sig") as stream:
        writer = csv.DictWriter(stream, fieldnames=fields, extrasaction="ignore")
        writer.writeheader()
        writer.writerows([{**match, "end_layout": ",".join(match["end_layout"])} for match in matches])
    print(json.dumps({"groups": groups, "adaptation_pairs": paired}, ensure_ascii=False))


if __name__ == "__main__":
    try:
        main()
    except (KeyError, ValueError, TypeError, OSError) as error:
        raise SystemExit(f"Diagnostic comparison failed: {error}") from error
