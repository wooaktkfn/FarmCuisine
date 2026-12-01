"""Future telemetry contract. Do not apply it to sparse historic event logs."""
import math

def metric(value=None, *, reason=None, **scope):
    if reason is not None:
        return {"status": "UNKNOWN", "reason": reason, **scope}
    return {"status": "MEASURED", "value": value, **scope}

def number(x):
    return type(x) in (int, float) and math.isfinite(x)

def timed_cap(data):
    """Forward-hold over bounded intervals only. Samples label their outgoing interval."""
    if not isinstance(data, dict):
        return metric(reason="Missing timed sample stream")
    start, end, max_gap = (data.get(k) for k in ("start", "end", "max_gap"))
    samples = data.get("samples")
    if (not all(number(x) for x in (start, end, max_gap)) or not start < end or max_gap <= 0
            or not isinstance(samples, list) or len(samples) < 2):
        return metric(reason="Missing horizon, gap contract or sufficient samples")
    for s in samples:
        if (not isinstance(s, dict) or s.get("phase") not in {"ACTIVE", "PAUSED", "PREP", "RESULT"}
                or not number(s.get("t")) or type(s.get("allies")) is not int
                or type(s.get("cap")) is not int or not 0 <= s["allies"] <= s["cap"] or s["cap"] <= 0):
            return metric(reason="Invalid sample or missing phase/allies/cap")
    if samples[0]["t"] != start or samples[-1]["t"] != end:
        return metric(reason="Sample coverage does not span the declared interval")
    active = capped = 0.0
    for previous, following in zip(samples, samples[1:]):
        dt = following["t"] - previous["t"]
        if not 0 < dt <= max_gap:
            return metric(reason="Duplicate/unordered sample or uncovered interval")
        if previous["phase"] == "ACTIVE":
            active += dt
            if previous["allies"] == previous["cap"]:
                capped += dt
    if active <= 0:
        return metric(reason="No positive active combat duration")
    return metric(capped / active, active_seconds=active, capped_seconds=capped,
                  interval_seconds=end-start, max_gap_seconds=max_gap,
                  method="forward hold; pauses, preparation and results excluded")

def production_wait(data):
    """Accumulate distinct ready jobs awaiting deployment, respecting declared pause intervals."""
    if not isinstance(data, dict) or data.get("complete") is not True:
        return metric(reason="Explicit complete job-event coverage required")
    start, end = data.get("start"), data.get("end")
    pauses, events = data.get("pauses"), data.get("events")
    if (not number(start) or not number(end) or not start < end
            or not isinstance(pauses, list) or not isinstance(events, list)):
        return metric(reason="Missing horizon, pause intervals or job events")
    last = start
    for item in pauses:
        if (not isinstance(item, (tuple, list)) or len(item) != 2
                or not all(number(v) for v in item) or not last <= item[0] < item[1] <= end):
            return metric(reason="Malformed or overlapping pause intervals")
        last = item[1]
    waiting, used = {}, set()
    groups = {}
    last = start
    for e in events:
        if not isinstance(e, dict):
            return metric(reason="Invalid job event")
        t, job, action = e.get("t"), e.get("job_id"), e.get("event")
        if not number(t) or not last <= t <= end or not isinstance(job, str) or not job:
            return metric(reason="Invalid job identity, timestamp, order or horizon")
        last = t
        if action == "BLOCKED":
            if job in used or not all(isinstance(e.get(k), str) and e[k] for k in ("crop", "reason")):
                return metric(reason="Duplicate blocked job or missing crop/reason")
            used.add(job)
            waiting[job] = e
        elif action in {"DEPLOYED", "CANCELLED"}:
            if job not in waiting:
                return metric(reason="Terminal event for unknown or closed job")
            began = waiting.pop(job)
            paused = sum(max(0, min(t, b) - max(began["t"], a)) for a, b in pauses)
            group = groups.setdefault(began["crop"], {}).setdefault(began["reason"],
                       {"jobs": 0, "seconds": 0.0, "cancelled": 0})
            group["jobs"] += 1
            group["seconds"] += t - began["t"] - paused
            group["cancelled"] += (action == "CANCELLED")
        else:
            return metric(reason="Unexpected job event type")
    if waiting:
        return metric(reason="Open jobs lack a terminal event", observed_starts=len(used))
    return metric({"unique_blocked_jobs": len(used),
                   "wait_seconds": sum(s["seconds"] for g in groups.values() for s in g.values()),
                   "by_crop_and_reason": groups},
                  method="sum of active blocked job-seconds, not elapsed time at cap")
