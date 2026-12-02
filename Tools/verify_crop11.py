"""Verify the exact Windows archive on noninteractive GPU desktops."""

from array import array
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import csv
from datetime import UTC, datetime
from hashlib import file_digest, sha256
import json
import math
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import wave

from PIL import Image, ImageDraw, ImageFont

from isolated_player import run
from package_crop11 import OUT, PREFIX, ROOT, WINDOWS_ZIP, extract_windows, sha, write_json


GPU = "Direct3D11 NVIDIA GeForce RTX 4060 Ti"
SIZE = (1920, 1080)
REVIEW_SIZE = (1280, 720)
BATTLE_LIMIT = 510
ENVIRONMENT = "GPU_D3D11_1920x1080_FIXED_60HZ"
VIDEOS = (
    "01_Fixed_SeedPalette_DragDrop_and_InvalidDrops",
    "02_PlantPopup_Sell_Grow_and_Recovery",
    "03_Crop_Attacks_All12Stages_and_Pepper_Sequences",
    "04_Combat_Movement_BeforeAfter_and_Density",
    "05_Full_Normal_Battle_Win",
    "06_Novice_Play_and_Defeat_Retry",
    "07_Alternate_Strategy_and_Ward",
)
VISUAL_FILES = (
    "CaptureIdentity.json", "VideoIndex.json", "DeliveryChecks.json", "gpu_capture.evidence.json", "gpu_capture.measurement.json",
    "failure_path.evidence.json", "ui_interactions.evidence.json", "attack_sequences.evidence.json",
    "novice.evidence.json", "tactical.evidence.json", "strategy_a.telemetry.json", "strategy_b.telemetry.json",
    "late_production.evidence.json", "audio_evidence.evidence.json", "audio_evidence.measurement.json",
    "performance.evidence.json", "performance.measurement.json",
    "baseline.evidence.json", "stress.evidence.json",
)
GAMES = {"strategy_a": "wide", "strategy_b": "line"}
RULES_PATH = "Assets/Resources/Crop07/Rules.json"
BASELINE_ZIP = ROOT.parent / "FarmCuisineDefense_CropDefense10/Builds/CropDefense10/FarmCuisineDefense-CropDefense10-VisualAudioEvidence.zip"
BASELINE_ZIP_SHA = "f780ac7ede04c0b244d212a33bde8c1d0ee1ec59df666a3edb3ca0beb8ded71a"


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def text(path):
    return path.read_text(encoding="utf-8", errors="replace")


def records(log, name):
    return [dict(re.findall(r"(\w+)=([^\s]+)", line))
            for line in log.splitlines() if line.startswith(f"{name} ")]


def observed(log):
    return [json.loads(line.split(" ", 1)[1]) for line in log.splitlines()
            if line.startswith(("CROP09_TELEMETRY ", "CROP11_TELEMETRY "))]


def metadata():
    return {"artifact_id": os.environ["PIXEL2D_CANDIDATE_ID"],
            "artifact_sha256": os.environ["PIXEL2D_CANDIDATE_SHA256"],
            "rules_sha256": os.environ["PIXEL2D_RULES_SHA256"],
            "captured_at": datetime.now(UTC).isoformat()}


def reference(attempt, path):
    return {"path": path.relative_to(attempt).as_posix(), "sha256": sha(path)}


def check_reference(attempt, entry):
    path = (attempt / entry["path"]).resolve()
    require(path.is_relative_to(attempt) and sha(path) == entry["sha256"], f"Reference changed: {path}")
    return path


