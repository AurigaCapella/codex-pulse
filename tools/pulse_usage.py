#!/usr/bin/env python3
"""Read local Codex rollouts. No credentials, network, telemetry or cache files."""
import argparse
import json
import os
import re
from collections import defaultdict, deque
from dataclasses import dataclass, replace
from datetime import date, datetime, timedelta, timezone
from pathlib import Path
from zoneinfo import ZoneInfo, ZoneInfoNotFoundError

FIELDS = ("input_tokens", "cached_input_tokens", "output_tokens",
          "reasoning_output_tokens", "total_tokens", "cache_write_input_tokens")
ZERO = (0,) * 6
LIMIT = (1 << 63) - 1
UUID = re.compile(r"([0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12})$")
STAMP = re.compile(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)$")
UTC = timezone.utc


def stamp(s):
    if not isinstance(s, str) or not STAMP.fullmatch(s):
        raise ValueError("timestamp needs ISO 8601 and a UTC offset")
    return datetime.fromisoformat(s.replace("Z", "+00:00")).astimezone(UTC)


def day(s):
    if not re.fullmatch(r"\d{4}-\d\d-\d\d", s):
        raise ValueError("use YYYY-MM-DD")
    return date.fromisoformat(s)


def zone(name):
    if name == "local":
        return None
    if name == "UTC":
        return UTC
    if re.fullmatch(r"[+-]\d\d:[0-5]\d", name):
        minutes = int(name[1:3])*60 + int(name[4:])
        if minutes <= 840:
            return timezone(timedelta(minutes=minutes if name[0] == "+" else -minutes))
        raise ValueError("UTC offset out of range")
    return ZoneInfo(name)


def obj(v):
    return v if isinstance(v, dict) else {}


def string(*args):
    return next((x for x in args if isinstance(x, str) and x.strip()), "")


def usage(raw, separate_reasoning=False):
    if not isinstance(raw, dict):
        return None
    a = [raw.get(k) for k in FIELDS]
    if any(v is not None and (type(v) is not int or not 0 <= v <= LIMIT) for v in a):
        raise ValueError("invalid counter")
    if a[4] is None:
        if a[0] is None or a[2] is None:
            return None
        a[4] = a[0] + a[2] + ((a[3] or 0) if separate_reasoning else 0)
        if a[4] > LIMIT:
            raise ValueError("total overflow")
    return tuple(a)


def add(a, b):
    return tuple(x+y if x is not None and y is not None else None for x, y in zip(a, b))


def delta(a, b):
    d = tuple(x-y if x is not None and y is not None else None for x, y in zip(a, b))
    return None if any(x is not None and x < 0 for x in d) else d


@dataclass(frozen=True)
class Event:
    at: datetime
    turn: str
    model: str
    direct: bool
    rid: str
    last: tuple | None
    total: tuple | None


def files(home, diag):
    def problem(_):
        diag["errors"] += 1
    for folder in ("sessions", "archived_sessions"):
        root = home / folder
        if not root.is_dir() or root.is_symlink():
            continue
        for parent, dirs, names in os.walk(root, onerror=problem):
            dirs.sort()
            for name in sorted(names):
                path = Path(parent) / name
                if name.startswith("rollout-") and name.endswith(".jsonl") and not path.is_symlink() and path.is_file():
                    yield path


def read_file(path, diag):
    match = UUID.search(path.stem)
    sid = match[1].lower() if match else path.name
    identified = inherited = False
    result, models = [], {}
    current = model = ""
    with path.open("rb") as f:
        remaining = os.fstat(f.fileno()).st_size
        while remaining:
            line = f.readline(remaining)
            if not line:
                diag["errors"] += 1
                break
            remaining -= len(line)
            if not line.endswith(b"\n"):
                diag["partial"] += 1
                break
            try:
                r = obj(json.loads(line))
                kind, p = r.get("type"), obj(r.get("payload"))
                typ = p.get("type")
                if kind == "session_meta":
                    identity = string(p.get("id"), p.get("thread_id"))
                    if not identified and identity:
                        sid, identified = identity, True
                        inherited = bool(string(p.get("parent_thread_id"), p.get("forked_from_id")))
                    model = string(p.get("model"), model)
                    continue
                turn = string(p.get("turn_id"), current)
                if kind == "turn_context":
                    current = turn
                    model = string(p.get("model"), model)
                    models[turn] = model
                    continue
                if kind == "event_msg" and typ in ("turn_started", "task_started"):
                    current = turn
                    inherited = False
                    continue
                if kind == "event_msg" and typ == "thread_settings_applied":
                    model = string(obj(p.get("thread_settings")).get("model"), model)
                    continue
                direct = kind == "token_usage_record"
                if inherited:
                    if direct and p.get("thread_id") == sid:
                        inherited = False
                    else:
                        continue
                if not direct and not (kind == "event_msg" and typ == "token_count"):
                    continue
                info = obj(p.get("info"))
                if not direct and p.get("info") is None:
                    continue  # rate-limit notification
                raw = obj(p.get("usage") if direct else info.get("last_token_usage"))
                last = usage(raw, not direct and info.get("last_usage_includes_reasoning") is False)
                total = usage(p.get("thread_token_usage") if direct else info.get("total_token_usage"))
                if last is None and total is None:
                    diag["errors"] += 1
                    continue
                name = string(p.get("response_model"), raw.get("response_model"), info.get("response_model"),
                              p.get("model"), info.get("model"), models.get(turn), model, "unknown")
                name = "".join(c if c.isprintable() else "?" for c in name)[:160]
                rid = string(p.get("response_id"), raw.get("response_id"), info.get("response_id"))
                result.append(Event(stamp(r.get("timestamp")), turn, name, direct, rid, last, total))
            except (ValueError, RecursionError, OverflowError):
                diag["errors"] += 1
    return sid, result


