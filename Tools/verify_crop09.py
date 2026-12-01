"""Verify the exact Windows archive on noninteractive GPU desktops."""

from array import array
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import csv
from datetime import UTC, datetime
from functools import partial
import json
import math
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from uuid import uuid4
import wave

from PIL import Image, ImageDraw, ImageFont

from isolated_player import run
from package_crop09 import ROOT, WINDOWS_ZIP, extract_windows, sha, write_json


GPU = "Direct3D11 NVIDIA GeForce RTX 4060 Ti"
SIZE = (1920, 1080)
REVIEW_SIZE = (1280, 720)
BATTLE_LIMIT = 510
ENVIRONMENT = "GPU_D3D11_1920x1080_FIXED_60HZ"
VIDEOS = (
    "01_Overview_and_Controls", "02_Battle_Pacing_Full_Balanced", "03_Battle_Pacing_Alternative",
    "04_Adaptive_Response_and_Crop_Value", "05_Formation_Stress_and_Boss", "06_Defeat_and_Retry",
)
VISUAL_FILES = ("gpu_capture.evidence.json", "gpu_capture.measurement.json", "failure_path.evidence.json",
                "performance.measurement.json", "audio_evidence.measurement.json", "performance.evidence.json",
                "audio_evidence.evidence.json", "strategy_a.telemetry.json", "strategy_b.telemetry.json",
                "strategy_a.evidence.json", "strategy_b.evidence.json", "CaptureIdentity.json", "VideoIndex.json")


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
    output = attempt / "RuntimeQA" / name
    if resume and (output / "Run.json").is_file():
        previous = get_run(attempt, name)
        require(previous["mode"] == mode and previous["resolution"] == list(size)
                and previous["stride"] == stride and previous["ranges"] == ranges
                and previous["clock"] == ("realtime" if realtime else "fixed-60hz")
                and (previous["image_count"] == 0) == dry, f"Existing run has different conditions: {name}")
        check_reference(attempt, previous["log"])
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
    arguments = ["-force-d3d11", "-screen-fullscreen", "0", "-screen-width", width, "-screen-height", height,
                 "-popupwindow", "-logFile", log, "-cropCapture", mode, images, seconds, stride,
                 "-cropVariant", 0]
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
                captures.append({"t": index / 60, "frame": index, "gameTime": float(row["gameTime"]),
                                 "match": match, "phase": row["phase"], "allies": int(row["allies"]),
                                 "enemies": int(row["enemies"]),
                                 "event": "defeat" if row["phase"] == "Result" and lost else row["phase"]})
        indices = [row["frame"] for row in captures]
        actual = sorted(int(p.stem.removeprefix("frame_")) for p in images.glob("frame_*.png"))
        require(len(actual) > 3 and actual == indices
                and len(indices) == len(set(indices)), f"Capture file/observation mismatch in {output}")
        require(ranges or all(b - a == stride for a, b in zip(indices, indices[1:])),
                f"Unexpected missing interval in {output}")
        for index in (indices[0], indices[len(indices) // 2], indices[-1]):
            with Image.open(images / f"frame_{index:05}.png") as image:
                require(image.size == size and image.convert("RGB").getcolors(64) is None,
                        f"Wrong resolution or blank capture in {output} at {index}")
    info = {**metadata(), "capture_started_at": start, "mode": mode, "scenario": name,
            "seed": 0, "resolution": list(size), "renderer": GPU, "clock": "realtime" if realtime else "fixed-60hz",
            "windows_zip_sha256": sha(WINDOWS_ZIP), "stride": stride, "ranges": ranges,
            "image_count": len(captures), "results": results, "completion": completions[0], "log": reference(attempt, log)}
    if not dry:
        write_json(output / "FrameObservations.json", captures)
        info["frames"] = reference(attempt, output / "FrameObservations.json")
    write_json(output / "Run.json", info)
    print(f"{name} completed | {len(captures)} frames | {results}", flush=True)
    return info


def get_run(attempt, name):
    info = read_json(attempt / "RuntimeQA" / name / "Run.json")
    identity = metadata()
    for key in ("artifact_id", "artifact_sha256", "rules_sha256"):
        require(info[key] == identity[key], f"{name} belongs to another attempt candidate")
    require(info["windows_zip_sha256"] == sha(WINDOWS_ZIP), f"{name} comes from a different ZIP")
    return info


def source(attempt, name):
    info = get_run(attempt, name)
    return info, text(check_reference(attempt, info["log"])), read_json(check_reference(attempt, info["frames"]))


def frame_path(attempt, name, index):
    return attempt / "RuntimeQA" / name / "Frames" / f"frame_{index:05}.png"


def selected_frame(attempt, name, row):
    target = attempt / "SelectedFrames" / f"{name}-{row['frame']:05}.png"
    target.parent.mkdir(exist_ok=True)
    shutil.copy2(frame_path(attempt, name, row["frame"]), target)
    return target


def event_frame(rows, event, offset=0):
    wanted = float(event["t"]) + offset
    choices = [row for row in rows if row["match"] == int(event["match"]) and row["phase"] == "Battle"]
    return min(choices, key=lambda row: abs(row["gameTime"] - wanted))


def panels(attempt, name, items):
    path = attempt / "Review" / f"{name}.png"
    path.parent.mkdir(exist_ok=True)
    columns = 2 if len(items) > 1 else 1
    output = Image.new("RGB", (960 * columns, 573 * math.ceil(len(items) / columns)), "#252d2d")
    draw = ImageDraw.Draw(output)
    font = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 20)
    for i, (run_name, row, label) in enumerate(items):
        p = selected_frame(attempt, run_name, row)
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


def normal_ledger(log, mode, *, match="1", expect_details=True):
    def match_records(name):
        return [row for row in records(log, name) if row.get("match") == match]

    result, = match_records("RESULT")
    start, = match_records("START")
    final, = match_records("FIELD_RESULT")
    crops = Counter(x.split(":")[0] for x in final["final"].split(","))
    plants, growth, changes = (match_records(name) for name in ("PLANT", "GROW", "REPLACE"))
    answers = match_records("PRODUCE")
    cues = match_records("CUE")
    kills = {x["id"] for x in cues if x["key"] == "death" and int(x["kind"]) >= 12}
    rewards = [x for x in cues if x["key"] == "reward"]
    earned = sum(int(x["amount"]) for x in rewards)
    spent = sum(int(x["cost"]) for x in plants + growth + changes)
    refunded = sum(int(x["refund"]) for x in changes)
    require({x["id"] for x in rewards} == kills and len(rewards) == len(kills) == int(result["kills"]),
            f"{mode} reward does not correspond one to one to enemy deaths")
    require([earned, spent, refunded] == [int(result[k]) for k in ("earned", "spent", "refunded")]
            and int(start["leaf"]) + earned + refunded - spent == int(result["leaf"]), f"{mode} leaf mismatch")
    require(all(x["progress"].split("->")[0] == x["progress"].split("->")[1] for x in growth),
            f"{mode} growth failed to preserve progress")
    require(all(0 <= int(x["allies"]) <= 40 for x in answers) and int(result["peak"]) <= 40,
            f"{mode} exceeds ally cap")
    require(all(abs(float(x["x"])) < .3 for x in cues if x["key"] == "spawn"),
            f"{mode} allied deployment moved away from center")
    require(start["scene"] == result["scene"], f"{mode} changed scenes before the result")
    if expect_details:
        require("POINTER route=ui id=resultDetails" in log, f"{mode} never opened results details")
    require(any(x["key"] == "wave" for x in cues) and growth and answers and plants, f"{mode} empty gameplay")
    return {"result": result, "layout": final, "composition": crops, "activity": {
            "plants": len(plants), "growth": len(growth), "replacements": len(changes), "deployments": len(answers)}}


def check_controls(log, size):
    scale = size[0] // 640
    required = ["CAM_VIEW wheel", f"scale={scale}", "POINTER route=overview", "PAUSE True", "PAUSE False",
                "POINTER route=blocked-ui", "REJECT", "PLANT match=1 slot=0"]
    if size != SIZE:
        required.append("POINTER route=letterbox")
    require(all(marker in log for marker in required), f"Missing controls markers: {[x for x in required if x not in log]}")
    require(sum(row["slot"] == "1" for row in records(log, "PLANT")) == 1, "Duplicate planting from one selection")


def control_evidence(attempt):
    ui = []
    for name, size in (("controls720", REVIEW_SIZE), ("controls1080", SIZE), ("controls1440", (2560, 1440))):
        info, log, rows = source(attempt, name)
        check_controls(log, size)
        ui.append((name, min(rows, key=lambda row: abs(row["t"] - 8.75)), "default camera"))
    _, _, zoom = source(attempt, "controls1080")
    ui.append(("controls1080", min(zoom, key=lambda row: abs(row["t"] - 5.7)), "zoom"))
    sheet = panels(attempt, "controls-resolutions", ui)
    return sheet, evidence(attempt, "ui-resolutions", "controls", sheet, ["ui-720p", "ui-1080p", "ui-1440p"],
                           "Actual default views at each native resolution, plus exercised camera overview and zoom", info)


def boss_pairs(log):
    prefix = 'CROP09_TELEMETRY {"type":"CUE",'
    cues = [json.loads(line.removeprefix("CROP09_TELEMETRY ")) for line in log.splitlines() if line.startswith(prefix)]
    pairs = {}
    for warning, impact in (("telegraph", "splash"), ("telegraph_rear", "splash_rear")):
        for cue in cues:
            if cue["key"] != warning or cue["kind"] != 16 or cue["action_id"] <= 0:
                continue
            hit = next((x for x in cues if x["key"] == impact and x["kind"] == 16
                        and x["match"] == cue["match"] and x["action_id"] == cue["action_id"]), None)
            if hit is None:
                continue
            delay = float(hit["t"]) - float(cue["t"])
            require(delay >= 0.15 and abs(delay - float(cue["duration"])) <= .12
                    and all(cue[key] == hit[key] for key in ("x", "y", "radius")),
                    f"Boss warning and hit timing/area differ: {cue}, {hit}")
            if any(x["key"] == "boss_hit" and x["match"] == hit["match"] and x["action_id"] == hit["action_id"]
                   and x["amount"] > 0 for x in cues):
                pairs[warning] = (cue, hit)
                break
    return pairs


def verify_gpu(attempt, *, resume=False):
    extract_to = "WindowsExtractGpu" if not resume else f"WindowsExtractGpuResume-{uuid4().hex[:8]}"
    player = extract_windows(attempt / extract_to)
    capture_run = partial(take, resume=resume)
    with ThreadPoolExecutor(max_workers=2) as desktop:
        battles = [desktop.submit(capture_run, attempt, player, name, name) for name in ("wide", "line")]
        for capture in battles:
            capture.result()
        responses = [desktop.submit(capture_run, attempt, player, name, name, size=REVIEW_SIZE, stride=4)
                     for name in ("adapt-static", "adapt")]
        for capture in responses:
            capture.result()
    for name, size in (("controls720", REVIEW_SIZE), ("controls1080", SIZE), ("controls1440", (2560, 1440))):
        capture_run(attempt, player, name, "camera", size=size, seconds=20)
    for count in (16, 40):
        capture_run(attempt, player, f"stress{count}", f"stress{count}", size=REVIEW_SIZE, seconds=40)
    capture_run(attempt, player, "close", "close", size=SIZE, seconds=49, ranges="2280-2860")

    info, log, rows = source(attempt, "wide")
    line_info, line_log, _ = source(attempt, "line")
    summary = {name: normal_ledger(content, name) for name, content in (("wide", log), ("line", line_log))}
    write_json(attempt / "RuntimeQA" / "NormalComparison.json", summary)
    require(all(x["result"]["win"] == "True" for x in summary.values())
            and summary["wide"]["composition"] != summary["line"]["composition"],
            "Both normal input policies must win with different final crop counts")

    active = [row for row in rows if row["phase"] == "Battle"]
    duration = float(info["results"][0]["t"])
    open_row, mid_row, late_row = (
        min(active, key=lambda row: abs(row["gameTime"] - time)) for time in (6, duration / 2, duration * .84))
    empty_front = [row for row in active if row["enemies"] == 0 and row["allies"] > 0]
    require(empty_front, "No normal between-engagement formation available")
    formation = max(empty_front, key=lambda row: (row["allies"], row["t"]))
    peak = max(rows, key=lambda row: (row["allies"], row["phase"] == "Battle", row["t"]))
    battle = panels(attempt, "battle-pacing", [
        ("wide", open_row, "opening"), ("wide", mid_row, "midbattle"),
        ("wide", formation, f"waiting, {formation['allies']} allies"), ("wide", late_row, "late battle")])
    entries = [evidence(attempt, "battle-pacing", "wide", battle, ["opening", "midbattle", "latebattle", "formation"],
                        "Same full fixed-step game, sampled at opening, midpoint, strongest observed idle formation and late battle", info),
               evidence(attempt, "max-density", "wide", selected_frame(attempt, "wide", peak),
                        ["max-density"], "Latest battle frame tied for largest sampled ally count", info, peak)]

    boss = {}
    for run_name, run_info, run_log in (("wide", info, log), ("line", line_info, line_log)):
        for pattern, pair in boss_pairs(run_log).items():
            boss.setdefault(pattern, (run_name, run_info, *pair))
    require(set(boss) == {"telegraph", "telegraph_rear"}, "Need both boss windup-to-damage pairs in an actual normal game")
    clips = []
    boss_frames = []
    for pattern, (name, run_info, warning, hit) in boss.items():
        _, _, sequence = source(attempt, name)
        warning_frame = event_frame(sequence, warning, .12)
        hit_frame = event_frame(sequence, hit, .04)
        before_hit = event_frame(sequence, hit, -.12)
        start = max(2, warning_frame["frame"] - 45)
        ending = hit_frame["frame"] + 70
        sequential = f"{name}-boss-{pattern}"
        capture_run(attempt, player, sequential, name, seconds=math.ceil(ending / 60) + 1, stride=1,
                    ranges=f"{start}-{ending}")
        second_info, second_log, second_rows = source(attempt, sequential)
        require(boss_pairs(second_log).get(pattern) == (warning, hit), f"Deterministic boss sequence changed: {sequential}")
        for row in second_rows:
            selected_frame(attempt, sequential, row)
        clips.append([sequential, start, ending])
        for row, label in ((warning_frame, f"{pattern} warning"), (before_hit, "before impact"), (hit_frame, "actual impact")):
            boss_frames.append((name, row, label))
    boss_sheet = panels(attempt, "boss-sequences", boss_frames)
    entries.append(evidence(attempt, "boss-sequences", "wide-and-line", boss_sheet,
                            ["boss-telegraph", "boss-impact"],
                            "Both normal boss warning/impact pairs share action, location and radius and inflicted damage", info))

    adapt_info, adapt_log, adapt_rows = source(attempt, "adapt")
    _, static_log, static_rows = source(attempt, "adapt-static")
    growth = records(adapt_log, "GROW")
    replace = records(adapt_log, "REPLACE")
    require(len(replace) > 0 and growth and not records(static_log, "REPLACE"), "Adaptation input path did not replace a crop")
    management = panels(attempt, "growth-and-replacement", [
        ("adapt", event_frame(adapt_rows, growth[0], -.25), "before growth"),
        ("adapt", event_frame(adapt_rows, growth[0], .20), "after growth"),
        ("adapt", event_frame(adapt_rows, replace[0], -.25), "replacement confirmation"),
        ("adapt", event_frame(adapt_rows, replace[0], .20), "after replacement")])
    entries.append(evidence(attempt, "growth-replacement", "adapt", management,
                            ["growth-replacement"], "Player input log selects actual growth and replacement boundaries", adapt_info))

    ui_sheet, ui_evidence = control_evidence(attempt)
    entries.append(ui_evidence)

    stress_rows = []
    for count in (16, 40):
        _, stress_log, stress = source(attempt, f"stress{count}")
        require(f"STRESS_DIAGNOSTIC allies={count} enemies={count} not_normal_play=true" in stress_log,
                f"Missing controlled {count} vs {count} stress case")
        stress_rows.append((f"stress{count}", max(stress, key=lambda row: row["allies"] * row["enemies"]),
                            f"{count} vs {count}, forced diagnostic"))
    near_info, near_log, near = source(attempt, "close")
    require("CAM_VIEW wheel native=320x180" in near_log, "Close-up camera route was not exercised")
    stress_sheet = panels(attempt, "stress-and-closeup", [
        *stress_rows, ("close", near[len(near) // 2], "close camera, normal combat")])
    entries.append(evidence(attempt, "stress-and-closeup", "stress-and-close", stress_sheet, ["stress", "close-camera"],
                            "Separate forced density controls and close-up during regular play", near_info))

    snippets = attempt / "Review" / "raw-outcome.txt"
    lines = []
    for name in ("wide", "line", "adapt", "adapt-static"):
        _, run_log, _ = source(attempt, name)
        lines.append(f"[{name}]")
        lines.extend(line for line in run_log.splitlines() if line.startswith((
            "GPU_CROP ", "RESULT ", "FIELD_RESULT ", "REPLACE ", "PRIORITY ", "PRODUCTION_MODE ", "CAPTURE_CROP_DONE ")))
    for pattern, (name, _, warning, hit) in boss.items():
        lines.append(f"[{name}: {pattern}]")
        _, run_log, _ = source(attempt, name)
        wanted = {warning["key"], hit["key"], "boss_hit"}
        for raw in run_log.splitlines():
            if raw.startswith('CROP09_TELEMETRY {"type":"CUE",') and f'"action_id":{warning["action_id"]},' in raw:
                row = json.loads(raw.removeprefix("CROP09_TELEMETRY "))
                if row["key"] in wanted:
                    lines.append(raw)
                    wanted.remove(row["key"])
    require(sum(len(line) + 1 for line in lines) <= 10000, "Raw review excerpt exceeded the direct-delivery budget")
    snippets.write_text("\n".join(lines) + "\n", encoding="utf-8")
    entries.append(evidence(attempt, "raw-outcome", "normal-policies", snippets, ["raw-outcome"],
                            "Native GPU identity, command results, warning/impact and final crop records from four policy logs", info))
    for name, path in (("candidate-policy", ROOT / "Assets/Farm/CropPolicy.cs"),
                       ("candidate-rules", ROOT / "Assets/Resources/Crop07/Rules.json")):
        require(path.is_file(), f"Read-only review source is missing: {path}")
        entries.append({**metadata(), **reference(ROOT, path), "id": name, "scenario": "crop09",
                        "tags": [], "observed": True, "source": "candidate",
                        "reason": "Current candidate source for independent rule and observation-only policy review"})
    write_json(attempt / "gpu_capture.evidence.json", entries)
    measurement(attempt, "gpu_capture", info, attempt / "RuntimeQA" / "wide" / "Player.log", battle, boss_sheet,
                ui_sheet, additional_resolutions=[REVIEW_SIZE, (2560, 1440)])
    replace_frame = event_frame(adapt_rows, replace[0])["frame"]
    static_frame = event_frame(static_rows, replace[0])["frame"]
    write_json(attempt / "RuntimeQA" / "ClipPlan.json", {
        "boss": clips, "adapt-static": static_frame, "adapt": replace_frame, "formation": formation["frame"]})


def check_no_sow_and_reset(log, results):
    starts = records(log, "START")
    starts_by_id = {x["match"]: x for x in starts}
    require(set(starts_by_id) == {"1", "2"}, "First loss did not enter the second match")
    first = next(x for x in results if x["match"] == "1")
    require(first["win"] == "False" and float(first["hp"]) == 0 and int(first["kills"]) == 0
            and int(first["spent"]) == 0 and not any(x["match"] == "1" for x in records(log, "PLANT")),
            "First attempt did not produce an actual no-sow defeat")
    require(re.search(r"^PREP scene=\S+ next=2 leaf=0 plots=8_empty hp=100 units=0 shots=0 t=0.00$", log, re.M)
            and starts_by_id["1"]["scene"] == starts_by_id["2"]["scene"]
            and all(starts_by_id["1"][key] == starts_by_id["2"][key] for key in ("hp", "leaf", "t"))
            and any(x["match"] == "2" for x in records(log, "PRODUCE")), "Retry did not reset and produce from same scene")


def verify_complete_retry(attempt, player, *, resume=False):
    info = take(attempt, player, "retry-complete", "defeat", size=REVIEW_SIZE,
                seconds=480, dry=True, resume=resume)
    log = text(check_reference(attempt, info["log"]))
    check_no_sow_and_reset(log, info["results"])
    audit = normal_ledger(log, "complete retry", match="2", expect_details=False)
    require(len(info["results"]) == 2 and audit["result"]["win"] == "True"
            and info["completion"]["stage"] == "Result" and info["completion"]["match"] == "2",
            "Same-scene retry did not finish a complete new victorious game")
    output = attempt / "RuntimeQA" / "retry-complete" / "EconomyAudit.json"
    write_json(output, audit)
    notes = attempt / "Review" / "complete-retry.txt"
    notes.write_text("\n".join(line for line in log.splitlines() if line.startswith((
        "GPU_CROP ", "PREP ", "START ", "RESULT ", "FIELD_RESULT ", "CAPTURE_CROP_DONE "))) + "\n", encoding="utf-8")
    return evidence(attempt, "complete-retry", "defeat", notes, ["retry-complete"],
                    "Full raw second-match outcome and economy were checked following a fresh no-sow loss", info)


def verify_failure(attempt):
    player = extract_windows(attempt / "WindowsExtractFailure")
    take(attempt, player, "defeat", "defeat", size=REVIEW_SIZE, seconds=145)
    info, log, rows = source(attempt, "defeat")
    check_no_sow_and_reset(log, info["results"])
    lost = next(row for row in rows if row["event"] == "defeat")
    before = min(rows, key=lambda row: abs(row["t"] - (lost["t"] - .5)))
    preparation = next(row for row in rows if row["t"] > lost["t"] and row["phase"] == "Preparation")
    production = event_frame(rows, next(x for x in records(log, "PRODUCE") if x["match"] == "2"), .20)
    sheet = panels(attempt, "defeat-and-retry", [
        ("defeat", before, "before defeat"), ("defeat", lost, "defeat result"),
        ("defeat", preparation, "reset preparation"), ("defeat", production, "actual second deployment")])
    write_json(attempt / "failure_path.evidence.json", [
        evidence(attempt, "defeat-retry", "defeat", sheet, ["defeat", "retry"],
                 "No sowing, actual zero HP, reset in original scene, retry then produces its first ally", info, lost),
        verify_complete_retry(attempt, player)])


def verify_strategy(attempt, check, *, dry=False):
    mode = {"strategy_a": "wide", "strategy_b": "line"}[check]
    info = get_run(attempt, mode)
    log_path = check_reference(attempt, info["log"])
    log = text(log_path)
    ledger = normal_ledger(log, mode)
    require(info["mode"] == mode and info["resolution"] == list(SIZE) and info["clock"] == "fixed-60hz"
            and info["seed"] == 0 and ledger["result"]["win"] == "True"
            and (dry or info["image_count"] > 3),
            f"Recorded {check} differs from authorized policy/conditions")
    argv = [sys.executable, "-B", str(ROOT / "Tools" / "convert_crop09_telemetry.py"), str(log_path),
            "--scenario", mode, "--input-policy", mode, "--seed", "0", "--environment", ENVIRONMENT,
            "--match", "1", "--check", check]
    subprocess.run(argv, cwd=ROOT, check=True)
    floor = {"wide": 118, "line": 111}[mode]
    require(285 <= float(ledger["result"]["t"]) <= 455 and ledger["activity"]["deployments"] >= floor,
            f"{mode} finished outside 285–455 active seconds or with fewer than {floor} actual deployments")


def preflight(attempt):
    sys.path.insert(0, str(ROOT.parent / "QualityGate" / "adapters"))
    from telemetry import production_wait, timed_cap

    player = extract_windows(attempt / "WindowsExtractDry")
    for mode in ("wide", "line", "adapt"):
        take(attempt, player, mode, mode, dry=True)
    summary = {}
    for mode, check in (("wide", "strategy_a"), ("line", "strategy_b")):
        verify_strategy(attempt, check, dry=True)
        trace = read_json(attempt / f"{check}.telemetry.json")
        summary[mode] = {"cap": timed_cap(trace["cap"]), "production": production_wait(trace["production"]),
                         "result": get_run(attempt, mode)["results"]}
    log = text(check_reference(attempt, get_run(attempt, "adapt")["log"]))
    commands = {name: records(log, name) for name in ("REPLACE", "PRIORITY", "PRODUCTION_MODE")}
    summary["adapt"] = {"commands": commands, "result": get_run(attempt, "adapt")["results"]}
    write_json(attempt / "DryRunSummary.json", summary)
    for mode, values in summary.items():
        if mode == "adapt":
            require(commands["REPLACE"], "Adaptive controls did not actually replace a crop")
            continue
        cap = values["cap"].get("value", math.inf)
        wait = values["production"].get("value", {}).get("wait_seconds", math.inf)
        print(f"{mode} actual GPU dry calibration | cap {cap:.3%} | wait {wait:.2f} job-seconds", flush=True)
        require(cap <= .40 and wait <= 600, f"{mode} dry calibration exceeded frozen cap/wait threshold")


def runtime_measurement(attempt):
    folder = attempt / "RuntimeQA" / "realtime"
    if (folder / "Run.json").exists():
        info = get_run(attempt, "realtime")
    else:
        player = extract_windows(attempt / "WindowsExtractRealtime")
        info = take(attempt, player, "realtime", "adapt", size=REVIEW_SIZE, dry=True,
                    realtime=True, audio=True, performance=True)
        write_json(folder / "OriginalFiles.json", [reference(attempt, folder / f) for f in
                                                  ("Runtime.wav", "PerformanceFrames.csv")])
    require(info["mode"] == "adapt" and info["resolution"] == list(REVIEW_SIZE) and info["clock"] == "realtime"
            and len(info["results"]) == 1, "Runtime measurement lacks complete matched conditions")
    for ref in read_json(folder / "OriginalFiles.json"):
        check_reference(attempt, ref)
    return folder, info, text(check_reference(attempt, info["log"]))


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
            and {"start", "plant", "wave", "boss", "hit"} <= cues and {"victory", "defeat"} & cues,
            f"Unity mix integrity or event coverage failed: {summary}")
    measurement(attempt, "audio_evidence", info, wav, report, folder / "Player.log")
    write_json(attempt / "audio_evidence.evidence.json", [
        evidence(attempt, "audio-integrity", "realtime", report, ["audio-integrity"],
                 "Real Unity listener WAV integrity and actual sampled event coverage", info)])


def verify_performance(attempt):
    folder, info, log = runtime_measurement(attempt)
    raw = folder / "PerformanceFrames.csv"
    with raw.open(encoding="utf-8", newline="") as stream:
        times = sorted(float(row["unscaledDeltaTimeMs"]) for row in csv.DictReader(stream))
    rows = records(log, "PERFORMANCE")
    require(len(rows) == 1 and len(times) >= 1000 and len(times) == int(rows[0]["denseFrames"])
            and all(math.isfinite(x) and x > 0 for x in times), "Real-time dense frame population is incomplete")
    percentile = lambda fraction: times[int((len(times) - 1) * fraction)]
    p95, p99 = percentile(.95), percentile(.99)
    report = folder / "PerformanceSummary.json"
    write_json(report, {"denseFrames": len(times), "condition": "real-time 720p adapt, alive allies >=20, Unity WAV tap",
                        "fps": 1000 * len(times) / sum(times), "p95Ms": p95, "p99Ms": p99,
                        "baselineDenseFrames": 15697, "baselineP95Ms": 16.67, "baselineP99Ms": 17.05})
    require(abs(float(rows[0]["p95Ms"]) - p95) <= .011 and abs(float(rows[0]["p99Ms"]) - p99) <= .011,
            "Player aggregate differs from original real-time frame clock")
    require(p95 <= 20.00 and p99 <= 20.46, f"Dense frame times exceed frozen limits: p95 {p95:.3f}, p99 {p99:.3f}")
    measurement(attempt, "performance", info, raw, report, folder / "Player.log")
    write_json(attempt / "performance.evidence.json", [
        evidence(attempt, "real-frame-times", "realtime", report, ["real-frame-times"],
                 "Percentiles recomputed from dense-frame Unity runtime deltas with 08 reference conditions", info)])


def verify_distribution(attempt):
    player = extract_windows(attempt / "WindowsExtractSmoke")
    smoke = take(attempt, player, "windows-smoke", "smoke", size=REVIEW_SIZE, seconds=4, stride=15)
    require(smoke["completion"]["stage"] == "Preparation" and not smoke["results"], "Game failed to start in preparation")
    full = take(attempt, player, "windows-play", "wide", size=REVIEW_SIZE, dry=True)
    log = text(check_reference(attempt, full["log"]))
    require(normal_ledger(log, "wide smoke")["result"]["win"] == "True"
            and full["completion"]["stage"] == "Result", "Fresh Windows archive did not run through successful play and exit")
    for name in ("Unity-Source", "VisualAudioEvidence"):
        from zipfile import ZipFile
        from package_crop09 import OUT, PREFIX
        with ZipFile(OUT / f"{PREFIX}{name}.zip") as bundle:
            require(bundle.testzip() is None, f"{name} archive CRC failed")
            if name == "VisualAudioEvidence":
                check_capture_identity(json.loads(bundle.read("CaptureIdentity.json")))


def encode_videos(attempt):
    from imageio_ffmpeg import get_ffmpeg_exe

    plan = read_json(attempt / "RuntimeQA" / "ClipPlan.json")
    raw = attempt / "RuntimeQA"
    end = get_run(attempt, "defeat")["completion"]
    start_retry = next(x for x in source(attempt, "defeat")[2] if x["match"] == 2 and x["phase"] == "Battle")
    _, adapt_log, _ = source(attempt, "adapt")
    compare_controls = [(name, plan[name] - 10 * 60, plan[name] + 14 * 60) for name in ("adapt-static", "adapt")]
    priority = records(adapt_log, "PRIORITY")
    if priority:
        for name in ("adapt-static", "adapt"):
            _, _, rows = source(attempt, name)
            anchor = event_frame(rows, priority[0])["frame"]
            compare_controls.append((name, anchor - 5 * 60, anchor + 9 * 60))
    sections = [
        [("controls720", 0, 60 * 18)],
        [("wide", 0, None)],
        [("line", 0, None)],
        compare_controls,
        [("wide", plan["formation"] - 4 * 60, plan["formation"] + 8 * 60),
         ("stress40", 7 * 60, 22 * 60), ("close", 2280, 2860), *plan["boss"]],
        [("defeat", 0, min(int(end["frames"]), start_retry["frame"] + 24 * 60))],
    ]
    videos = attempt / "Videos"
    videos.mkdir()
    ffmpeg = get_ffmpeg_exe()
    codec = ["-threads", "4", "-c:v", "libx264", "-preset", "veryfast", "-crf", "17", "-pix_fmt", "yuv420p"]
    report = {}
    for title, cuts in zip(VIDEOS, sections):
        parts, description = [], []
        for i, (name, start, finish) in enumerate(cuts):
            info = get_run(attempt, name)
            if finish is None:
                finish = int(info["completion"]["frames"])
            frames = [path for path in sorted((raw / name / "Frames").glob("frame_*.png"))
                      if start <= int(path.stem.removeprefix("frame_")) <= finish]
            require(len(frames) > 3, f"No clip frames for {name}")
            frame_numbers = [int(p.stem.removeprefix("frame_")) for p in frames]
            stride = info["stride"]
            require(all(b - a == stride for a, b in zip(frame_numbers, frame_numbers[1:])),
                    f"Cannot encode gaps as continuous video in {name}")
            sequence = videos / "EncodeFrames"
            sequence.mkdir()
            try:
                for ordinal, path in enumerate(frames):
                    os.link(path, sequence / f"frame_{ordinal:05}.png")
                part = videos / f".{title}.{i}.mp4"
                subprocess.run([ffmpeg, "-y", "-hide_banner", "-loglevel", "error", "-framerate", f"60/{stride}",
                                "-i", str(sequence / "frame_%05d.png"), "-vf", "scale=1280:720:flags=neighbor",
                                "-r", "60", *codec, str(part)], check=True, timeout=700)
                parts.append(part)
            finally:
                scratch = sequence.resolve()
                require(scratch.parent == videos.resolve() and scratch.name == "EncodeFrames",
                        "Video scratch directory escaped its output folder")
                shutil.rmtree(scratch)
            description.append({"scenario": name, "firstFrame": frame_numbers[0], "lastFrame": frame_numbers[-1],
                                "resolution": info["resolution"], "captureStepHz": 60, "renderedFramesPerSecond": 60 / stride})
        result = videos / f"{title}.mp4"
        concat = videos / f".{title}.txt"
        concat.write_text("".join(f"file '{part.name}'\n" for part in parts), encoding="ascii")
        subprocess.run([ffmpeg, "-y", "-hide_banner", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i",
                        str(concat), "-c", "copy", "-movflags", "+faststart", str(result)], check=True, timeout=120)
        subprocess.run([ffmpeg, "-hide_banner", "-loglevel", "error", "-xerror", "-i", str(result),
                        "-f", "null", "-"], check=True, timeout=250)
        for path in [concat, *parts]:
            path.unlink()
        report[title] = {**reference(attempt, result), "fixedGameStepHz": 60, "playbackGameSpeed": 1,
                         "actualGpuRender": True, "audio": "separate realtime Unity listener WAV", "segments": description}
        print(f"Encoded and decoded {result.name} | {result.stat().st_size} bytes", flush=True)
    write_json(attempt / "VideoIndex.json", report)


def check_capture_identity(identity):
    rules = ROOT / "Assets" / "Resources" / "Crop07" / "Rules.json"
    require(identity["windows_zip_sha256"] == sha(WINDOWS_ZIP) and identity["rules_sha256"] == sha(rules),
            "Archived footage belongs to a different Windows ZIP or rules source")


def validate_packaged_capture(attempt):
    check_capture_identity(read_json(attempt / "CaptureIdentity.json"))
    require(all((attempt / name).is_file() for name in VISUAL_FILES), "Required QA capture receipts are incomplete")
    videos = read_json(attempt / "VideoIndex.json")
    require(set(videos) == set(VIDEOS), "One or more of the six required videos are missing")
    for entry in videos.values():
        check_reference(attempt, entry)
    for log in ("gpu_capture.evidence.json", "failure_path.evidence.json"):
        for entry in read_json(attempt / log):
            check_reference(ROOT if entry.get("source") == "candidate" else attempt, entry)
            if "observation" in entry:
                check_reference(attempt, entry["observation"])
    for receipt in ("gpu_capture", "audio_evidence", "performance"):
        for ref in read_json(attempt / f"{receipt}.measurement.json")["evidence"]:
            check_reference(attempt, ref)


def select_event_sequences(attempt):
    """Include short native sequences around events preserved separately from lossy video."""
    plan = read_json(attempt / "RuntimeQA" / "ClipPlan.json")
    _, adapt_log, adapt = source(attempt, "adapt")
    _, _, defeat = source(attempt, "defeat")
    _, _, wide = source(attempt, "wide")
    _, stress_log, stress = source(attempt, "stress40")
    stress_hit = next((cue for cue in records(stress_log, "CUE") if cue["key"] == "hit"), None)
    stress_anchor = (event_frame(stress, stress_hit) if stress_hit
                     else max(stress, key=lambda row: row["allies"] * row["enemies"]))
    targets = [
        ("wide", wide, plan["formation"], "normal formation"),
        ("adapt", adapt, event_frame(adapt, records(adapt_log, "GROW")[0])["frame"], "growth"),
        ("adapt", adapt, plan["adapt"], "replacement"),
        ("stress40", stress, stress_anchor["frame"], "controlled 40v40"),
        ("defeat", defeat, next(x["frame"] for x in defeat if x["event"] == "defeat"), "loss"),
        ("defeat", defeat, next(x["frame"] for x in defeat if x["match"] == 2 and x["phase"] == "Battle"), "restart"),
    ]
    priority = records(adapt_log, "PRIORITY")
    if priority:
        targets.append(("adapt", adapt, event_frame(adapt, priority[0])["frame"], "dispatch priority"))
    index = {}
    for name, timeline, middle, label in targets:
        index[label] = [{**row, **reference(attempt, selected_frame(attempt, name, row))}
                        for row in timeline if abs(row["frame"] - middle) <= 36]
    write_json(attempt / "SelectedFrames" / "NativeSequenceIndex.json", index)


def seal_delivery_capture(attempt):
    for check in ("strategy_a", "strategy_b"):
        verify_strategy(attempt, check)
    encode_videos(attempt)
    write_json(attempt / "CaptureIdentity.json", {
        **metadata(), "windows_zip_sha256": sha(WINDOWS_ZIP), "identity_scope": "exact pre-gate Windows x64 ZIP",
        "automated_input": "in-engine DirectInput through normal controls; no physical input",
        "normal_game_clock": "fixed 60Hz and 1x playback", "audio_clock": "separate actual wall-clock capture"})
    validate_packaged_capture(attempt)


def delivery(attempt, *, resume=False):
    verify_gpu(attempt, resume=resume)
    verify_failure(attempt)
    verify_audio(attempt)
    verify_performance(attempt)
    seal_delivery_capture(attempt)


if __name__ == "__main__":
    checks = {"gpu_capture": verify_gpu, "failure_path": verify_failure, "audio_evidence": verify_audio,
              "performance": verify_performance, "distribution_smoke": verify_distribution,
              "delivery": delivery, "preflight": preflight}
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("check", choices=(*checks, "strategy_a", "strategy_b"))
    parser.add_argument("--attempt-dir", type=Path, help="standalone captures outside the candidate")
    parser.add_argument("--resume", action="store_true", help="reuse completed same-ZIP GPU runs in this standalone delivery")
    args = parser.parse_args()
    if args.check in ("delivery", "preflight") and not args.attempt_dir:
        parser.error("Standalone staging requires --attempt-dir")
    if args.resume and args.check != "delivery":
        parser.error("--resume only applies to standalone delivery")
    attempt = (args.attempt_dir or Path(os.environ["PIXEL2D_ATTEMPT_DIR"])).resolve()
    require(not attempt.is_relative_to(ROOT), "QA output must stay outside the candidate")
    attempt.mkdir(parents=True, exist_ok=True)
    if args.attempt_dir:
        zip_digest = sha(WINDOWS_ZIP)
        os.environ.update(PIXEL2D_ATTEMPT_DIR=str(attempt), PIXEL2D_CANDIDATE_ID=f"crop09-delivery-{zip_digest[:12]}",
                          PIXEL2D_CANDIDATE_SHA256=zip_digest,
                          PIXEL2D_RULES_SHA256=sha(ROOT / "Assets" / "Resources" / "Crop07" / "Rules.json"))
    if args.check in ("strategy_a", "strategy_b"):
        verify_strategy(attempt, args.check)
    elif args.check == "delivery":
        delivery(attempt, resume=args.resume)
    else:
        checks[args.check](attempt)
