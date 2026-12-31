"""End-to-end tests. Only temporary, synthetic rollouts are ever passed to the tools."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
PS = os.getenv("PULSE_TEST_ENGINE") == "pwsh"
KEYS = ("input_tokens", "cached_input_tokens", "output_tokens",
        "reasoning_output_tokens", "total_tokens", "cache_write_input_tokens")
NOW = "2026-12-30T04:00:00Z"
A = "2026-12-29T15:59:59Z"
B = "2026-12-29T16:00:00Z"
C = "2026-12-29T16:00:01Z"
D = "2026-12-29T16:00:02Z"
E = "2026-12-29T16:00:03Z"
DAY = ("--date", "2026-12-30")


def usage(n):
    return dict(zip(KEYS, (10*n, 6*n, 3*n, n, 13*n, 2*n)))


def event(at, kind, **kw):
    return dict(timestamp=at, type=kind, payload=kw)


def meta(s):
    return event(A, "session_meta", id=s)


def context(name, turn="t"):
    return event(A, "turn_context", model=name, turn_id=turn)


def direct(at, n, rid=None, total=None, model=None, turn="t"):
    return event(at, "token_usage_record", turn_id=turn, response_id=rid, response_model=model,
                 usage=usage(n), turn_token_usage=usage(900),
                 thread_token_usage=usage(total) if total is not None else None)


def sample(at, n, total, turn="t", **kw):
    return event(at, "event_msg", type="token_count", turn_id=turn, info={
        "last_token_usage": usage(n) if n is not None else None,
        "total_token_usage": usage(total) if total is not None else None, **kw})


class Rollouts(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.home = Path(self.tmp.name)
        (self.home/"sessions").mkdir()
        self.seq = 0

    def log(self, *rows, archived=False, name=None):
        self.seq += 1
        folder = self.home/("archived_sessions" if archived else "sessions")/"2024/01/01"
        folder.mkdir(parents=True, exist_ok=True)
        p = folder/("rollout-" + (name or str(self.seq)) + ".jsonl")
        p.write_bytes(b"".join((json.dumps(r, separators=(",", ":"))+"\n").encode() for r in rows))
        return p

    def run_cli(self, *args, tz="+08:00", now=NOW, fail=False, text=False, envhome=False):
        flags = ["--tz", tz, "--now", now, *args]
        if not text:
            flags += ["--json"]
        if not envhome:
            flags += ["--home", str(self.home)]
        if PS:
            mapping = {"--tz":"-TimeZone", "--now":"-Now", "--json":"-Json", "--home":"-CodexHome",
                       "--date":"-Date","--from":"-From","--to":"-To","--last24h":"-Last24h","--last7d":"-Last7d"}
            cmd = ["pwsh","-NoProfile","-NonInteractive","-File",str(ROOT/"tools/Get-PulseUsage.ps1"),
                   *(mapping.get(x, x) for x in flags)]
        else:
            cmd = [sys.executable,"-B",str(ROOT/"tools/pulse_usage.py"),*flags]
        env = dict(os.environ, CODEX_HOME=str(self.home), PYTHONUTF8="1")
        out = subprocess.run(cmd, env=env, capture_output=True, text=True, encoding="utf-8",timeout=60)
        self.assertNotIn("private-message",out.stdout + out.stderr)
        if fail:
            self.assertNotEqual(out.returncode,0)
            return
        self.assertEqual(out.returncode,0,out.stderr)
        return out.stdout if text else json.loads(out.stdout)

    def check(self, data, n):
        self.assertEqual({k:data["total"][k] for k in KEYS},usage(n))
        for key in KEYS:
            for category in ("daily", "models"):
                self.assertEqual(sum(row[key] for row in data[category]),usage(n)[key])

    def test_midnight_old_folder_and_precise_model(self):
        self.log(meta("x"),context("first"),sample(A,2,200),context("second","new"),
                 sample(B,3,203,"new"),direct(C,4,"r1",207,"actual","new"))
        r = self.run_cli(*DAY)
        self.check(r,7)
        self.assertEqual({x["model"]:x["total_tokens"] for x in r["models"]},{"actual":52,"second":39})
        self.assertEqual({x["date"] for x in r["daily"]},{"2026-12-30"})
        self.check(self.run_cli("--date","2026-12-29"),2)
        self.check(self.run_cli(*DAY,tz="UTC"),0)

    def test_rolling_exact_lower_and_exclusive_upper(self):
        self.log(*(direct(ts,1,str(i)) for i,ts in enumerate([
            "2026-12-29T03:59:59.999Z","2026-12-29T04:00:00Z",
            "2026-12-30T03:59:59.999Z",NOW,"2026-12-31T03:00:00Z"])))
        self.check(self.run_cli(),2)
        self.check(self.run_cli("--last24h"),2)

    def test_calendar_week_and_inclusive_range(self):
        self.log(*(direct(ts,1,str(i)) for i,ts in enumerate([
            "2026-12-23T15:59:59Z","2026-12-23T16:00:00Z",A,B,NOW,"2026-12-30T16:00:00Z"])))
        week=self.run_cli("--last7d")
        self.check(week,3)
        self.assertEqual([x["date"] for x in week["daily"]],["2026-12-24","2026-12-29","2026-12-30"])
        self.check(self.run_cli("--from","2026-12-29","--to","2026-12-30"),3)
        self.check(self.run_cli("--from","2026-12-30","--to","2026-12-30"),2)

    def test_direct_sample_both_orders_and_repeat_ids(self):
        self.log(context("requested"),sample(B,1,1),direct(C,1,"a",1,"actual"),
                 direct(D,2,"b",3,"actual"),sample(D,2,3),sample(E,2,3),direct(E,2,"b",3))
        r = self.run_cli(*DAY)
        self.check(r,3)
        self.assertEqual([x["model"] for x in r["models"]],["actual"])
        self.assertGreaterEqual(r["diagnostics"]["duplicates"],4)

    def test_no_thread_near_pairs_and_identical_distinct_requests(self):
        self.log(sample(B,1,1),direct(C,1,"a"),direct(D,1,"b"),sample(E,1,2),
                 direct(E,1,"c"),direct(E,1,"d"))
        self.check(self.run_cli(*DAY),4)

    def test_child_metadata_cannot_overwrite_first_session(self):
        self.log(meta("parent"), sample(B, 1, 100), sample(D, 2, 102))
        self.log(meta("child"), meta("parent"), sample(C, 1, 3), sample(E, 2, 5))
        self.check(self.run_cli(*DAY), 6)

    def test_delayed_mirror_different_checkpoint(self):
        self.log(direct(B, 3, "a", 100), sample("2026-12-29T16:01:00Z", 3, 99))
        self.check(self.run_cli(*DAY), 3)

    def test_full_match_does_not_cross_turns(self):
        self.log(direct(B, 3, "a", 100, turn="one"), sample(C, 3, 103, turn="two"))
        self.check(self.run_cli(*DAY), 6)

    def test_child_inherited_checkpoint_is_not_new_usage(self):
        child = event(A, "session_meta", id="child", parent_thread_id="parent")
        self.log(child, meta("parent"), context("old"), sample(B, 50, 100),
                 event(C, "event_msg", type="task_started", turn_id="new"),
                 direct(D, 2, "own", 102, turn="new"))
        self.check(self.run_cli(*DAY), 2)

    def test_large_snapshot_jump_only_counts_known_last(self):
        self.log(sample(B, 1, 100), sample(C, 2, 900000))
        self.check(self.run_cli(*DAY), 3)

    def test_delayed_sample_only_charges_uncovered_part(self):
        self.log(sample(A,1,10),direct(B,2,"a"),sample("2026-12-29T16:02:00Z",3,15))
        self.check(self.run_cli(*DAY),5)

    def test_split_archived_copies_and_global_response(self):
        a = [meta("s"),context("x"),sample(A,3,3),sample(B,2,5)]
        self.log(*a)
        self.log(*a,archived=True)
        self.log(meta("s"),sample(D,None,9),archived=True)
        self.log(meta("other"),direct(C,3,"r"))
        self.log(meta("copy"),direct(D,3,"r"))
        self.log(meta("another"),sample(B,2,5),archived=True)
        r = self.run_cli(*DAY)
        self.check(r,11)
        self.assertEqual(r["diagnostics"]["files"],6)

    def test_counter_reset_stale_sample_and_missing_baseline(self):
        self.log(sample(A,1,100),sample(B,1,100),sample(C,2,2),sample(D,2,4))
        self.log(sample(B,None,200),sample(C,None,202))
        r=self.run_cli(*DAY)
        self.check(r,6)
        self.assertEqual(r["diagnostics"]["resets"],1)
        self.assertGreaterEqual(r["diagnostics"]["baselines"],1)

    def test_duplicate_without_id_and_different_sessions(self):
        e=direct(B,3)
        self.log(meta("s"),e,e,direct(C,1,None,4),direct(D,1,None,4))
        self.log(meta("z"),e)
        self.check(self.run_cli(*DAY),7)

    def test_incomplete_corrupt_and_irrelevant_lines_read_only(self):
        secret=event(B,"response_item",text="private-message"+"X"*150000)
        p=self.log(secret, direct(B,1,"r"),event(C,"event_msg",type="token_count",info=None))
        p.write_bytes(p.read_bytes()+b"{bad private-message\n"+json.dumps(direct(C,2,"s")).encode())
        (p.parent/"other.jsonl").write_text(json.dumps(direct(E,900))+"\n")
        def snapshot():
            return {x:(x.stat().st_mtime_ns,x.read_bytes()) for x in self.home.rglob("*") if x.is_file()}
        before=snapshot()
        r=self.run_cli(*DAY,envhome=True)
        self.assertEqual(snapshot(),before)
        self.check(r,1)
        self.assertEqual((r["diagnostics"]["errors"],r["diagnostics"]["partial"]),(1,1))
        p.write_bytes(p.read_bytes()+b"\n")
        self.check(self.run_cli(*DAY),3)

    def test_unreported_optional_counters_are_unknown(self):
        e=direct(B,1,"a")
        e["payload"]["usage"]={"input_tokens":10,"output_tokens":3,"response_model":"server"}
        self.log(e)
        r=self.run_cli(*DAY)
        self.assertEqual(r["total"]["total_tokens"],13)
        self.assertIsNone(r["total"]["cache_write_input_tokens"])
        self.assertIsNone(r["total"]["reasoning_output_tokens"])
        self.assertEqual(r["models"][0]["model"],"server")

    def test_bad_timestamp_and_negative_fields(self):
        e=direct(C,1,"x")
        e["payload"]["usage"]["input_tokens"]=-1
        self.log(direct("bad",1,"z"),direct("2026-12-30T00:00:00",1,"a"),e,direct(D,2,"ok"))
        r=self.run_cli(*DAY)
        self.check(r,2)
        self.assertEqual(r["diagnostics"]["errors"],3)

    def test_large_counts_settings_and_unknown(self):
        self.log(direct(B,10**9,"a"),event(C,"event_msg",type="thread_settings_applied",
                 thread_settings={"model":"new"}),direct(D,1,"b"))
        r=self.run_cli(*DAY)
        self.check(r,10**9+1)
        self.assertEqual({m["model"] for m in r["models"]},{"unknown","new"})

    def test_invalid_ranges(self):
        for args in [("--from","2026-01-01"),("--to","2026-01-01"),("--date","2026-02-29"),
                     ("--from","2026-02-02","--to","2026-01-01"),("--last7d","--last24h")]:
            self.run_cli(*args,fail=True)
        self.run_cli(*DAY,tz="+15:00",fail=True)

    def test_empty_and_missing_home(self):
        self.check(self.run_cli(),0)
        (self.home/"sessions").rmdir()
        self.run_cli(fail=True)

    def test_reset_revisits_a_previous_direct_total(self):
        self.log(direct(B,4,"id",4),sample(C,1,1),sample(D,3,4))
        self.check(self.run_cli(*DAY),8)

    def test_midnight_pair_uses_response_time(self):
        self.log(context("requested"),sample(A,3,3),direct(B,3,"a",3,"actual"),sample(C,3,3))
        self.check(self.run_cli("--date","2026-12-29"),0)
        r=self.run_cli(*DAY)
        self.check(r,3)
        self.assertEqual(r["models"][0]["model"],"actual")

    def test_sample_without_total_matches_anchored_direct(self):
        self.log(direct(B,2,"a",2),sample(C,2,None),direct(D,3,"b",5),sample(E,3,5))
        self.check(self.run_cli(*DAY),5)

    def test_explicit_reasoning_flag_only_when_total_absent(self):
        e=sample(B,1,None,last_usage_includes_reasoning=False)
        del e["payload"]["info"]["last_token_usage"]["total_tokens"]
        self.log(e,sample(D,1,None,last_usage_includes_reasoning=False))
        r=self.run_cli(*DAY)
        self.assertEqual(r["total"]["total_tokens"],14+13)
        self.assertEqual(r["total"]["reasoning_output_tokens"],2)

    def test_timestamp_offsets_and_order(self):
        self.log(sample("2026-12-30T01:01:00+09:00",2,102),
                 sample("2026-12-29T10:59:59-05:00",3,100))
        self.check(self.run_cli(*DAY),2)

    def test_table(self):
        self.log(context("model-X"),direct(B,1))
        out=self.run_cli(*DAY,text=True)
        for token in ("model-X","ALL","Not subscription quota"):
            self.assertIn(token,out)

    def test_dst_day(self):
        if not PS:
            from zoneinfo import ZoneInfo, ZoneInfoNotFoundError
            try:
                ZoneInfo("America/New_York")
            except ZoneInfoNotFoundError:
                self.skipTest("IANA data unavailable")
        self.log(*(direct(t,1,str(i)) for i,t in enumerate([
            "2026-03-08T04:59:59Z","2026-03-08T05:00:00Z","2026-03-09T03:59:59Z","2026-03-09T04:00:00Z"])))
        opts=dict(tz="America/New_York",now="2026-03-09T04:00:00Z")
        self.check(self.run_cli("--date","2026-03-08",**opts),2)
        self.check(self.run_cli("--last24h",**opts),3)


if __name__ == "__main__":
    if PS and not shutil.which("pwsh"):
        sys.exit("PowerShell 7.4+ required")
    unittest.main(verbosity=2)
