"""Verify one raw Crop Defense match and export Framework 02 telemetry."""

import argparse
from collections import Counter
from hashlib import file_digest
import json
import math
import os
from pathlib import Path
import re
import statistics
import sys

TOOLS = Path(__file__).resolve().parent
FRAMEWORK_ADAPTERS = TOOLS.parent.parent / "QualityGate" / "adapters"
ADAPTERS = FRAMEWORK_ADAPTERS if (FRAMEWORK_ADAPTERS / "telemetry.py").is_file() else TOOLS / "Support"
sys.path.insert(0, str(ADAPTERS))
from telemetry import production_wait, timed_cap

MARKER = "CROP09_TELEMETRY "
MAX_GAP = 0.5
UNITS = {"cap_saturation": "ratio", "production_wait": "job-seconds"}


def observed_records(path, match):
    with path.open(encoding="utf-8-sig") as stream:
        for line in stream:
            if line.startswith(MARKER):
                row = json.loads(line[len(MARKER):])
                if row["match"] == match:
                    yield row


def frame_summary(frames, cues):
    front_x, enemy_front_x = [], []
    band_pawn_samples = pawn_samples = 0
    quiet_band_pawn_samples = quiet_pawn_samples = 0
    contact_seconds = opportunity_seconds = 0.0
    xs_by_frame = []
    for frame, following in zip(frames, frames[1:]):
        dt = following["t"] - frame["t"]
        allies = [p for p in frame["pawns"] if p[5] > 0 and not p[2]]
        enemies = [p for p in frame["pawns"] if p[5] > 0 and p[2]]
        engaged = any(p[7] in {"attack", "hit"} or p[16] for p in allies + enemies)
        if engaged:
            contact_seconds += dt
        if any(b[7] or b[8] for b in frame["beds"]):
            opportunity_seconds += dt
        if allies:
            xs = sorted(p[3] for p in allies)
            x90 = xs[math.ceil(len(xs) * 0.9) - 1]
            front_x.append(x90)
            xs_by_frame.append((frame["t"], x90))
            band = sum(x >= frame["forward_stop"] - 1 for x in xs)
            band_pawn_samples += band
            pawn_samples += len(xs)
            if not engaged:
                quiet_band_pawn_samples += band
                quiet_pawn_samples += len(xs)
        if enemies:
            xs = sorted(p[3] for p in enemies)
            enemy_front_x.append(xs[math.ceil(len(xs) * 0.1) - 1])

    spawns = {r["id"]: r for r in cues if r["key"] == "spawn"}
    allied_deaths = {r["id"]: r for r in cues if r["key"] == "death" and r["kind"] < 12}
    survival = []
    for kind in range(len(frames[-1]["crop_impact"])):
        deployed = {i: row for i, row in spawns.items() if row["kind"] // 3 == kind}
        lost = deployed.keys() & allied_deaths.keys()
        lifetimes = [allied_deaths[i]["t"] - deployed[i]["t"] for i in lost]
        survival.append({"crop": kind, "deployed": len(deployed), "lost": len(lost),
                         "survived_to_end": len(deployed) - len(lost),
                         "median_lifetime_among_losses_s": statistics.median(lifetimes) if lifetimes else None})

    return {
        "median_allied_front_x90": statistics.median(front_x) if front_x else None,
        "median_enemy_front_x10": statistics.median(enemy_front_x) if enemy_front_x else None,
        "allied_front_total_travel_x": sum(abs(b[1] - a[1]) for a, b in zip(xs_by_frame, xs_by_frame[1:])
                                           if b[0] - a[0] <= MAX_GAP),
        "forward_band_1_world_unit": {"pawn_samples": pawn_samples, "band_samples": band_pawn_samples},
        "quiet_forward_band_1_world_unit": {
            "pawn_samples": quiet_pawn_samples, "band_samples": quiet_band_pawn_samples},
        "sampled_contact_seconds": contact_seconds,
        "sampled_affordable_plant_grow_replace_seconds": opportunity_seconds,
        "frame_interval_seconds": MAX_GAP, "movement_and_contact_are_sampled": True,
        "allied_survival": survival,
        "end_layout": [f"{bed[0]}:{bed[1]}" if bed[0] >= 0 else "-" for bed in frames[-1]["beds"]],
        "end_crop_impact": frames[-1]["crop_impact"],
        "wave_events": [{"event": row["key"], "wave": row["amount"], "t": row["t"]}
                        for row in cues if row["key"] in {"wave", "wave_end"}],
    }


def project(records):
    if not records or records[0]["type"] != "START" or records[-1]["type"] != "END":
        raise ValueError("Raw match requires complete START and END")
    begin, close = records[0], records[-1]
    if close["outcome"] not in {"WIN", "LOSS"}:
        raise ValueError(f"Collection stopped before match resolution ({close['outcome']})")
    start, end = begin["t"], close["t"]
    if start != 0 or end <= start:
        raise ValueError("Match clock must span a positive interval from zero")

    cap_samples = {}
    phase = "ACTIVE"
    jobs, gate_jobs, economy, frames, cues, decisions = {}, [], [], [], [], []
    last_tick = -1
    balance = begin["initial_leaf"]
    for row in records:
        tick, time, kind = row["tick"], row["t"], row["type"]
        if type(tick) is not int or tick < last_tick or time != tick / 60:
            raise ValueError("Unexpected order or time base in raw match")
        last_tick = tick
        if kind in {"START", "END"} and row is not (begin if kind == "START" else close):
            raise ValueError("Duplicate match boundary")
        if kind == "PHASE":
            next_phase = row["phase"]
            if (phase, next_phase) not in {("ACTIVE", "PAUSED"), ("PAUSED", "ACTIVE")}:
                raise ValueError("Unexpected pause transition")
            phase = next_phase
        elif kind == "CAP":
            if row["phase"] != phase and not (time == end and row["phase"] == "RESULT"):
                raise ValueError("Unexpected phase at cap sample")
            # One 60 Hz simulation tick can contain multiple transitions with zero elapsed time.
            cap_samples[tick] = {key: row[key] for key in ("t", "phase", "allies", "cap")}
        elif kind == "FRAME":
            if balance != row["leaf"]:
                raise ValueError("Snapshot does not match the observed economy ledger")
            frames.append(row)
        elif kind == "ECONOMY":
            balance += row["credit"] - row["cost"]
            if balance != row["leaf"]:
                raise ValueError("Transaction does not balance")
            economy.append(row)
        elif kind == "CUE":
            cues.append(row)
        elif kind == "DECISION":
            decisions.append(row)
        elif kind == "JOB":
            job_id, event = row["job_id"], row["event"]
            if event == "READY":
                if job_id in jobs:
                    raise ValueError(f"Duplicate ready event for {job_id}")
                jobs[job_id] = {"events": [row], "blocked": False}
                continue
            job = jobs.get(job_id)
            if not job or job["events"][-1]["event"] in {"DEPLOYED", "CANCELLED"}:
                raise ValueError(f"{event} on unknown or closed job {job_id}")
            if any(row[field] != job["events"][0][field] for field in ("slot", "crop")):
                raise ValueError(f"Identity changed during job {job_id}")
            job["events"].append(row)
            gate_event = {"t": time, "job_id": job_id, "event": event}
            if event == "BLOCKED" and not job["blocked"] and row["reason"]:
                job["blocked"] = True
                gate_jobs.append({**gate_event, "crop": str(row["crop"]), "reason": row["reason"]})
            elif event == "REASON_CHANGED" and job["blocked"] and row["reason"]:
                pass
            elif event in {"DEPLOYED", "CANCELLED"}:
                if job["blocked"]:
                    gate_jobs.append(gate_event)
            else:
                raise ValueError(f"Unexpected job transition {event} for {job_id}")
    if any(job["events"][-1]["event"] not in {"DEPLOYED", "CANCELLED"} for job in jobs.values()):
        raise ValueError("Ready jobs missing terminal events")
    samples = list(cap_samples.values())
    if not samples or samples[0]["phase"] != "ACTIVE" or samples[-1]["phase"] != "RESULT":
        raise ValueError("Cap series requires active and result boundaries")
    if any(row["phase"] == "PAUSED" for row in samples):
        raise ValueError("Paused samples span nonzero time despite fixed game clock")
    if not frames or frames[0]["t"] != 0 or frames[-1]["t"] != end:
        raise ValueError("Front and economy samples must cover the match boundaries")
    if any(b["t"] - a["t"] > MAX_GAP for a, b in zip(frames, frames[1:])):
        raise ValueError("Front or economy sample gap exceeds 0.5 seconds")
    cap = {"start": start, "end": end, "max_gap": MAX_GAP, "samples": samples}
    production = {"start": start, "end": end, "complete": True, "pauses": [], "events": gate_jobs}
    cap_result, job_result = timed_cap(cap), production_wait(production)
    for metric in cap_result, job_result:
        if metric["status"] != "MEASURED":
            raise ValueError(metric["reason"])

    wait_by_cause = Counter()
    terminal_counts = Counter()
    deployments = Counter()
    for job in jobs.values():
        events = job["events"]
        terminal = events[-1]
        terminal_counts[(terminal["event"], terminal["reason"])] += 1
        if terminal["event"] == "DEPLOYED":
            deployments[(terminal["crop"], terminal["tier"])] += 1
        for first, second in zip(events, events[1:]):
            if first["event"] in {"BLOCKED", "REASON_CHANGED"}:
                wait_by_cause[first["reason"]] += second["t"] - first["t"]
    expected_wait = job_result["value"]["wait_seconds"]
    if not math.isclose(sum(wait_by_cause.values()), expected_wait, abs_tol=1e-9):
        raise ValueError("Raw reason segments differ from Framework total wait")
    active_seconds = cap_result["active_seconds"]
    middle = min(130, end)
    mid_capped = sum(max(0, b["t"] - max(middle, a["t"]))
                     for a, b in zip(samples, samples[1:]) if a["allies"] == a["cap"])
    summary = {
        "outcome": close["outcome"], "seconds": end,
        "cap_saturation": cap_result["value"],
        "cap_saturation_from_130s": mid_capped / (end - middle) if end > middle else None,
        "ready_jobs": len(jobs), "unique_blocked_jobs": job_result["value"]["unique_blocked_jobs"],
        "wait_seconds": expected_wait,
        "wait_seconds_per_active_minute": expected_wait * 60 / active_seconds,
        "wait_seconds_by_current_reason": wait_by_cause,
        "terminal_counts": [{"event": event, "reason": reason, "count": count}
                            for (event, reason), count in sorted(terminal_counts.items())],
        "deployments": [{"crop": crop, "tier": tier, "count": count}
                        for (crop, tier), count in sorted(deployments.items())],
        "final_hp": frames[-1]["hp"], "final_leaf": frames[-1]["leaf"],
        "economy": dict(Counter(row["event"] for row in economy)),
        "earned": frames[-1]["earned"], "spent": frames[-1]["spent"], "refunded": frames[-1]["refunded"],
        "policy_decisions": {"total": len(decisions), "action_proposed": sum(r["slot"] >= 0 for r in decisions)},
        **frame_summary(frames, cues),
        "phase_events": [row for row in records if row["type"] == "PHASE"],
        "clock": "60 Hz combat time. Global pause and preparation advance zero combat seconds.",
        "reason_definition": "The Framework groups each job by its first block reason. "
                             "Raw segments retain reason changes. Failed head deployment holds the eligible queue.",
    }
    return cap, production, summary


def write_strategy_evidence(check, attempt, telemetry):
    """Attach one bounded excerpt per actual match; keep the raw log in the run archive."""
    excerpt = dict(telemetry["summary"])
    samples = telemetry["cap"]["samples"]
    excerpt["cap_coverage"] = {
        "start": telemetry["cap"]["start"], "end": telemetry["cap"]["end"],
        "max_gap": telemetry["cap"]["max_gap"], "observed_samples": len(samples),
        "representative_samples": [samples[i * (len(samples) - 1) // 4] for i in range(5)],
    }
    excerpt["production_gate_events"] = len(telemetry["production"]["events"])
    excerpt["raw_log"] = telemetry["raw_log"]
    excerpt["raw_log_sha256"] = telemetry["raw_log_sha256"]
    excerpt["conditions"] = telemetry["conditions"]
    payload = (json.dumps(excerpt, ensure_ascii=False, separators=(",", ":"), allow_nan=False) + "\n").encode("utf-8")
    if len(payload) > 8192:
        raise ValueError("Strategy summary exceeds the authorized excerpt size")
    path = attempt / "game-evidence" / "ReviewPanels" / f"{check}-outcome.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(payload)
    with path.open("rb") as stream:
        sha = file_digest(stream, "sha256").hexdigest()
    identity = {k: telemetry[k] for k in ("artifact_id", "artifact_sha256", "rules_sha256", "captured_at")}
    manifest = [{
        **identity, "id": f"{check}-outcome", "path": path.relative_to(attempt).as_posix(), "sha256": sha,
        "scenario": telemetry["conditions"]["scenario"], "conditions": telemetry["conditions"],
        "observed": True, "tags": ["raw-outcome", "comparison"],
        "reason": "Complete observed GPU match summary with cap timing, ready job effects, waves and crop contributions.",
    }]
    (attempt / f"{check}.evidence.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )


def cli():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log", type=Path)
    parser.add_argument("--match", type=int, default=1)
    parser.add_argument("--check")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--scenario", required=True)
    parser.add_argument("--input-policy", required=True)
    parser.add_argument("--seed", required=True, type=int)
    parser.add_argument("--environment", required=True)
    parser.add_argument("--artifact-id", default=os.getenv("PIXEL2D_CANDIDATE_ID"))
    parser.add_argument("--artifact-sha256", default=os.getenv("PIXEL2D_CANDIDATE_SHA256"))
    parser.add_argument("--rules-sha256", default=os.getenv("PIXEL2D_RULES_SHA256"))
    args = parser.parse_args()
    if (args.output is None) == (args.check is None):
        parser.error("Specify exactly one of --output or --check")
    attempt = None
    if args.check:
        attempt_dir = os.environ.get("PIXEL2D_ATTEMPT_DIR")
        if not attempt_dir or not re.fullmatch(r"[\w-]+", args.check):
            parser.error("--check requires PIXEL2D_ATTEMPT_DIR and a simple check name")
        attempt = Path(attempt_dir).resolve()
        args.output = attempt / f"{args.check}.telemetry.json"
    if not args.artifact_id or not all(
        re.fullmatch(r"[a-f0-9]{64}", sha or "") for sha in (args.artifact_sha256, args.rules_sha256)
    ):
        parser.error("Supply the observed artifact identity and SHA-256 hashes or run through Finalize")
    gpu_marker = None
    if args.environment == "GPU_D3D11_1920x1080_FIXED_60HZ":
        with args.log.open(encoding="utf-8-sig") as stream:
            markers = [line.strip() for line in stream if line.startswith("GPU_CROP ")]
        expected = (f" mode={args.input_policy} screen=1920x1080 realtime=False variant={args.seed}")
        if len(markers) != 1 or not markers[0].startswith("GPU_CROP Direct3D11 ") or expected not in markers[0]:
            raise ValueError("Raw GPU renderer, mode, resolution, fixed clock or input variant differs from conditions")
        gpu_marker = markers[0]
    records = list(observed_records(args.log, args.match))
    cap, production, summary = project(records)
    if records[0]["rules_sha256"] != args.rules_sha256 or records[0]["rules_override"] is not False:
        raise ValueError("Loaded rule bytes differ from the declared rules or the match ran with a rule override")
    with args.log.open("rb") as stream:
        raw_sha256 = file_digest(stream, "sha256").hexdigest()
    raw_log = args.log.resolve()
    raw_path = raw_log.relative_to(attempt).as_posix() if attempt else str(raw_log)
    output = {
        "artifact_id": args.artifact_id, "artifact_sha256": args.artifact_sha256,
        "rules_sha256": args.rules_sha256, "captured_at": records[0]["captured_at"],
        "conditions": {"scenario": args.scenario, "input_policy": args.input_policy,
                       "seed": args.seed, "environment": args.environment},
        "units": UNITS, "raw_log": raw_path, "raw_log_sha256": raw_sha256,
        "gpu_marker": gpu_marker, "match": args.match,
        "cap": cap, "production": production, "summary": summary,
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    if attempt and args.check in {"strategy_a", "strategy_b"} and gpu_marker:
        write_strategy_evidence(args.check, attempt, output)
    args.output.write_text(json.dumps(output, ensure_ascii=False, indent=2, allow_nan=False) + "\n", encoding="utf-8")
    print(json.dumps(summary, ensure_ascii=False))


if __name__ == "__main__":
    try:
        cli()
    except (OSError, ValueError, KeyError, TypeError) as error:
        raise SystemExit(f"Invalid Crop Defense telemetry: {error}") from error