def take(attempt, player, name, mode, *, size=SIZE, seconds=BATTLE_LIMIT, stride=2,
         dry=False, realtime=False, audio=False, performance=False, ranges=None, resume=False):
    output = attempt / "game-evidence" / "RuntimeQA" / name
    recipe = {"mode": mode, "resolution": list(size), "seconds": seconds, "stride": stride, "dry": dry,
              "realtime": realtime, "audio": audio, "performance": performance, "ranges": ranges}
    if resume and (output / "Run.json").is_file():
        previous = get_run(attempt, name)
        require(previous["recipe"] == recipe, f"Existing run has different conditions: {name}")
        for key in ("log", "wav", "performanceFrames"):
            if key in previous:
                check_reference(attempt, previous[key])
        if not dry:
            rows = read_json(check_reference(attempt, previous["frames"]))
            present = sorted(int(path.stem.removeprefix("frame_")) for path in (output / "Frames").glob("frame_*.png"))
            require(present == [row["frame"] for row in rows], f"Missing original frames from {name}")
        print(f"{name} original recording verified for same ZIP and resumed", flush=True)
        return previous
    output.mkdir(parents=True, exist_ok=False)
    width, height = size
    log = output / "Player.log"
    images = output / "Frames"
    observation_file = output / "FrameObservations.csv"
    perf = output / "PerformanceFrames.csv"
    wav = output / "Runtime.wav"
    arguments = ["-force-d3d11", "-screen-fullscreen", "0", "-screen-width", width, "-screen-height", height]
    # High resolution is sized as a normal client window; startup popup conversion can add nonclient borders.
    if width <= SIZE[0]:
        arguments.append("-popupwindow")
    arguments += ["-logFile", log, "-cropCapture", mode, images, seconds, stride, "-cropVariant", 0]
    if dry:
        arguments += ["-cropDry"]
    else:
        arguments += ["-cropFrameLog", observation_file]
    if realtime:
        arguments += ["-cropRealtime"]
    if audio:
        arguments += ["-cropAudioRealtime", wav]
    if performance:
        arguments += ["-cropPerformanceLog", perf]
    if ranges:
        arguments += ["-cropRanges", ranges]
    window_size = size if size[0] > SIZE[0] else None
    window_sizes = []
    write_json(output / "Command.json", {"cwd": str(player.parent), "argv": [str(player), *map(str, arguments)],
                                        "owned_inactive_desktop_window_size": window_size})
    start = datetime.now(UTC).isoformat()
    code = run(player, arguments, timeout=1400, window_size=window_size, window_observer=window_sizes.append)
    if window_size:
        write_json(output / "WindowSize.json", {"target_client_pixels": window_size, "observed_client_pixels": window_sizes,
                                               "window_scope": "new isolated desktop, launched player PID and UnityWndClass",
                                               "resize": "SetWindowPos with no activation, movement or z-order change"})
        require(window_sizes == [window_size], f"Owned Unity window did not reach {window_size}")
    log_text = text(log)
    renderer = re.search(r"^GPU_CROP (.+) mode=(\S+) screen=(\S+) realtime=(\S+) variant=0$", log_text, re.M)
    require(code == 0 and renderer is not None, f"Player exited {code} or no GPU renderer. See {log}")
    require(renderer.groups() == (GPU, mode, f"{width}x{height}", str(realtime)),
            f"Render settings differ: {renderer.groups()}")
    require(not re.search(r"^.*(?:Exception:|(?:^|\s)Error:\s|NullReferenceException)", log_text, re.M),
            f"Unity error in {log}")
    completions = records(log_text, "CAPTURE_CROP_DONE")
    require(len(completions) == 1, f"Expected a clean automated quit in {log}")
    captures = []
    results = records(log_text, "RESULT")
    if not dry:
        with observation_file.open(newline="", encoding="utf-8") as stream:
            for row in csv.DictReader(stream):
                index = int(row["frame"])
                match = int(row["match"])
                lost = any(x["match"] == str(match) and x["win"] == "False" for x in results)
                monitor_size = [int(row.get("width", width)), int(row.get("height", height))]
                captures.append({"t": index / 60, "frame": index, "gameTime": float(row["gameTime"]),
                                 "resolution": monitor_size, "view": row.get("view"), "scale": row.get("scale"),
                                 "match": match, "phase": row["phase"], "allies": int(row["allies"]),
                                 "enemies": int(row["enemies"]),
                                 "event": "defeat" if row["phase"] == "Result" and lost else row["phase"]})
        indices = [row["frame"] for row in captures]
        actual = sorted(int(p.stem.removeprefix("frame_")) for p in images.glob("frame_*.png"))
        require(len(actual) > 3 and actual == indices
                and len(indices) == len(set(indices)), f"Capture file/observation mismatch in {output}")
        require(ranges or all(b - a == stride for a, b in zip(indices, indices[1:])),
                f"Unexpected missing interval in {output}")
        size_samples = {}
        for row in captures:
            size_samples.setdefault(tuple(row["resolution"]), row)
        for row in [*size_samples.values(), captures[len(indices)//2], captures[-1]]:
            index = row["frame"]
            with Image.open(images / f"frame_{index:05}.png") as image:
                require(image.size == tuple(row["resolution"]) and image.convert("RGB").getcolors(64) is None,
                        f"Wrong resolution or blank capture in {output} at {index}")
    info = {**metadata(), "capture_started_at": start, "mode": mode, "scenario": name,
            "seed": 0, "resolution": list(size), "renderer": GPU, "clock": "realtime" if realtime else "fixed-60hz",
            "windows_zip_sha256": sha(WINDOWS_ZIP), "stride": stride, "ranges": ranges,
            "image_count": len(captures), "results": results, "completion": completions[0], "log": reference(attempt, log)}
    if audio:
        info["wav"] = reference(attempt, wav)
    if performance:
        info["performanceFrames"] = reference(attempt, perf)
    info["recipe"] = recipe
    if not dry:
        write_json(output / "FrameObservations.json", captures)
        info["frames"] = reference(attempt, output / "FrameObservations.json")
    write_json(output / "Run.json", info)
    print(f"{name} completed | {len(captures)} frames | {results}", flush=True)
    return info


def ensure_run(attempt, name, mode, **options):
    recorded = attempt / "game-evidence" / "RuntimeQA" / name / "Run.json"
    player = None if recorded.is_file() else extract_windows(attempt / f"WindowsExtract-{name}")
    return take(attempt, player, name, mode, resume=True, **options)


def get_run(attempt, name):
    info = read_json(attempt / "game-evidence" / "RuntimeQA" / name / "Run.json")
    identity = metadata()
    for key in ("artifact_id", "artifact_sha256", "rules_sha256"):
        require(info[key] == identity[key], f"{name} belongs to another attempt candidate")
    require(info["windows_zip_sha256"] == sha(WINDOWS_ZIP), f"{name} comes from a different ZIP")
    return info


def source(attempt, name):
    info = get_run(attempt, name)
    return info, text(check_reference(attempt, info["log"])), read_json(check_reference(attempt, info["frames"]))


def frame_path(attempt, name, index):
    return attempt / "game-evidence" / "RuntimeQA" / name / "Frames" / f"frame_{index:05}.png"


def selected_frame(attempt, name, row):
    target = attempt / "game-evidence" / "SelectedFrames" / f"{name}-{row['frame']:05}.png"
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(frame_path(attempt, name, row["frame"]), target)
    return target


def event_frame(rows, event, offset=0):
    wanted = float(event["t"]) + offset
    choices = [row for row in rows if row["match"] == int(event["match"]) and row["phase"] == "Battle"]
    return min(choices, key=lambda row: abs(row["gameTime"] - wanted))


def panels(attempt, name, items):
    path = attempt / "game-evidence" / "ReviewPanels" / f"{name}.png"
    path.parent.mkdir(parents=True, exist_ok=True)
    columns = 2 if len(items) > 1 else 1
    output = Image.new("RGB", (960 * columns, 573 * math.ceil(len(items) / columns)), "#252d2d")
    draw = ImageDraw.Draw(output)
    font = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 20)
    for i, (run_name, row, label) in enumerate(items):
        p = row["original"] if "original" in row else selected_frame(attempt, run_name, row)
        left, top = (i % columns) * 960, (i // columns) * 573
        with Image.open(p) as original:
            width, height = original.size
            output.paste(original.convert("RGB").resize((960, 540), Image.Resampling.NEAREST), (left, top))
        draw.text((left + 12, top + 546), f"{run_name} | {width}x{height} | match {row['match']} "
                  f"| t={row['gameTime']:.2f}s | frame {row['frame']} | {label}", fill="#f7f1d7", font=font)
    output.save(path)
    return path


def evidence(attempt, name, scenario, path, tags, reason, info, row=None):
    item = {**metadata(), **reference(attempt, path), "id": name, "scenario": scenario,
            "tags": tags, "reason": reason, "observed": True, "captured_at": info["captured_at"]}
    if row:
        item.update(frame_time=row["t"], observation=info["frames"])
    return item


def measurement(attempt, check, info, *files, **additional):
    value = {key: info[key] for key in ("artifact_id", "artifact_sha256", "rules_sha256", "captured_at",
                                       "scenario", "seed", "resolution", "renderer", "clock")}
    run_root = attempt.parent if attempt.name.startswith("attempt-") and attempt.parent.name == os.getenv("PIXEL2D_RUN_ID") else attempt
    value.update(rendering="hardware-gpu", evidence=[reference(run_root, item) for item in files], **additional)
    write_json(attempt / f"{check}.measurement.json", value)


def audit_gestures(log, costs):
    active = {}
    ended = []
    for event in records(log, "GESTURE"):
        identity = event["match"], event["id"]
        crop = int(event["crop"])
        before, after = (int(event[field]) for field in ("before", "after"))
        require(0 <= crop < len(costs) and before >= 0 and after >= 0,
                f"Gesture has invalid crop or balance: {event}")
        if event["stage"] == "start":
            require(identity not in active and all(row[:2] != identity for row in ended),
                    f"Duplicate gesture start: {event}")
            require(before == after, f"Starting a gesture mutated the balance: {event}")
            active[identity] = crop
            continue
        require(active.pop(identity, None) == crop, f"Gesture did not begin with its terminal crop: {event}")
        stage = event["stage"]
        if stage == "commit":
            require(re.fullmatch(r"bed[0-7]", event["target"]) and before - after == costs[crop],
                    f"Committed gesture does not debit exactly its own crop: {event}")
        else:
            require(stage in ("cancel", "reject") and before == after, f"Cancelled or rejected gesture mutated state: {event}")
        ended.append((*identity, event))
    require(ended and not active, "Capture omitted gestures or a gesture never reached a terminal event")
    return [event for _, _, event in ended]

def runtime_dir(attempt, name):
    return attempt / "game-evidence" / "RuntimeQA" / name


def notes_path(attempt, name):
    folder = attempt / "game-evidence" / "ReviewPanels"
    folder.mkdir(parents=True, exist_ok=True)
    return folder / name


def show_evidence(attempt, check, entries):
    write_json(attempt / f"{check}.evidence.json", entries)


def complete_text(path, content):
    serialized = json.dumps(content, ensure_ascii=False, separators=(",", ":"), allow_nan=False) + "\n"
    require(len(serialized) <= 8500, f"Complete review record exceeds inline budget: {path.name}")
    path.write_text(serialized, encoding="utf-8")


def normal_run(attempt, mode, *, image=False, size=SIZE):
    name = mode if image and size == SIZE else f"{mode}-dry" if size == SIZE else f"{mode}-{size[1]}"
    info = ensure_run(attempt, name, mode, size=size, dry=not image)
    return info, check_reference(attempt, info["log"])


def project_match(path, match=1):
    from convert_crop10_telemetry import project

    rows = [row for row in observed(text(path)) if row["match"] == match]
    require(rows and rows[0]["rules_sha256"] == metadata()["rules_sha256"]
            and rows[0]["rules_override"] is False, f"Unexpected runtime rule identity in {path}")
    return project(rows)


def normal_ledger(attempt, path, mode, match="1"):
    log = text(path)
    rules = read_json(ROOT / RULES_PATH)
    cap, jobs, summary = project_match(path, int(match))
    keys = ("RESULT", "START", "FIELD_RESULT", "PLANT", "GROW", "CUE", "PRODUCE")
    logs = {key: [x for x in records(log, key) if x.get("match") == match] for key in keys}
    result, = logs["RESULT"]
    start, = logs["START"]
    final, = logs["FIELD_RESULT"]
    cues = logs["CUE"]
    kills = {x["id"] for x in cues if x.get("key") == "death" and int(x["kind"]) >= 12}
    rewards = [x for x in cues if x.get("key") == "reward"]
    scheduled = sum(group["count"] for wave in rules["waves"] for group in wave["groups"])
    require({x["id"] for x in rewards} == kills and len(rewards) == len(kills) == int(result["kills"]),
            f"{mode} reward does not correspond one to one to enemy deaths")
    require(int(start["leaf"]) + int(result["earned"]) + int(result["refunded"]) - int(result["spent"])
            == int(result["leaf"]) == summary["final_leaf"], f"{mode} final leaves do not balance")
    require(all(x["progress"].split("->")[0] == x["progress"].split("->")[1] for x in logs["GROW"]),
            f"{mode} growth altered production progress")
    require(rules["cap"] == 20 and 120 <= scheduled <= 145
            and all(row["cap"] == rules["cap"] for row in cap["samples"])
            and int(result["peak"]) <= rules["cap"], f"{mode} violates normal ally cap")
    require(all(abs(float(x["x"])) < .3 for x in cues if x.get("key") == "spawn")
            and start["scene"] == result["scene"], f"{mode} changed center deployment or map")
    require(not records(log, "REPLACE") and not records(log, "PRIORITY") and not records(log, "PRODUCTION_MODE"),
            f"{mode} invoked a retired on-field management action")
    if result["win"] == "True":
        require(len(kills) == scheduled and [int(x["amount"]) for x in cues if x.get("key") == "wave"] == list(range(1, 7)),
                f"{mode} did not win against all {scheduled} planned enemies and six waves")
    require(len(logs["PRODUCE"]) == sum(row["count"] for row in summary["deployments"]),
            f"{mode} deployment receipts disagree")
    return result, final, summary


def report_telemetry(attempt, check, path, mode, data):
    cap, production, summary = data
    scope = {"scenario": mode, "input_policy": mode, "seed": 0, "environment": ENVIRONMENT}
    out = {**metadata(), "conditions": scope, "units": {"cap_saturation": "ratio", "production_wait": "job-seconds"},
           "raw_log": path.relative_to(attempt).as_posix(), "raw_log_sha256": sha(path), "match": 1,
           "cap": cap, "production": production, "summary": summary}
    write_json(attempt / f"{check}.telemetry.json", out)


def verify_strategy(attempt, check):
    mode = GAMES[check]
    _, path = normal_run(attempt, mode)
    result, _, summary = normal_ledger(attempt, path, mode)
    deploy = sum(x["count"] for x in summary["deployments"])
    require(result["win"] == "True" and 85 <= deploy <= 120 and 285 <= summary["seconds"] <= 455,
            f"{mode} did not win within 85–120 deployments and 285–455 combat seconds")
    report_telemetry(attempt, check, path, mode, project_match(path))
    print(mode, result, "deployments=", sum(x["count"] for x in summary["deployments"]), flush=True)


def window_value(cap, start, end):
    active = saturated = 0.0
    for before, after in zip(cap["samples"], cap["samples"][1:]):
        elapsed = max(0, min(end, after["t"]) - max(start, before["t"]))
        if before["phase"] == "ACTIVE":
            active += elapsed
            if before["allies"] == before["cap"]:
                saturated += elapsed
    require(active > 0, f"No active time for window {start}..{end}")
    return active, saturated


def wait_periods(production):
    jobs = {}
    waits = []
    for event in production["events"]:
        key, action = event["job_id"], event["event"]
        if action == "BLOCKED":
            jobs[key] = event["t"]
        else:
            waits.append((jobs.pop(key), event["t"]))
    require(not jobs, "Open production intervals after completed match")
    return waits


def cap_detail(cap, production, summary):
    from convert_crop10_telemetry import timed_cap, production_wait

    cap_result, wait_result = timed_cap(cap), production_wait(production)
    require(cap_result["status"] == wait_result["status"] == "MEASURED", "Incomplete cap/wait timeline")
    waits = wait_periods(production)
    whole_wait = wait_result["value"]["wait_seconds"]
    require(math.isclose(whole_wait, sum(end-start for start, end in waits), abs_tol=1e-8),
            "Production wait does not match the complete set of blocked job intervals")
    whole = cap_result["value"]
    end = cap["end"]
    late_active, late_capped = window_value(cap, 130, end)
    starts = [row["t"] for row in summary["wave_events"] if row["event"] == "wave"]
    wave_windows = []
    for a, b in zip([0, *starts], [*starts, end]):
        active, capped = window_value(cap, a, b)
        wait = sum(max(0, min(b, end) - max(a, start)) for start, end in waits)
        wave_windows.append([a, b, active, capped, wait])
    require(math.isclose(sum(w[-1] for w in wave_windows), whole_wait, abs_tol=1e-8),
            "Whole wait differs from the complete partition")
    # A 30s maximum can change slope when either end crosses an observed sample.
    candidates = {0, end-30}
    for row in cap["samples"]:
        for a in (row["t"], row["t"]-30):
            if 0 <= a <= end-30:
                candidates.add(a)
    def ratio(a):
        active, capped = window_value(cap, a, a+30)
        return capped / active
    a = max(sorted(candidates), key=ratio)
    longest = duration = 0
    for before, after in zip(cap["samples"], cap["samples"][1:]):
        duration = duration + after["t"]-before["t"] if (
            before["phase"] == "ACTIVE" and before["allies"] == before["cap"]) else 0
        longest = max(longest, duration)
    return {"wholeRatio": whole, "capSamples": len(cap["samples"]), "activeSeconds": cap_result["active_seconds"],
            "cappedSeconds": cap_result["capped_seconds"], "after130ActiveSeconds": late_active,
            "after130CappedSeconds": late_capped, "after130Ratio": late_capped/late_active,
            "longestContinuousCappedSeconds": longest,
            "waitPerActiveMinute": whole_wait*60/cap_result["active_seconds"],
            "maxRolling30": {"start": a, "end": a+30, "capRatio": ratio(a)},
            "wholeWaitJobSeconds": whole_wait, "blockedJobs": len(waits),
            "meanWaitPerBlockedJob": whole_wait/len(waits) if waits else None,
            "waveWindows": wave_windows}


def verify_late_production(attempt):
    metrics = {}
    failures = []
    for mode, wait_ceiling in (("wide", 322.90), ("line", 200)):
        info, raw = normal_run(attempt, mode)
        result, layout, summary = normal_ledger(attempt, raw, mode)
        deploy = sum(x["count"] for x in summary["deployments"])
        require(result["win"] == "True" and 85 <= deploy <= 120 and 285 <= summary["seconds"] <= 455,
                f"Invalid normal battle domain for late-production guard: {mode}")
        cap, jobs, _ = project_match(raw)
        detail = cap_detail(cap, jobs, summary)
        rows = observed(text(raw))
        observed_frames = [row for row in rows if row["type"] == "FRAME"]
        wave_outcomes = []
        for a, b, *_ in detail["waveWindows"]:
            block = [row for row in observed_frames if a <= row["t"] < b]
            ending = next(row for row in observed_frames if row["t"] >= b)
            alive_allies = [sum(p[5] > 0 and not p[2] for p in row["pawns"]) for row in block]
            require(block, f"No wave observation between {a} and {b}")
            cue = [row for row in rows if row["type"] == "CUE" and a <= row["t"] < b]
            wave_outcomes.append([len(block), ending["hp"], max(alive_allies), round(sum(alive_allies)/len(block), 4),
                                  max(r["enemies"] for r in block), round(sum(r["enemies"] for r in block)/len(block), 4),
                                  sum(c["key"] == "spawn" for c in cue),
                                  sum(c["key"] == "death" and c["kind"] < 12 for c in cue),
                                  sum(c["key"] == "death" and c["kind"] >= 12 for c in cue)])
        metric = {**detail, "raw": reference(attempt, raw), "outcome": summary["outcome"],
                  "result": result, "layout": layout, "deployments": summary["deployments"],
                  "waveObservedBattle": wave_outcomes,
                  "firstVaultDamageSample": next((row["t"] for row in observed_frames
                                                  if row["hp"] < observed_frames[0]["hp"]), None),
                  "policyDecisions": summary["policy_decisions"],
                  "sampledPlantGrowOrSaleReplantOpportunitySeconds":
                      summary["sampled_affordable_plant_grow_replace_seconds"]}
        metrics[mode] = metric
        if (detail["wholeRatio"] > .30 or detail["after130Ratio"] > .35
                or detail["longestContinuousCappedSeconds"] >= 30
                or any(window[3]/window[2] > .65 for window in detail["waveWindows"][3:])
                or detail["wholeWaitJobSeconds"] > wait_ceiling):
            failures.append(f"{mode} exceeds frozen production ceilings")
    output = notes_path(attempt, "gameplay-full.json")
    complete_text(output, {**metadata(), "measurements": metrics,
                           "waveWindowColumns": ["start", "end", "activeSeconds", "atCapSeconds", "waitJobSeconds"],
                           "waveBattleColumns": ["samples", "endingVaultHP", "peakAllies", "meanAlliesAtSamples",
                                                 "peakEnemies", "meanEnemiesAtSamples", "alliedDeployments",
                                                 "alliedLosses", "enemyLosses"],
                           "method": "60Hz clock; capped value held forward through gap <=.5s; summed completed blocked job lifetimes; each wave bucket ends at next start"})
    show_evidence(attempt, "late_production", [evidence(attempt, "complete-gameplay", "wide-and-line", output,
                  ["gameplay-full"], "Complete per-wave cap and production wait, with matched raw ledger and results", info)])
    require(not failures, "\n".join(failures))


def video_probe(path):
    from imageio_ffmpeg import get_ffmpeg_exe

    process = subprocess.run([get_ffmpeg_exe(), "-v", "error", "-xerror", "-i", str(path), "-an",
                              "-map", "0:v:0", "-progress", "pipe:1", "-nostats", "-f", "null", "-"],
                             capture_output=True, text=True, check=True, timeout=400)
    realized = dict(line.split("=", 1) for line in process.stdout.splitlines() if "=" in line)
    require(realized.get("progress") == "end", f"Video could not be decoded to its last frame: {path}")
    frames = int(realized["frame"])
    duration = int(realized["out_time_us"]) / 1_000_000
    require(frames > 3 and abs(frames/60-duration) <= 1/60, f"Expected 60fps video metadata: {path}")
    return {"decodedFrames": frames, "durationSeconds": duration}


def asset_receipt(attempt, path, info):
    return {**reference(attempt, path), **info, "bytes": path.stat().st_size}


def encode_videos(attempt, sections):
    from imageio_ffmpeg import get_ffmpeg_exe

    require(tuple(sections) == VIDEOS and all(sections.values()), "Missing a named release video recipe")
    videos = attempt / "Videos"
    videos.mkdir(exist_ok=True)
    ffmpeg = get_ffmpeg_exe()
    codec = ["-threads", "4", "-c:v", "libx264", "-preset", "veryfast", "-crf", "17", "-pix_fmt", "yuv420p"]
    report = {}
    for title, cuts in sections.items():
        parts, description = [], []
        for i, cut in enumerate(cuts):
            part = videos / f".{title}.{i}.mp4"
            if "baselineVideo" in cut:
                since, until = cut["since"], cut["until"]
                subprocess.run([ffmpeg, "-v", "error", "-xerror", "-y", "-ss", str(since),
                                "-i", str(cut["baselineVideo"]), "-t", str(until-since),
                                "-r", "60", *codec, str(part)], check=True, timeout=180)
                description.append({"baselineVideo": reference(attempt, cut["baselineVideo"]),
                                    "startSeconds": since, "endSeconds": until, "age": "protected Crop Defense 10"})
                parts.append(part)
                continue
            name = cut["scenario"]
            start = cut.get("firstFrame", 0)
            info = get_run(attempt, name)
            finish = cut["lastFrame"] if "lastFrame" in cut else int(info["completion"]["frames"])
            frames = [path for path in sorted((runtime_dir(attempt, name) / "Frames").glob("frame_*.png"))
                      if start <= int(path.stem.removeprefix("frame_")) <= finish]
            require(len(frames) > 3, f"No clip frames for {name}")
            frame_numbers = [int(p.stem.removeprefix("frame_")) for p in frames]
            stride = info["stride"]
            require(all(b-a == stride for a, b in zip(frame_numbers, frame_numbers[1:])),
                    f"Cannot encode an observational gap as continuous footage for {name}")
            sequence = videos / "EncodeFrames"
            sequence.mkdir()
            try:
                for ordinal, path in enumerate(frames):
                    os.link(path, sequence / f"frame_{ordinal:05d}.png")
                subprocess.run([ffmpeg, "-y", "-hide_banner", "-loglevel", "error", "-framerate", f"60/{stride}",
                                "-i", str(sequence / "frame_%05d.png"), "-vf", "scale=1280:720:flags=neighbor",
                                "-r", "60", *codec, str(part)], check=True, timeout=700)
            finally:
                scratch = sequence.resolve()
                require(scratch.parent == videos.resolve() and scratch.name == "EncodeFrames",
                        "Video scratch directory escaped its output folder")
                shutil.rmtree(scratch)
            description.append({"scenario": name, "firstFrame": frame_numbers[0], "lastFrame": frame_numbers[-1],
                                "resolution": info["resolution"], "renderedFrames": len(frames),
                                "captureStepHz": 60, "renderedFramesPerSecond": 60/stride,
                                "sourceFrames": info["frames"]})
            parts.append(part)
        result = videos / f"{title}.mp4"
        concat = videos / f".{title}.txt"
        concat.write_text("".join(f"file '{part.name}'\n" for part in parts), encoding="ascii")
        subprocess.run([ffmpeg, "-y", "-hide_banner", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i",
                        str(concat), "-c", "copy", "-movflags", "+faststart", str(result)], check=True, timeout=120)
        meta = video_probe(result)
        expected_duration = sum((r["lastFrame"] - r["firstFrame"])/60 + 1/r["renderedFramesPerSecond"]
                                if "firstFrame" in r else r["endSeconds"] - r["startSeconds"] for r in description)
        require(abs(meta["durationSeconds"] - expected_duration) <= len(description)/30 + .05,
                f"Decoded video time differs from continuous source windows for {title}")
        for path in [concat, *parts]:
            path.unlink()
        report[title] = asset_receipt(attempt, result, {**meta, "fixedGameStepHz": 60, "playbackGameSpeed": 1,
                    "actualGpuRender": True, "audio": "Separate realtime Unity listener WAV", "segments": description})
        print(f"Verified decoded video {result.name} | {meta['decodedFrames']} frames | {meta['durationSeconds']:.2f}s", flush=True)
    write_json(attempt / "VideoIndex.json", report)


def pinned_baseline(attempt, *members):
    from zipfile import ZipFile

    require(sha(BASELINE_ZIP) == BASELINE_ZIP_SHA, "Protected Crop Defense 10 visual archive bytes differ")
    folder = attempt / "game-evidence" / "Baseline10"
    folder.mkdir(parents=True, exist_ok=True)
    paths = []
    with ZipFile(BASELINE_ZIP) as bundle:
        for member in members:
            dest = folder / Path(member).name
            payload = bundle.read(member)
            if dest.exists():
                require(dest.read_bytes() == payload, f"Baseline copy changed: {dest.name}")
            else:
                dest.write_bytes(payload)
            paths.append(dest)
    return paths


def check_capture_identity(identity):
    require(identity["windows_zip_sha256"] == sha(WINDOWS_ZIP)
            and identity["rules_sha256"] == sha(ROOT / RULES_PATH),
            "Archived footage belongs to a different Windows ZIP or rules source")


def validate_packaged_capture(attempt):
    staging = read_json(attempt / "DeliveryChecks.json")
    require(staging["windowsZipSHA256"] == sha(WINDOWS_ZIP)
            and (staging["evidenceOnly"] or all(row["status"] == "PASS" for row in staging["checks"])),
            "Staged validation results do not match this Windows archive or the requested strict mode")
    for check in staging["checks"]:
        if check["status"] == "FAIL":
            rows = read_json(check_reference(attempt, check["retainedEvidence"]))
            require(check["detail"] and rows and all(check_reference(attempt, row).is_file() for row in rows),
                    f"No verified source retained for failed {check['check']} staging check")
    check_capture_identity(read_json(attempt / "CaptureIdentity.json"))
    require(all((attempt / name).is_file() for name in VISUAL_FILES), "Required QA capture receipts are incomplete")
    videos = read_json(attempt / "VideoIndex.json")
    require(set(videos) == set(VIDEOS), "One or more required encoded videos are missing")
    for entry in videos.values():
        path = check_reference(attempt, entry)
        require(path.stat().st_size == entry["bytes"] and entry["decodedFrames"] > 3
                and entry["durationSeconds"] > 0, f"Video index differs from decoded receipt for {path.name}")
    for log in sorted(name for name in VISUAL_FILES if name.endswith(".evidence.json")):
        for entry in read_json(attempt / log):
            check_reference(ROOT if entry.get("source") == "candidate" else attempt, entry)
            if "observation" in entry:
                check_reference(attempt, entry["observation"])
    for receipt in ("gpu_capture", "audio_evidence", "performance"):
        for ref in read_json(attempt / f"{receipt}.measurement.json")["evidence"]:
            check_reference(attempt, ref)


def verify_distribution(attempt):
    from zipfile import ZipFile

    smoke = ensure_run(attempt, "windows-smoke", "smoke", size=REVIEW_SIZE, seconds=4, stride=15)
    require(smoke["completion"]["stage"] == "Preparation" and not smoke["results"], "Game failed to start in preparation")
    full, log = normal_run(attempt, "wide", size=REVIEW_SIZE)
    result, _, _ = normal_ledger(attempt, log, "fresh 720p distribution")
    require(result["win"] == "True" and full["completion"]["stage"] == "Result", "Fresh Windows ZIP did not win a whole game")
    paths = [OUT / f"{PREFIX}{name}.zip" for name in ("Windows", "Unity-Source", "VisualAudioEvidence")]
    build_receipt = {}
    with ZipFile(paths[0]) as win:
        raw_identity = win.read("BuildIdentity.json")
        build_receipt = {"windowsBuildIdentitySHA256": sha256(raw_identity).hexdigest(),
                         "platform": "StandaloneWindows64"}
        source_hashes = json.loads(raw_identity)["sources"]
    with ZipFile(paths[1]) as source:
        require(source.testzip() is None, "Unity source archive CRC failed")
        for member, digest in source_hashes.items():
            with source.open(member) as stream:
                require(file_digest(stream, "sha256").hexdigest() == digest, f"Source differs from Windows build: {member}")
    build_receipt["matchedBuildInputFiles"] = len(source_hashes)
    videos = {}
    with ZipFile(paths[2]) as evidence_archive:
        require(evidence_archive.testzip() is None, "Visual/audio archive CRC failed")
        capture = json.loads(evidence_archive.read("CaptureIdentity.json"))
        check_capture_identity(capture)
        staged_checks = json.loads(evidence_archive.read("DeliveryChecks.json"))
        require(staged_checks["windowsZipSHA256"] == sha(WINDOWS_ZIP),
                "Packaged staging check statuses are not tied to this Windows ZIP")
        build_receipt["stagedCheckStatuses"] = {
            row["check"]: row["status"] for row in staged_checks["checks"]}
        index_raw = evidence_archive.read("VideoIndex.json")
        index = json.loads(index_raw)
        require(set(index) == set(VIDEOS), "Archived video inventory lacks an authorized required title")
        for title, row in index.items():
            member = f"Videos/{title}.mp4"
            with evidence_archive.open(member) as stream:
                digest = file_digest(stream, "sha256").hexdigest()
            count = evidence_archive.getinfo(member).file_size
            require(row["path"] == member and digest == row["sha256"] and count == row["bytes"]
                    and row["decodedFrames"] > 3 and abs(row["durationSeconds"] - row["decodedFrames"]/60) <= 1/60,
                    f"Archived video differs from actual validated VideoIndex: {member}")
            videos[title] = {"name": member, "bytes": count, "sha256": digest,
                             "durationSeconds": row["durationSeconds"], "decodedFrames": row["decodedFrames"]}
        require({name for name in evidence_archive.namelist() if name.startswith("Videos/")} ==
                {row["name"] for row in videos.values()}, "Undeclared movie or preview in release VisualAudio")
        build_receipt["videoIndexSHA256"] = sha256(index_raw).hexdigest()
    roots = {path.name: sha(path) for path in paths}
    sums = dict(line.split("  ", 1)[::-1] for line in (OUT / "SHA256SUMS.txt").read_text().splitlines())
    require(roots == sums, "SHA256SUMS differs from the three delivered archives")
    output = notes_path(attempt, "delivery-full.json")
    complete_text(output, {**metadata(), **build_receipt, "archives": [
        {"name": path.name, "bytes": path.stat().st_size, "sha256": roots[path.name]} for path in paths],
        "videos": list(videos.values()), "smokeRaw": smoke["log"], "fullWinRaw": full["log"],
        "verification": "Host compared ZIP member names, bytes and content digests to operating decoder VideoIndex. Independent review has index and hashes."})
    show_evidence(attempt, "distribution_smoke", [evidence(attempt, "complete-delivery", "archives", output,
                   ["delivery-full"], "All release ZIPs and each archived video reconciled against the observed file manifest", full)])

def case_markers(log):
    found = records(log, "CAPTURE_CASE")
    return {row["id"]: int(row["frame"]) for row in found}


def nearest_frame(rows, frame):
    row = min(rows, key=lambda item: abs(item["frame"] - frame))
    require(abs(row["frame"] - frame) <= 2, f"Missing original capture around frame {frame}")
    return row


def audit_plant_actions(log, ended):
    committed = [row for row in ended if row["stage"] == "commit"]
    signature = lambda row, slot: (row["match"], slot, int(row["crop"]), float(row["t"]))
    accepted = sorted(signature(row, int(row["target"].removeprefix("bed"))) for row in committed)
    actual = sorted(signature(row, int(row["slot"])) for row in records(log, "PLANT"))
    require(len(accepted) == len(actual) and all(x[:3] == y[:3] and abs(x[3]-y[3]) < .0051
                for x,y in zip(accepted, actual)), "A drag passed through as an extra/incorrect/missing actual plant action")
    return committed


def audit_ui_ledger(log, costs):
    matches = {}
    sales = []
    for row in observed(log):
        kind, mid = row["type"], row["match"]
        if kind == "START":
            matches[mid] = [row["initial_leaf"], {}]
        if kind != "ECONOMY":
            continue
        balance, investments = matches[mid]
        slot, cost, refund = row["slot"], row["cost"], row["credit"]
        net = balance + refund - cost
        require(net >= 0 and net == row["leaf"], f"UI action violated signed unit ledger: {row}")
        matches[mid][0] = net
        key = row["event"]
        if key == "PLANT":
            require(cost == costs[row["crop"]] and slot not in investments, f"Invalid double planting: {row}")
            investments[slot] = cost
        elif key == "GROW":
            require(slot in investments and cost > 0 and refund == 0, f"Invalid growth debit: {row}")
            investments[slot] += cost
        elif key == "SELL":
            invest = investments.pop(slot, None)
            require(invest is not None and cost == 0 and refund == (invest*40)//100,
                    f"Sale does not refund floor(40% of actual investment): {row}")
            sales.append(row)
        require(key not in {"REPLACE", "PRIORITY_ON", "PRIORITY_OFF", "PAUSE_PRODUCTION", "RESUME_PRODUCTION"},
                f"A retired legacy key altered economy/production: {row}")
    return sales


def controls(attempt, size):
    name = f"ui-{size[1]}"
    windows = "80-1020,2840-3430" if size == SIZE else "230-795"
    info = ensure_run(attempt, name, "ui", size=size, seconds=60, stride=2, ranges=windows)
    _, log, rows = source(attempt, name)
    costs = [crop["cost"][0] for crop in read_json(ROOT / RULES_PATH)["crops"]]
    ended = audit_gestures(log, costs)
    committed = audit_plant_actions(log, ended)
    require({int(row["crop"]) for row in committed} == set(range(4)), f"{name} is missing a successful crop gesture")
    sales = audit_ui_ledger(log, costs)
    return name, info, log, rows, committed, sales


def bookmarked(rows, log, *cases):
    markers = case_markers(log)
    require(all(case in markers for case in cases), f"Missing expected CAPTURE_CASE markers: {set(cases)-markers.keys()}")
    return [nearest_frame(rows, markers[case]) for case in cases]


def verify_ui_interactions(attempt):
    control = [controls(attempt, size) for size in (REVIEW_SIZE, SIZE, (2560, 1440))]
    resize = ensure_run(attempt, "ui-resize", "ui-resize", size=REVIEW_SIZE, seconds=60, stride=2, ranges="525-780")
    _, resize_log, resized = source(attempt, "ui-resize")
    costs = [crop["cost"][0] for crop in read_json(ROOT / RULES_PATH)["crops"]]
    resize_gestures = audit_gestures(resize_log, costs)
    resize_plants = audit_plant_actions(resize_log, resize_gestures)
    require({(1280,720), (1600,900)} <= {tuple(row["resolution"]) for row in resized}
            and "resize" in case_markers(resize_log)
            and any(row["reason"] == "resize" and row["stage"] == "cancel" for row in resize_gestures)
            and any(row["target"] == "bed1" for row in resize_plants),
            "Resize gesture did not cancel safely or failed valid re-entry at the new resolution")
    name, info, log, rows, committed, sales = control[1]
    require(sales and any(int(row["target"].removeprefix("bed")) == sold["slot"]
                          and float(row["t"]) > sold["t"] for sold in sales for row in committed),
            "Main UI test did not sell a bed and replant it by an actual second gesture")
    for control_id in ("plantGrow", "plantSell", "plantSellConfirm"):
        require(f"POINTER route=ui id={control_id}" in log, f"Actual pointer did not hit {control_id}")
    failures = [row for row in audit_gestures(log, [crop["cost"][0] for crop in read_json(ROOT / RULES_PATH)["crops"]])
                if row["stage"] != "commit"]
    reasons = {row["reason"] for row in [*failures, *resize_gestures]}
    expected = {"short", "locked", "occupied", "not-field", "ui", "outside",
                "escape", "right", "focus", "pause", "resize", "letterbox", "funds"}
    require(expected <= reasons, f"Missing UI rejection/cancellation reasons: {expected-reasons}")
    require(all(marker in log for marker in ("CAPTURE_UI audio-muted=True", "CAPTURE_UI audio-restored=True",
                                           "POINTER route=blocked-modal", "CAM_VIEW wheel", "CAM_VIEW map",
                                           "WARD_TARGETING active=False reason=sow")),
            "Missing active screen UI gating or settings route")
    ready = verify_ready_sale(attempt)
    start, commit, invalid, popup, sell, replant = bookmarked(
        rows, log, "drag-start", "drag-commit", "drop-invalid", "popup", "sell", "replant")
    grown = [row for row in observed(log) if row["type"] == "ECONOMY" and row["event"] == "GROW"]
    require(grown, "Actual popup never committed a paid growth")
    growth = event_frame(rows, grown[0], .05)
    require(abs(growth["gameTime"]-grown[0]["t"]-.05) <= 2/60, "Missing GPU observation at the actual growth")
    drag_panel = panels(attempt, "drag-good-invalid", [(name, start, "drag starts"),
                        (name, commit, "valid release"), (name, invalid, "invalid release")])
    management = panels(attempt, "popup-sell-grow", [(name, popup, "planted bed popup"),
                        (name, sell, "sale and release of bed"), (name, growth, "paid growth on another bed"),
                        (name, replant, "new drag replants")])
    others = [(n, bookmarked(row, player_log, "popup")[0], "popup")
              for n, _, player_log, row, *_ in control]
    others.append(("ui-resize", nearest_frame(resized, case_markers(resize_log)["resize"]), "after window resize"))
    sizes = panels(attempt, "ui-native-resolutions", others)
    report = notes_path(attempt, "input-audit.json")
    complete_text(report, {"scenarios": [{"name": n, "log": ri["log"],
                                          "commits": len(valid), "sales": len(sold)}
                                         for n, ri, _, _, valid, sold in control],
                           "resize": resize["log"], "readySale": ready, "differentRejectedReasons": sorted({row["reason"] for row in failures}),
                           "basis": "Synthetic down/hold/up through actual screen route and observed cash drawer"})
    show_evidence(attempt, "ui_interactions", [
        evidence(attempt, "drag-good-invalid", name, drag_panel, ["drag-commit-invalid"],
                 "Actual captured down, valid and invalid releases with one immutable crop identity", info),
        evidence(attempt, "popup-sell-grow", name, management, ["popup-sell-grow"],
                 "Raw world-popup and observed confirmed sale and growth", info),
        evidence(attempt, "ui-native-resolutions", name, sizes, ["ui-multires"],
                 "Native 720/1080/1440 and nonfullscreen resize frame observations", info),
        evidence(attempt, "input-audit", name, report, ["input-audit"],
                 "Complete compact covered input conditions and source log hashes", info)])
    return [start["frame"], commit["frame"], invalid["frame"]], [popup["frame"], sell["frame"], growth["frame"], replant["frame"]]


def verify_ready_sale(attempt):
    ready = ensure_run(attempt, "sale-ready-dry", "sale-ready", dry=True)
    log = text(check_reference(attempt, ready["log"]))
    sale, = [r for r in records(log, "SELL") if r["waiting"] == "True"]
    events = observed(log)
    paid, = [r for r in events if r["type"] == "ECONOMY" and r["event"] == "SELL"]
    cancelled, = [r for r in events if r["type"] == "JOB" and r["event"] == "CANCELLED"
                  and r["reason"] == "SOLD"]
    require(paid["slot"] == cancelled["slot"] == int(sale["slot"])
            and paid["tick"] == cancelled["tick"] and paid["credit"] == int(sale["refund"])
            and int(sale["refund"]) == int(sale["investment"])*40//100
            and int(sale["before"])+int(sale["refund"]) == int(sale["leaf"]),
            "A live sale failed to release its owned ready job with one exact refund")
    require({"ready-sale", "max-stage-disabled"} <= case_markers(log).keys()
            and "POINTER route=ui id=plantGrow enabled=False" in log
            and "POINTER route=ui id=plantSellConfirm enabled=True" in log, "Missing actual mature growth or queued sale click")
    return {"sale": sale, "job": cancelled, "log": ready["log"]}


def validate_no_sow_retry(log, results):
    require(len(results) == 2 and [row["win"] for row in results] == ["False", "True"]
            and all(int(results[0][field]) == 0 for field in ("kills", "spent"))
            and float(results[0]["hp"]) == 0 and results[0]["scene"] == results[1]["scene"],
            "Expected actual no-sow defeat and a successful same-scene retry")
    start_first, start_second = records(log, "START")
    prep, = [row for row in records(log, "PREP") if row["next"] == "2"]
    expected = read_json(ROOT / RULES_PATH)["baseHP"]
    require(prep["leaf"] == "0" and prep["plots"] == "8_empty" and prep["units"] == prep["shots"] == "0"
            and float(prep["hp"]) == float(start_first["hp"]) == float(start_second["hp"]) == expected
            and float(prep["t"]) == 0, "Retry initial state did not reset exactly")
    require(any(row["match"] == "1" and row["stage"] == "cancel" and row["reason"] == "result"
                for row in records(log, "GESTURE")), "End of game failed to cancel an in-flight drag")
    for prefix in ("PLANT", "PRODUCE"):
        rows = records(log, prefix)
        require(rows and {row["match"] for row in rows} == {"2"}, f"Unexpected actions from unplanted initial run: {prefix}")


def verify_failure(attempt):
    short = ensure_run(attempt, "defeat", "defeat", size=REVIEW_SIZE, seconds=145)
    info, raw, rows = source(attempt, "defeat")
    lost = next(x for x in rows if x["event"] == "defeat")
    # The in-scene preparation appears before LiveStart assigns the next match number.
    restarted = next(x for x in rows if x["frame"] > lost["frame"] and x["phase"] == "Preparation")
    first_deploy = next(x for x in records(raw, "PRODUCE") if x["match"] == "2")
    continuation = event_frame(rows, first_deploy, .2)
    done = ensure_run(attempt, "retry-complete", "defeat", dry=True, size=REVIEW_SIZE, seconds=535)
    log_path = check_reference(attempt, done["log"])
    validate_no_sow_retry(text(log_path), done["results"])
    result, _, _ = normal_ledger(attempt, log_path, "second match", match="2")
    sheet = panels(attempt, "defeat-retry", [("defeat", lost, "actual zero HP"),
                   ("defeat", restarted, "same scene reset"), ("defeat", continuation, "first deployment after reset")])
    show_evidence(attempt, "failure_path", [
        evidence(attempt, "defeat-retry", "defeat", sheet, ["novice-retry"],
                 "Observed loss, same-scene preparation, and actual second deployment", short)])
    return min(int(info["completion"]["frames"]), continuation["frame"] + 12*60)


def novice_readout(attempt, mode):
    info = ensure_run(attempt, f"{mode}-dry", mode, size=REVIEW_SIZE, dry=True)
    path = check_reference(attempt, info["log"])
    raw = text(path)
    result, layout, _ = normal_ledger(attempt, path, mode, match="1")
    plants = [row for row in records(raw, "PLANT") if row["match"]=="1"]
    vault, = [row for row in records(raw, "VAULT_SUMMARY") if row["match"]=="1"]
    base_events = [row for row in observed(raw)
                   if row["match"]==1 and row["type"]=="CUE" and row["key"]=="base"]
    if base_events:
        require(abs(float(vault["first_hit"])-base_events[0]["t"]) < .0001
                and int(vault["wave"]) == base_events[0]["wave"],
                f"{mode} first breach is not tied to first actual base hit")
    require(plants and 5 <= float(plants[0]["t"]) <= 10, f"{mode} lacked the observed novice opening delay")
    if mode == "guided":
        require({int(row["crop"]) for row in plants} == set(range(4)), "Guided replay did not plant all four crops")
    return {"raw": info["log"], "outcome": result, "firstPlant": plants[0],
            "layout": layout, "firstVaultHit": vault,
            "firstMatchPlants": len(plants)}


def verify_novice(attempt):
    name = "novice"
    default = ensure_run(attempt, name, name, size=REVIEW_SIZE, stride=4)
    info, log, rows = source(attempt, name)
    result, layout, summary = normal_ledger(attempt, check_reference(attempt, info["log"]), name)
    inputs = records(log, "PLANT")
    require(inputs and 5 <= float(inputs[0]["t"]) <= 10, "Novice did not actually delay first planting 5–10s")
    first_plant = event_frame(rows, inputs[0], .15)
    results_view = next(row for row in rows if row["phase"] == "Result")
    sheet = panels(attempt, "novice-run", [(name, first_plant, "delayed first deliberate sow"),
                   (name, results_view, f"actual replay {summary['outcome']}")])
    proof = notes_path(attempt, "novice-result.json")
    complete_text(proof, {"raw": info["log"], "firstPlant": inputs[0], "result": result, "layout": layout,
                          "deployments": summary["deployments"], "kind": "Scripted novice policy",
                          "guidedFourCrops": novice_readout(attempt, "guided"),
                          "plantedFailureControl": novice_readout(attempt, "novice-fail")})
    show_evidence(attempt, "novice", [
        evidence(attempt, "novice-actual", name, sheet, ["novice-replay"],
                 "Delayed actual synthetic-input novice and its outcome", default),
        evidence(attempt, "novice-result", name, proof, ["novice-result"],
                 "Candidate-locked outcome with actual first sow time", default)])
    return first_plant["frame"], results_view["frame"]

def attack_cues(log, *, probe=False):
    if not probe:
        return [row for row in observed(log) if row["type"] == "CUE"]
    rows = []
    for row in records(log, "CUE"):
        for key in ("match", "kind", "id", "action_id", "target_id", "related_action_id"):
            row[key] = int(row[key])
        for key in ("t", "x", "y", "origin_x", "origin_y", "radius", "duration", "value"):
            row[key] = float(row[key])
        row["tick"] = round(row["t"] * 60)
        rows.append(row)
    return rows


def matched_attack_sequences(cues):
    profiles = read_json(ROOT / RULES_PATH)["enemies"]
    victim_radii = {(row["match"], row["id"]): profiles[row["kind"]-12]["radius"]
                    for row in cues if row["key"] == "enemy" and 12 <= row["kind"] < 12+len(profiles)}
    sequences = {}
    active = {}
    for row in cues:
        key, kind = row["key"], row["kind"]
        if kind not in range(12) or key not in {"attack_start", "attack_release", "attack_hit", "attack_cancel"}:
            continue
        action = row["match"], row["action_id"], kind, row["id"]
        require(row["action_id"] > 0, f"Missing actual attack ID: {row}")
        if key == "attack_start":
            require(row["duration"] > 0, f"Empty windup: {row}")
            active[action] = {"start": row, "release": None, "hits": []}
        elif key == "attack_cancel":
            active.pop(action, None)
        elif action in active:
            trace = active[action]
            if key == "attack_release":
                require(trace["release"] is None, f"Duplicate actual release for {action}")
                trace["release"] = row
            elif trace["release"] is not None:
                impact = trace["release"]
                require(trace["start"]["t"] < impact["t"] <= row["t"]
                        and row["value"] > 0 and row["target_id"] > 0,
                        f"Invalid hit linked to action: {row}")
                if kind >= 9:
                    radius = victim_radii.get((row["match"], row["target_id"]))
                    require(radius is not None and impact["radius"] > 0
                            and math.hypot(impact["x"]-row["x"], impact["y"]-row["y"])
                            <= impact["radius"] + radius*.25 + .003,
                            f"Pepper damage outside actual footprint-adjusted release radius: {row}")
                require(all(hit["target_id"] != row["target_id"] for hit in trace["hits"]),
                        f"Same victim hit twice by one action: {row}")
                trace["hits"].append(row)
                sequences.setdefault(kind, trace)
    return sequences, cues


def phase_panel(attempt, name, scenarios):
    folder = attempt / "game-evidence" / "SelectedFrames"
    folder.mkdir(exist_ok=True, parents=True)
    # The native screenshots are stored whole. Review strips crop the central action area for legible comparison.
    height = 186
    sheet = Image.new("RGB", (1600, 28+len(scenarios)*height), "#23312b")
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 20)
    for i, label in enumerate(("Windup", "Actual release", "Actual victim hit", "Recovery sample")):
        draw.text((400*i+12, 4), label, font=font, fill="#f6e1ad")
    for j, (scenario, kind, rows) in enumerate(scenarios):
        for i, row in enumerate(rows):
            path = selected_frame(attempt, scenario, row)
            with Image.open(path) as original:
                width, full_height = original.size
                cut = original.crop((int(width*.32), int(full_height*.39), int(width*.85), int(full_height*.85)))
                cut.thumbnail((396, height-26), Image.Resampling.NEAREST)
                sheet.paste(cut.convert("RGB"), (i*400+(400-cut.width)//2, 28+j*height))
            draw.text((i*400+10, 28+j*height+height-24),
                      f"kind {kind:02} | {row['gameTime']:.2f}s / {row['frame']}", font=font, fill="#f6e1ad")
    result = notes_path(attempt, name+".png")
    sheet.save(result)
    return result


def verify_attacks(attempt):
    mode = "attack"
    info = ensure_run(attempt, mode, mode, size=REVIEW_SIZE, seconds=56, stride=1)
    _, log, rows = source(attempt, mode)
    cues = attack_cues(log, probe=True)
    selected, _ = matched_attack_sequences(cues)
    markers = case_markers(log)
    require({row["id"] for row in records(log, "CAPTURE_CASE")} >= {f"attack-{kind}" for kind in range(12)}
            and len(records(log, "ATTACK_PROBE")) == 12, "Attack stage omitted a scripted probe setting")
    require(set(selected) == set(range(12)), f"Missing actual synchronized attack phases: {set(range(12))-selected.keys()}")
    seen_ignites = [row for row in cues if row["kind"] == 11 and row["key"] in {"ignite", "burn_refresh"}
                    and row["target_id"] > 0]
    mature = {(row["kind"], row["key"]) for row in cues}
    require(seen_ignites and {(2,"shield"), (5,"charge"), (8,"pierce"), (11,"burn_end")} <= mature
            and len(selected[8]["hits"]) >= 2 and all(len(selected[k]["hits"]) >= 2 for k in (9,10,11)),
            "Probe failed to observe mature shield, charge, same-action pierce, pepper area or complete burn lifecycle")
    normal_logs = {mode: normal_run(attempt, mode)[1] for mode in GAMES.values()}
    normal_attacks = {}
    for normal_mode, path in normal_logs.items():
        actual, _ = matched_attack_sequences(attack_cues(text(path)))
        for kind, sequence in actual.items():
            normal_attacks.setdefault(kind, {"scenario": normal_mode, "kind": kind, "action": sequence["start"]["action_id"],
                                             "time": sequence["start"]["t"]})
    require(set(normal_attacks) == set(range(12)),
            f"Normal GPU battles did not exercise actual contact for these crop tiers: {set(range(12))-normal_attacks.keys()}")
    proof, group, slices = {}, [], []
    for kind, phases in sorted(selected.items()):
        start, release, hits = phases["start"], phases["release"], phases["hits"]
        window_start = markers[f"attack-{kind}"]
        window_end = markers.get(f"attack-{kind+1}", rows[-1]["frame"]+1)
        within = [row for row in rows if window_start <= row["frame"] < window_end]
        def shot(event, offset):
            if "capture_frame" not in event:
                return event_frame(within, event, offset)
            chosen = min(window_end-1, int(event["capture_frame"]) + round(offset*60))
            return nearest_frame(within, chosen)
        windup_frame = shot(start, min(start["duration"]*.45, .16))
        firing = shot(release, .02)
        landed = shot(hits[0], .05)
        recovered = shot(hits[-1], .30)
        linked = [windup_frame, firing, landed, recovered]
        group.append((mode, kind, linked))
        proof[str(kind)] = {"action": start["action_id"], "actor": start["id"],
                            "targetIds": [hit["target_id"] for hit in hits],
                            "damage": sum(hit["value"] for hit in hits), "capFrames": [row["frame"] for row in linked],
                            "ticks": [start["tick"], release["tick"], hits[0]["tick"]],
                            "actualEventFrames": [event.get("capture_frame") for event in (start, release, hits[0])]}
        slices.append({"scenario": mode, "firstFrame": max(window_start, windup_frame["frame"]-14),
                       "lastFrame": min(window_end-1, recovered["frame"]+25)})
    anatomy = notes_path(attempt, "actual-attack-IDs.json")
    complete_text(anatomy, {"probe": info["log"], "normal": {k:reference(attempt,v) for k,v in normal_logs.items()},
                            "normalAttacks": normal_attacks, "phases": proof, "matureBurnContacts": len(seen_ignites)})
    entries = []
    for label, phases, tag in (("all12", group, "attack-12"), ("pepper", group[9:], "pepper-motion")):
        image = phase_panel(attempt, f"sequence-{label}", phases)
        entries.append(evidence(attempt, "sequence-"+label, mode, image, [tag],
                                "Actual original preparation, release, contact and recovery frames with linked damage", info))
    entries.append(evidence(attempt, "actual-attack-IDs", mode, anatomy, ["attack-signals"],
                            "All 12 sparse per-action anchors and real normal pepper cases", info))
    show_evidence(attempt, "attack_sequences", entries)
    return slices


def verify_tactical(attempt):
    normal, path = normal_run(attempt, "wide")
    logs = {"wide": text(path)}
    infos = {"wide": normal}
    for mode in ("ward", "ward-miss"):
        infos[mode] = ensure_run(attempt, f"{mode}-dry", mode, dry=True)
        logs[mode] = text(check_reference(attempt, infos[mode]["log"]))
    aims = {mode: records(log, "CAPTURE_WARD") for mode, log in logs.items() if mode != "wide"}
    require(all(len(rows) == 1 for rows in aims.values()) and aims["ward"][0]["warning"] == aims["ward-miss"][0]["warning"],
            "Two ward conditions did not select the same live boss warning")
    action = int(aims["ward"][0]["warning"])
    related = {"telegraph", "telegraph_rear"}
    report = {}
    for mode, log in logs.items():
        normal_ledger(attempt, check_reference(attempt, infos[mode]["log"]), mode)
        events = observed(log)
        warnings = [x for x in events if x.get("key") in related and x["action_id"] == action]
        hits = [x for x in events if x.get("key") == "boss_hit" and x["action_id"] == action]
        require(len(warnings) == 1 and bool(hits), f"{mode} missing real linked boss damage")
        warning = warnings[0]
        prefix = [x for x in events if x["type"] != "START" and x["t"] <= warning["t"]]
        if mode == "wide":
            control_prefix = prefix
        require(prefix == control_prefix and warning == report.get("wide", {"warning": warning})["warning"],
                f"{mode} changed game before matched ward warning")
        debits = [x for x in events if x.get("event") == "WARD"]
        casts = [x for x in events if x.get("key") == "ward_start"]
        require(len(debits) == len(casts) == int(mode != "wide"), f"{mode} cast more wards than expected")
        rejects = records(log, "WARD_REJECT")
        if casts:
            cost = read_json(ROOT / RULES_PATH)["wardCost"]
            invalid = [row for row in rejects if float(row["cooldown"]) == 0]
            cooling = [row for row in rejects if float(row["cooldown"]) > 0]
            require(debits[0]["cost"] == casts[0]["amount"] == cost and debits[0]["tick"] == casts[0]["tick"]
                    and len(invalid) == int(mode == "ward-miss") and len(cooling) == 1
                    and all(int(row["leaf"]) == debits[0]["leaf"]+cost for row in invalid)
                    and int(cooling[0]["leaf"]) == debits[0]["leaf"],
                    f"Invalid ward cast or missing nondebit rejects: {mode}")
        blocks = [x for x in events if x.get("key") == "ward_block" and x["related_action_id"] == action]
        require(all(casts and block["action_id"] == casts[0]["action_id"] and block["value"] > 0 for block in blocks),
                f"{mode} prevention is not tied to a single paid ward")
        report[mode] = {"raw": infos[mode]["log"], "warning": warning, "impact": hits, "cast": casts,
                        "prevention": sum(x["value"] for x in blocks), "blocks": blocks, "rejects": rejects}
    good, wrong = report["ward"]["cast"][0], report["ward-miss"]["cast"][0]
    require(math.hypot(good["x"]-wrong["x"], good["y"]-wrong["y"]) > good["radius"]+wrong["radius"]
            and report["ward"]["prevention"] > max(report["wide"]["prevention"], report["ward-miss"]["prevention"]),
            "Targeted placement did not prevent more actual damage than either matched control")
    shown, clips = [], []
    for mode in ("ward", "ward-miss"):
        aim = int(aims[mode][0]["frame"])
        start, finish = aim-30, aim+130
        capture = ensure_run(attempt, mode, mode, seconds=math.ceil(finish/60)+1, stride=1, ranges=f"{start}-{finish}")
        _, cut_log, frames = source(attempt, mode)
        require(records(cut_log, "CAPTURE_WARD") == aims[mode], f"{mode} image replay diverged from comparison")
        impact = event_frame(frames, report[mode]["impact"][0], .05)
        shown.extend([(mode, nearest_frame(frames, aim+11), "aim"),
                      (mode, impact, "linked actual hit")])
        clips.append({"scenario": mode, "firstFrame": start, "lastFrame": finish})
    image = panels(attempt, "ward-controls", shown)
    path = notes_path(attempt, "ward-matched.json")
    complete_text(path, {mode: {**row, "impact": len(row["impact"]), "blocks": len(row["blocks"])}
                         for mode, row in report.items()})
    show_evidence(attempt, "tactical", [
        evidence(attempt, "ward-match", "ward-paired", image, ["ward-match"],
                 "Identical pre-warning live trace with actually spent ward and nonzero connected prevention", capture),
        evidence(attempt, "ward-matched", "ward-paired", path, ["ward-audit"],
                 "Action/cost/geometry comparison and raw trace identities", capture)])
    return clips

def verify_gpu(attempt):
    wide, _ = normal_run(attempt, "wide", image=True)
    _, wide_log, wide_rows = source(attempt, "wide")
    line, line_path = normal_run(attempt, "line")
    ending = case_markers(text(line_path))["win"]
    line_window = f"7200-7680,{ending-150}-{ending+108}"
    ensure_run(attempt, "line-ending", "line", seconds=math.ceil((ending+108)/60)+1, ranges=line_window)
    _, line_log, line_rows = source(attempt, "line-ending")
    require(records(line_log, "RESULT") == records(text(line_path), "RESULT"),
            "Alternative result images differ from completed raw trace")
    outcome = [(name, next(row for row in rows if row["phase"] == "Result"), "actual result")
               for name, rows in (("wide", wide_rows), ("line-ending", line_rows))]
    results = panels(attempt, "two-normal-results", outcome)
    details = {}
    for name, log in (("wide", wide_log), ("line", line_log)):
        result, = records(log, "RESULT")
        final, = records(log, "FIELD_RESULT")
        require(result["win"] == "True", f"{name} result capture did not win")
        details[name] = final["final"]
    crops = [Counter(item.split(":")[0] for item in detail.split(",")) for detail in details.values()]
    require(crops[0] != crops[1], "Normal end composition is not distinct")
    ensure_run(attempt, "close", "close", size=SIZE, seconds=49, ranges="2280-2860")
    _, _, near = source(attempt, "close")
    prior_paths = pinned_baseline(attempt, "game-evidence/SelectedFrames/wide-00432.png",
                                  "game-evidence/SelectedFrames/close-02570.png")
    ui = []
    for run_name, rows, previous, idx in (("wide", wide_rows, prior_paths[0], 432), ("close", near, prior_paths[1], 2570)):
        row = nearest_frame(rows, idx)
        ui.extend([("10 "+run_name, {**row, "original": previous}, "same step and resolution"),
                   (run_name, row, "11 candidate")])
    comparison = panels(attempt, "crop10-vs-crop11", ui)

    baseline = ROOT.parent / "QualityGate/Runs/Crop11-Preparation/IsolatedGPU20/game-evidence/RuntimeQA/stress20"
    previous = read_json(baseline / "Run.json")
    require(previous["windows_zip_sha256"] == "679b2e5f41d543f57b5ad5f49c8f939146050181052a4a33c736970ae0a29845"
            and previous["resolution"] == list(REVIEW_SIZE) and previous["stride"] == 1
            and previous["image_count"] == 601
            and sha(baseline / "FrameObservations.json") == previous["frames"]["sha256"]
            and sha(baseline / "Player.log") == previous["log"]["sha256"],
            "Protected 10 capture-only 20v20 motion metadata differs")
    pin = attempt / "game-evidence" / "Baseline10" / "Stress20"
    pin.mkdir(parents=True, exist_ok=True)
    for file in ("Run.json", "FrameObservations.json", "Player.log"):
        shutil.copy2(baseline / file, pin / file)
    controls20 = read_json(pin / "FrameObservations.json")
    stress = []
    clips = []
    for n in (20, 40):
        name = f"stress{n}"
        ensure_run(attempt, name, name, size=REVIEW_SIZE, seconds=40, stride=1, ranges="650-1250")
        current, log, rows = source(attempt, name)
        require(f"STRESS_DIAGNOSTIC allies={n} enemies={n}" in log, f"Missing actual rendered {n}v{n} branch")
        require(len(rows) >= 60, f"Controlled {n}v{n} range is too short to review movement")
        frame = max(rows, key=lambda row: row["allies"]*row["enemies"])
        anchor = frame["frame"]
        if n == 20:
            old = nearest_frame(controls20, anchor)
            png = baseline / "Frames" / f"frame_{anchor:05}.png"
            shutil.copy2(png, pin / png.name)
            stress.append(("10 stress20", {**old, "original": pin/png.name}, "prior same 20v20 tick"))
        stress.append((name, frame, f"controlled {n}v{n}"))
        clips.append({"scenario": name, "firstFrame": rows[0]["frame"], "lastFrame": rows[-1]["frame"]})
    movement = panels(attempt, "movement-density", stress)
    opening = min((row for row in wide_rows if row["phase"] == "Battle"), key=lambda row: abs(row["gameTime"]-14))
    peak = max(wide_rows, key=lambda row: row["allies"]*row["enemies"])
    draw = panels(attempt, "normal-battle-scale", [("wide", opening, "opening"), ("wide", peak, "largest joint on-field count")])
    show_evidence(attempt, "gpu_capture", [
        evidence(attempt, "crop10-vs-crop11", "protected-10-and-11", comparison, ["ui-compare"],
                 "Pinned 10 originals with actual 11 native GPU default and close route", wide),
        evidence(attempt, "movement-density", "stress-20-40", movement, ["movement-pair"],
                 "Same 20v20 view/count/tick using each version's rules, then separate 40v40 stress. Same-rule movement numbers are in movement-full.", current),
        evidence(attempt, "two-normal-results", "wide-and-line", results, ["normal-results"],
                 "Unassisted real final matches with separate crop layouts", wide),
        evidence(attempt, "normal-battle-scale", "wide", draw, ["normal-density"],
                 "Actual opening and observed largest simultaneous product of allies and enemies", wide)])
    measurement(attempt, "gpu_capture", wide, results, comparison, movement,
                check_reference(attempt, wide["log"]))
    return clips, baseline


def runtime_measurement(attempt):
    # Real-time simulation can finish later than the fixed-clock replay.
    info = ensure_run(attempt, "realtime", "wide", size=REVIEW_SIZE, seconds=420, dry=True,
                      realtime=True, audio=True, performance=True)
    require(len(info["results"]) == 1, "Runtime measurement did not reach real match result")
    return runtime_dir(attempt, "realtime"), info, text(check_reference(attempt, info["log"]))


def verify_audio(attempt):
    folder, info, log = runtime_measurement(attempt)
    wav = folder / "Runtime.wav"
    maximum = clipped = total = squares = 0
    with wave.open(str(wav), "rb") as mix:
        require((mix.getframerate(), mix.getnchannels(), mix.getsampwidth()) == (48000, 2, 2),
                "Unity mix must be PCM 48kHz stereo 16 bits")
        expected_samples = 2 * mix.getnframes()
        seconds = mix.getnframes() / mix.getframerate()
        while block := mix.readframes(1 << 16):
            samples = array("h", block)
            levels = [abs(x) for x in samples]
            maximum = max(maximum, max(levels))
            clipped += sum(x >= 32767 for x in levels)
            squares += sum(x * x for x in samples)
            total += len(samples)
    end, = records(log, "CROP_AUDIO_CAPTURE_END")
    require(total > 0 and total == expected_samples == int(end["samples"]) and int(end["blocks"]) > 0,
            "Unity mix samples did not reach the declared PCM and listener counts")
    rms = math.sqrt(squares / total) / 32768
    peak = maximum / 32768
    cues = {x["key"] for x in records(log, "CROP_AUDIO_EVENT")}
    summary = {"seconds": seconds, "peak": peak, "rms": rms, "clipped": clipped, "dropped": int(end["dropped"]),
               "hardware_muted": "hardware_muted=true" in log, "cues": sorted(cues),
               "missing_assets": [line for line in log.splitlines() if line.startswith("CROP_AUDIO_MISSING ")]}
    report = folder / "AudioSummary.json"
    write_json(report, summary)
    require(summary["hardware_muted"] and not summary["missing_assets"] and not clipped and not summary["dropped"] and .04 < peak < .97
            and rms > .001 and abs(float(end["seconds"]) - seconds) < .05
            and abs(float(info["completion"]["wall"]) - seconds) < 4
            and {"start", "plant", "wave", "boss", "hit", "attack_potato", "attack_carrot",
                 "attack_wheat", "attack_pepper"} <= cues and {"victory", "defeat"} & cues,
            f"Unity mix integrity or event coverage failed: {summary}")
    measurement(attempt, "audio_evidence", info, wav, report, folder / "Player.log")
    write_json(attempt / "audio_evidence.evidence.json", [
        evidence(attempt, "audio-integrity", "realtime", report, ["audio-integrity"],
                 "Real Unity listener WAV integrity and actual sampled event coverage", info)])


def prior_realtime(attempt):
    prepared = ROOT.parent / "QualityGate/Runs/Crop11-Preparation/MatchedRealtime10"
    prior_path = prepared / "PerformanceSummary.json"
    prior = read_json(prior_path)
    require(prior["mode"] == "wide" and prior["renderer"] == GPU and prior["clock"] == "realtime"
            and prior["resolution"] == list(REVIEW_SIZE) and prior["allyBand"] == [10,20]
            and prior["rulesSHA256"] == "fd770e16d389db8011e363d7dea3ac6066da41c7520da352618145df1583ae71",
            "Original realtime comparator differs from protected 10 rules, mode or sampling population")
    output = attempt / "game-evidence" / "Baseline10" / "Realtime"
    output.mkdir(parents=True, exist_ok=True)
    sources = [prior_path, *(check_reference(prepared, prior[key]) for key in ("raw", "log", "changes", "identity"))]
    for path in sources:
        shutil.copy2(path, output / path.name)
    with (output / Path(prior["raw"]["path"]).name).open(newline="", encoding="utf-8") as stream:
        timeline = list(csv.DictReader(stream))
    raw_values = sorted(float(row["unscaledDeltaTimeMs"]) for row in timeline)
    require(len(timeline) == prior["samples"] and all(10 <= int(row["allies"]) <= 20 for row in timeline),
            "Prior frame population inconsistent with its raw data")
    for key, pct in (("p50Ms", .50), ("p95Ms", .95), ("p99Ms", .99)):
        require(math.isclose(raw_values[int((len(raw_values)-1)*pct)], prior[key], abs_tol=1e-9),
                "Prior percentile summary differs from its original frame sample")
    return {**prior, "copiedEvidence": [reference(attempt, output / src.name) for src in sources]}


def verify_performance(attempt):
    folder, info, log = runtime_measurement(attempt)
    raw = check_reference(attempt, info["performanceFrames"])
    with raw.open(encoding="utf-8", newline="") as stream:
        samples = list(csv.DictReader(stream))
    require(all(10 <= int(row["allies"]) <= 20 for row in samples), "Sample outside comparable alive ally load [10, 20]")
    times = sorted(float(row["unscaledDeltaTimeMs"]) for row in samples)
    records_in_log = records(log, "PERFORMANCE")
    require(len(records_in_log) == 1 and len(times) >= 1000
            and len(times) == int(records_in_log[0]["denseFrames"])
            and all(math.isfinite(t) and t > 0 for t in times), "Incomplete real-time frame population")
    percentile = lambda fraction: times[int((len(times)-1)*fraction)]
    p50, p95, p99 = (percentile(fraction) for fraction in (.50, .95, .99))
    require(p95 <= 20.00 and p99 <= 20.50
            and abs(float(records_in_log[0]["p95Ms"])-p95) <= .011
            and abs(float(records_in_log[0]["p99Ms"])-p99) <= .011,
            f"Real-time performance off threshold/raw aggregate: p95 {p95:.4f}, p99 {p99:.4f}")
    path = folder / "PerformanceSummary.json"
    old = prior_realtime(attempt)
    write_json(path, {"samples": len(times), "mode": "wide 720p realtime, allies 10–20", "p50Ms": p50,
                      "p95Ms": p95, "p99Ms": p99, "fps": 1000*len(times)/sum(times),
                      "minCounts": min(int(row["allies"]) for row in samples),
                      "maxCounts": max(int(row["allies"]) for row in samples),
                      "meanAllies": sum(int(row["allies"]) for row in samples)/len(samples),
                      "meanEnemies": sum(int(row["enemies"]) for row in samples)/len(samples),
                      "prior10": old})
    measurement(attempt, "performance", info, raw, path, check_reference(attempt, info["log"]))
    show_evidence(attempt, "performance", [evidence(attempt, "realtime-frame-times", "realtime", path,
                  ["real-frame-times"], "Exact frame clock at comparable 10–20 ally load", info)])


def baseline_movie(attempt, baseline):
    from imageio_ffmpeg import get_ffmpeg_exe

    folder = attempt / "game-evidence" / "Baseline10" / "Stress20"
    result = folder / "10-stress20-fixed60.mp4"
    subprocess.run([get_ffmpeg_exe(), "-v", "error", "-y", "-framerate", "60", "-start_number", "650",
                    "-i", str(baseline / "Frames/frame_%05d.png"), "-frames:v", "601",
                    "-c:v", "libx264", "-pix_fmt", "yuv420p", str(result)], check=True, timeout=120)
    require(video_probe(result)["decodedFrames"] == 601, "Protected 10 20v20 clip did not preserve every source step")
    return result


def short_slice(rows_or_frame, *, name="ui-1080", seconds=1):
    frame = rows_or_frame
    return {"scenario": name, "firstFrame": max(0, frame-int(.65*60)),
            "lastFrame": frame+int(seconds*60)}


def delivery(attempt, *, evidence_only=False):
    results = []

    def validate(check, operation, retainable=False):
        try:
            value = operation()
        except ValueError as error:
            record = {"check": check, "status": "FAIL", "detail": str(error)}
            source = attempt / f"{check}.evidence.json"
            if evidence_only and retainable and source.is_file():
                record["retainedEvidence"] = reference(attempt, source)
                print(f"Staging preserved a failed {check}: {error}", flush=True)
            else:
                raise
        else:
            record = {"check": check, "status": "PASS"}
            return value
        finally:
            if "record" in locals():
                results.append(record)

    # The late check creates its producer traces before either strategy validation runs.
    validate("late_production", lambda: verify_late_production(attempt), retainable=True)
    for check in reversed(GAMES):
        validate(check, lambda: verify_strategy(attempt, check))
    for check in ("regression", "baseline", "stress"):
        validate(check, lambda: diagnostics(attempt, check), retainable=check in {"baseline", "stress"})
    ward = validate("tactical", lambda: verify_tactical(attempt))
    inputs, manage = validate("ui_interactions", lambda: verify_ui_interactions(attempt))
    attacks = validate("attack_sequences", lambda: verify_attacks(attempt))
    novice_open, novice_result = validate("novice", lambda: verify_novice(attempt))
    last_retry = validate("failure_path", lambda: verify_failure(attempt))
    movement, baseline = validate("gpu_capture", lambda: verify_gpu(attempt))
    validate("performance", lambda: verify_performance(attempt))
    validate("audio_evidence", lambda: verify_audio(attempt))
    old_motion = baseline_movie(attempt, baseline)
    line = get_run(attempt, "line-ending")
    line_clips = [{"scenario": "line-ending", "firstFrame": int(a), "lastFrame": int(b)}
                  for a,b in (segment.split("-") for segment in line["ranges"].split(","))]
    _, wide_log, _ = source(attempt, "wide")
    wide_result = case_markers(wide_log)["win"]
    write_json(attempt / "DeliveryChecks.json", {"scope": "Standalone staged evidence checks before formal Finalize",
               "evidenceOnly": evidence_only, "windowsZipSHA256": sha(WINDOWS_ZIP), "checks": results})
    entries = [
        [{"scenario": "ui-1080", "firstFrame": inputs[0]-42, "lastFrame": inputs[-1]+132}],
        [short_slice(x) for x in manage],
        attacks,
        [{"baselineVideo": old_motion, "since": 0, "until": 601/60}, *movement],
        [{"scenario": "wide", "lastFrame": wide_result+108}],
        [short_slice(novice_open, name="novice", seconds=7), short_slice(novice_result, name="novice", seconds=1.5),
         {"scenario": "defeat", "firstFrame": 0, "lastFrame": last_retry}],
        [*line_clips, *ward],
    ]
    encode_videos(attempt, dict(zip(VIDEOS, entries, strict=True)))
    write_json(attempt / "CaptureIdentity.json", {**metadata(), "windows_zip_sha256": sha(WINDOWS_ZIP),
               "scope": "Exact Windows x64 ZIP plus original isolated protected 10 motion comparison",
               "automatedInput": "synthetic DirectInput down/hold/release via actual camera/HUD route",
               "movieTime": "GPU fixed 60Hz timeline at 1×", "mixTime": "separate realtime listener"})
    validate_packaged_capture(attempt)


def diagnostics(attempt, check):
    from verify_diagnostics11 import verify_diagnostics
    return verify_diagnostics(attempt, check)


def main():
    checks = {"gpu_capture": verify_gpu, "failure_path": verify_failure, "audio_evidence": verify_audio,
              "performance": verify_performance, "distribution_smoke": verify_distribution,
              "late_production": verify_late_production, "tactical": verify_tactical,
              "ui_interactions": verify_ui_interactions, "attack_sequences": verify_attacks,
              "novice": verify_novice, "delivery": delivery}
    diagnostic_checks = ("regression", "baseline", "stress")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("check", choices=(*checks, *diagnostic_checks, *GAMES))
    parser.add_argument("--attempt-dir", type=Path, help="Standalone outputs outside the candidate")
    parser.add_argument("--evidence-only", action="store_true",
                        help="Keep complete staging evidence for failed production or diagnostic thresholds")
    args = parser.parse_args()
    require(args.check != "delivery" or args.attempt_dir, "Delivery capture requires an explicit staging directory")
    require(not args.evidence_only or args.check == "delivery", "Evidence-only capture is a standalone delivery operation")
    attempt = (args.attempt_dir or Path(os.environ["PIXEL2D_ATTEMPT_DIR"])).resolve()
    require(not attempt.is_relative_to(ROOT), "QA output must stay outside the Unity source")
    attempt.mkdir(parents=True, exist_ok=True)
    if args.attempt_dir:
        digest = sha(WINDOWS_ZIP) if WINDOWS_ZIP.is_file() else sha(ROOT / RULES_PATH)
        os.environ.update(PIXEL2D_ATTEMPT_DIR=str(attempt), PIXEL2D_CANDIDATE_ID=f"crop11-staging-{digest[:12]}",
                          PIXEL2D_CANDIDATE_SHA256=digest, PIXEL2D_RULES_SHA256=sha(ROOT / RULES_PATH))
    if args.check == "delivery":
        delivery(attempt, evidence_only=args.evidence_only)
    elif args.check in GAMES:
        verify_strategy(attempt, args.check)
    elif args.check in diagnostic_checks:
        diagnostics(attempt, args.check)
    else:
        checks[args.check](attempt)


if __name__ == "__main__":
    main()