def reconcile(rows, diag):
    """One session, before filtering by time. Never sum turn/thread snapshots."""
    seen, ids, events = set(), set(), []
    for e in sorted(rows, key=lambda x: x.at):
        if e in seen or (e.direct and e.rid and e.rid in ids):
            diag["duplicates"] += 1
            continue
        seen.add(e)
        if e.direct and e.rid:
            ids.add(e.rid)
        events.append(e)

    # Prefer a response even when the sample was written first. For older
    # direct records without a thread counter, borrow a nearby checkpoint.
    # A counter can reach the same value again after a reset. Only collapse
    # adjacent equal checkpoints, not equal numbers across the whole session.
    runs, anchored, by_id, paired = {}, set(), {}, set()
    exact = defaultdict(deque)
    waiting = defaultdict(deque)
    run, previous = 0, None
    for i, e in enumerate(events):
        if e.total:
            if previous != e.total[4]:
                run += 1
                previous = e.total[4]
            runs[i] = run
        if e.direct and e.last:
            if e.rid:
                by_id[e.rid] = i
            if e.total:
                anchored.add(run)
            if e.turn and e.last[0] is not None and e.last[2] is not None:
                exact[e.turn, e.last].append(i)
            key = (e.turn, e.last[0], e.last[2], e.last[4])
            waiting[key].append(i)
    samples = set()
    for i, e in enumerate(events):
        if e.direct:
            continue
        duplicate = False
        if e.total:
            duplicate = runs[i] in anchored or runs[i] in samples
            samples.add(runs[i])
        j = by_id.get(e.rid)
        if j is None and not e.rid and e.last:
            matches = exact.get((e.turn, e.last))
            while matches and matches[0] in paired:
                matches.popleft()
            if matches:
                j = matches.popleft()
        if j is None and not duplicate and e.last:
            q = waiting[e.turn, e.last[0], e.last[2], e.last[4]]
            while q and (q[0] in paired or (e.at-events[q[0]].at).total_seconds() > 5):
                q.popleft()
            if q and abs((events[q[0]].at-e.at).total_seconds()) <= 5:
                d = events[q[0]]
                if not (e.total and d.total) and not (e.rid and d.rid):
                    j = q.popleft()
        if j is not None:
            paired.add(j)
            if events[j].total is None:
                events[j] = replace(events[j], total=e.total)
            duplicate = True
        if duplicate:
            events[i] = None
            diag["duplicates"] += 1

    base, pending = None, ZERO
    for e in events:
        if e is None:
            continue
        if e.total is None:
            if e.last[4]:
                yield e, e.last
                pending = add(pending, e.last)
            continue
        prior, paid = base, pending
        base, pending = e.total, ZERO
        if e.direct and e.last:
            if prior and base[4] < prior[4]:
                diag["resets"] += 1
            if not e.rid and prior is not None and prior[4] == base[4]:
                diag["duplicates"] += 1
                continue
            before = 0 if not prior or base[4] < prior[4] else prior[4]
            if base[4] - before - paid[4] > e.last[4]:
                diag["baselines"] += 1
            if e.last[4]:
                yield e, e.last
            continue
        if prior is not None and prior[4] == base[4]:
            diag["duplicates"] += 1
            continue
        inc = delta(base, prior) if prior is not None else None
        if prior is not None and inc is None:
            diag["resets"] += 1
        if inc is None:
            # A first observation can include history from before this file.
            if e.last is None or (paid[4] and base[4] <= paid[4]):
                diag["baselines"] += 1
                continue
            inc = e.last
            if base[4] > inc[4] + paid[4]:
                diag["baselines"] += 1
        elif paid[4]:
            inc = delta(inc, paid)
            if inc is None:
                diag["errors"] += 1
                continue
        if e.last and inc[4] > e.last[4]:
            diag["baselines"] += 1
            inc = e.last
        if inc[4]:
            yield e, inc


