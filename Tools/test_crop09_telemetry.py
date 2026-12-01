import unittest

from convert_crop09_telemetry import project


def match():
    def row(kind, tick, **values):
        return {"type": kind, "match": 1, "tick": tick, "t": tick / 60, **values}

    def frame(tick):
        return row("FRAME", tick, leaf=80, hp=100, earned=0, spent=0, refunded=0,
                   beds=[], pawns=[], crop_impact=[])

    def cap(tick, allies=40, phase="ACTIVE"):
        return row("CAP", tick, allies=allies, phase=phase, cap=40)

    def job(tick, event, reason=""):
        return row("JOB", tick, job_id="1:1", slot=0, crop=1, tier=1, event=event, reason=reason)

    return [
        row("START", 0, initial_leaf=80), cap(0), frame(0),
        job(0, "READY"), job(0, "BLOCKED", "ALLY_CAP"),
        row("PHASE", 30, phase="PAUSED"), cap(30, phase="PAUSED"),
        row("PHASE", 30, phase="ACTIVE"), cap(30, allies=39), frame(30),
        job(30, "REASON_CHANGED", "SPAWN_BLOCKED"),
        job(60, "DEPLOYED"), cap(60, phase="RESULT"), frame(60), row("END", 60, outcome="WIN"),
    ]


class TelemetryCases(unittest.TestCase):
    def test_zero_game_time_pause_and_reason_change(self):
        cap, production, summary = project(match())
        self.assertEqual([r["phase"] for r in cap["samples"]], ["ACTIVE", "ACTIVE", "RESULT"])
        self.assertEqual(summary["cap_saturation"], 0.5)
        self.assertEqual(summary["wait_seconds"], 1.0)
        self.assertEqual(summary["wait_seconds_by_current_reason"], {"ALLY_CAP": 0.5, "SPAWN_BLOCKED": 0.5})
        self.assertEqual([event["event"] for event in production["events"]], ["BLOCKED", "DEPLOYED"])

    def test_missing_terminal_is_rejected(self):
        partial = [row for row in match() if row.get("event") != "DEPLOYED"]
        with self.assertRaisesRegex(ValueError, "missing terminal"):
            project(partial)

    def test_uncovered_cap_interval_is_rejected(self):
        missing = [row for row in match() if row["tick"] != 30 or row["type"] == "FRAME"]
        with self.assertRaisesRegex(ValueError, "uncovered interval"):
            project(missing)


if __name__ == "__main__":
    unittest.main()