def query(home, mode, start, end, tz, now):
    diag = dict(files=0, errors=0, partial=0, duplicates=0, resets=0, baselines=0)
    today = now.astimezone(tz).date()
    if mode == "last7d":
        start, end = today-timedelta(days=6), today
    if mode == "last24h":
        lower = now-timedelta(hours=24)
        window = f"[{lower.isoformat()}, {now.isoformat()})"
    else:
        if start > end:
            raise ValueError("start must be <= end")
        window = f"{start} .. {end}"
    grouped = defaultdict(list)
    if not any((home / d).is_dir() and not (home / d).is_symlink() for d in ("sessions", "archived_sessions")):
        raise ValueError("no sessions or archived_sessions directory under home")
    for path in files(home, diag):
        try:
            sid, entries = read_file(path, diag)
            grouped[sid].extend(entries)
            diag["files"] += 1
        except OSError:
            diag["errors"] += 1

    daily, models, total, ids = {}, {}, ZERO, set()
    charges = (pair for rows in grouped.values() for pair in reconcile(rows, diag))
    for e, u in sorted(charges, key=lambda pair: pair[0].at):
        if e.rid:
            if e.rid in ids:
                diag["duplicates"] += 1
                continue
            ids.add(e.rid)
        dt = e.at.astimezone(tz).date()
        if mode == "last24h":
            if not lower <= e.at < now:
                continue
        elif not start <= dt <= end or (mode == "last7d" and e.at >= now):
            continue
        key = dt.isoformat(), e.model
        daily[key] = add(daily.get(key, ZERO), u)
        models[e.model] = add(models.get(e.model, ZERO), u)
        total = add(total, u)
    def row(u):
        return dict(zip(FIELDS, u))
    return dict(mode=mode, window=window, as_of=now.isoformat(),
                daily=[dict(date=d, model=m, **row(v)) for (d,m),v in sorted(daily.items())],
                models=[dict(model=m, **row(v)) for m,v in sorted(models.items())],
                total=row(total), diagnostics=diag)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--home", type=Path, default=Path(os.getenv("CODEX_HOME") or Path.home()/".codex"))
    g = p.add_mutually_exclusive_group()
    g.add_argument("--last24h", action="store_true", help="rolling 24 hours (default)")
    g.add_argument("--last7d", action="store_true", help="today so far and six prior calendar dates")
    g.add_argument("--date", type=day)
    g.add_argument("--from", dest="start", type=day, help="inclusive YYYY-MM-DD")
    p.add_argument("--to", type=day, help="inclusive YYYY-MM-DD")
    p.add_argument("--tz", default="local", help="local, UTC, +08:00 or IANA zone with installed tzdata")
    p.add_argument("--now", type=stamp, help="ISO timestamp with offset for reproducible rolling windows")
    p.add_argument("--json", action="store_true")
    a = p.parse_args()
    if bool(a.start) != bool(a.to):
        p.error("--from and --to must be given together")
    mode = "date" if a.date else "range" if a.start else "last7d" if a.last7d else "last24h"
    try:
        data = query(a.home, mode, a.date or a.start, a.date or a.to, zone(a.tz), a.now or datetime.now(UTC))
    except (ValueError, OSError, OverflowError, ZoneInfoNotFoundError) as ex:
        p.error(str(ex))
    data["timezone"] = a.tz
    if a.json:
        print(json.dumps(data, ensure_ascii=True, allow_nan=False))
        return
    print(f"Local log tokens | {mode} | {data['window']} | {a.tz} | as of {data['as_of']}")
    print("Not subscription quota. '-' means incomplete field coverage.")
    print(f"{'Date':10} {'Model':24}" + "".join(f"{s:>16}" for s in ("Input","Cache read","Output","Reasoning","Total","Cache write")))
    for item in data["daily"] + data["models"] + [dict(model="ALL", **data["total"])]:
        vals = [f"{item[k]:,}" if item[k] is not None else "-" for k in FIELDS]
        print(f"{item.get('date','SUM'):10} {item['model']:24}" + "".join(f"{s:>16}" for s in vals))
    print("Scan:", " ".join(f"{k}={v}" for k,v in data["diagnostics"].items()))


if __name__ == "__main__":
    main()
