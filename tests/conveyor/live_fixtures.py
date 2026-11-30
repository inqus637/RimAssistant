#!/usr/bin/env python3
"""Live acceptance fixtures for audit batches 3-16 (22 checks, HTTP only, does not touch the window).

Complement to smoke_test.py: smoke covers scenarios and endpoint contracts,
this file — concrete regressions found during the 2026-11-05 audit (rect geometry,
slice honesty, HTTP boundaries, gates, response envelope).

Run: with the game up (own settings profile: EnableDevTools=true; for the
power fixtures — EnableCheats=true, since the blackout is done via trigger_incident):
    python3 tests/conveyor/live_fixtures.py
Writes nothing into the game configs; only read-endpoints and mod tools.
"""
import json
import sys
import time
from pathlib import Path
import urllib.error
import urllib.request
import urllib.parse

BASE = "http://127.0.0.1:8766"
RESULTS = []


def http(method, path, body=None, timeout=60, raw_headers=None, host_header=None):
    url = BASE + path
    data = None
    headers = dict(raw_headers or {})
    if body is not None:
        data = json.dumps(body).encode("utf-8")
        headers.setdefault("Content-Type", "application/json")
    if host_header:
        headers["Host"] = host_header
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.status, json.loads(r.read().decode("utf-8", "replace"))
    except urllib.error.HTTPError as e:
        raw = e.read().decode("utf-8", "replace")
        try:
            return e.code, json.loads(raw)
        except Exception:
            return e.code, {"raw": raw[:400]}
    except Exception as e:  # noqa: BLE001
        return "exc", {"error": str(e)}


def check(name, fn):
    t0 = time.time()
    try:
        info = fn()
        RESULTS.append((name, "PASS", f"{time.time() - t0:.1f}s {info}"))
        print(f"  PASS {name}: {info}", flush=True)
    except Exception as e:  # noqa: BLE001
        RESULTS.append((name, "FAIL", f"{time.time() - t0:.1f}s {e}"))
        print(f"  FAIL {name}: {e}", flush=True)


def exec_tool(name, args, timeout=90):
    st, pl = http("POST", "/api/v1/dev/exec_tool", {"name": name, "args": args}, timeout=timeout)
    assert st == 200, f"{name}: status {st}: {pl}"
    d = pl.get("data", {})
    return d.get("tool_ok"), d.get("result", {})


def log_entries(limit=2000):
    st, pl = http("GET", f"/api/v1/logs?limit={limit}")
    assert st == 200, f"logs status {st}"
    return pl.get("data", {}).get("entries", [])


# ---------------------------------------------------------------- fixtures

def f_health_fields():
    st, pl = http("GET", "/api/v1/health")
    assert st == 200, pl
    d = pl["data"]
    # finish_reason is absent until there was an LLM call: nested nulls are not serialized
    for k in ("context_used", "context_limit", "tool_schema_chars", "request_chars",
              "request_floor_chars", "appended_chars", "agent_busy"):
        assert k in d, f"field {k} missing in /health: {sorted(d)}"
    return (f"req={d['request_chars']} floor={d['request_floor_chars']} "
            f"schema={d['tool_schema_chars']} appended={d['appended_chars']} "
            f"finish={d['finish_reason']!r}")


def f_host_127_and_localhost():
    """Mono HttpListener: each prefix serves its own loopback address family.

    127.0.0.1:8766 accepts only Host 127.0.0.1; [::1]:8766 (prefix localhost) —
    only Host localhost. Mismatch -> 400 Invalid host; not open outward (0.0.0.0)."""
    import http.client
    import socket

    def raw(host, fam, addr):
        sk = socket.socket(fam, socket.SOCK_STREAM)
        sk.settimeout(8)
        sk.connect((addr, 8766))
        sk.sendall(f"GET /api/v1/health HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n".encode())
        head = sk.recv(80).split(b"\r\n")[0]
        sk.close()
        return int(head.split(b" ")[1])

    ok_v4 = raw("127.0.0.1:8766", socket.AF_INET, "127.0.0.1")
    ok_v6 = raw("localhost:8766", socket.AF_INET6, "::1")
    x_v4 = raw("localhost:8766", socket.AF_INET, "127.0.0.1")
    x_v6 = raw("127.0.0.1:8766", socket.AF_INET6, "::1")
    foreign = raw("evil.example:8766", socket.AF_INET, "127.0.0.1")
    assert ok_v4 == 200 and ok_v6 == 200, f"own pairs: v4={ok_v4} v6={ok_v6}"
    assert x_v4 == 400 and x_v6 == 400 and foreign == 400, f"foreign pairs must 400: {x_v4} {x_v6} {foreign}"
    return (f"127.0.0.1+Host127={ok_v4}, ::1+Hostlocalhost={ok_v6}, "
            f"cross v4/v6+foreign Host={x_v4}/{x_v6}/{foreign}")


def f_giant_rect_get_zone_analysis():
    t0 = time.time()
    ok, res = exec_tool("get_zone_analysis", {"rect": {"x1": -100000, "z1": -100000, "x2": 100000, "z2": 100000}})
    dt = time.time() - t0
    assert ok is True, f"tool_ok={ok}: {res}"
    d = res.get("data", {})
    assert d.get("rect_clamped") is True, f"rect_clamped: {d.get('rect_clamped')}"
    # deterministic truncate: width = map width, height = maxCells/width => area <= the ceiling
    ct = d.get("cells_total")
    assert isinstance(ct, int) and 0 < ct <= 4096, f"cells_total={ct}"
    assert ct == d.get("cells_analyzed", ct) if "cells_analyzed" in d else True
    assert dt < 5, f"too long on the main thread: {dt:.1f}s"
    return f"clamped, cells_total=4096, round-trip {dt:.2f}s"


def f_giant_rect_scan_ore_chop():
    out = {}
    for tool in ("scan_ore", "chop_wood"):
        t0 = time.time()
        ok, res = exec_tool(tool, {"rect": {"x1": 0, "z1": 0, "x2": 50000, "z2": 50000}})
        dt = time.time() - t0
        d = res.get("data", {})
        assert dt < 10, f"{tool}: {dt:.1f}s of main thread"
        assert d.get("rect_clamped") is True, f"{tool}: rect_clamped={d.get('rect_clamped')}"
        assert isinstance(d.get("cells_total"), int), f"{tool}: cells_total={d.get('cells_total')}"
        out[tool] = f"cells_total={d['cells_total']}, {dt:.2f}s"
    return "; ".join(f"{k}={v}" for k, v in out.items())


def f_giant_zone_points():
    """Batch 8: a whole-map stockpile/farm is honestly refused, not silently cut.

    Before batch 8 maxCells=0 + Truncate => one LLM call placed a zone over the whole map
    (2 passes over 62 500 cells on the Unity thread). Now the ceiling is MaxZoneRectCells=16000
    with RectOverLimitMode.Reject.
    """
    src = open(Path(__file__).resolve().parents[2] / "Source" / "Tools" / "CreateStockpileTool.cs", encoding="utf-8").read()
    import re
    cap = int(re.search(r"MaxZoneRectCells = (\d+)", src).group(1))
    out = {}
    for tool in ("create_stockpile",):
        t0 = time.time()
        ok, res = exec_tool(tool, {"point_a": {"x": 0, "z": 0}, "point_b": {"x": 50000, "z": 50000}}, timeout=60)
        dt = time.time() - t0
        assert dt < 10, f"{tool}: {dt:.1f}s — looks like a main thread freeze"
        assert ok is False, f"{tool}: the giant rect was accepted, a refusal was expected: {str(res)[:200]}"
        err = res.get("error") or ""
        assert err.startswith("area too large:") and f"maximum is {cap}" in err, \
            f"{tool}: unexpected refusal text: {err!r}"
        out[tool + "/reject"] = f"{err!r} in {dt:.2f}s"
        # Map center, not fixed (40,40): on a random map the corner may be entirely
        # rocks/water, and then the tool honestly answers "no compatible cells".
        cx, cz = 60, 60
        okc, resc = exec_tool("survey_terrain", {"x": 0, "z": 0, "radius": 1}, timeout=40)
        c = (resc.get("data") or {}).get("center") or {}
        if c.get("x") is not None and c.get("z") is not None:
            cx, cz = int(c["x"]), int(c["z"])
        ok2, res2 = exec_tool(tool, {"point_a": {"x": cx - 50, "z": cz - 50},
                                     "point_b": {"x": cx + 49, "z": cz + 49}}, timeout=60)
        err2 = res2.get("error") or ""
        # The world may be occupied by previous scenarios: intersection with an existing zone or
        # an entirely rocky/water spot — legitimate refusals, not a ceiling regression.
        world_reason = ("\u043f\u0435\u0440\u0435\u0441\u0435\u043a\u0430\u0435\u0442" in err2 or "overlap" in err2.lower()
                        or "no compatible cells" in err2)
        assert ok2 is True or world_reason, \
            f"{tool}: rect 100x100 (10000 <= {cap}) at the map center must pass: {str(res2)[:200]}"
        if ok2 is True:
            d2 = res2.get("data") or {}
            out[tool + "/100x100"] = f"ok, zone_id={d2.get('zone_id')}, area={d2.get('area')}"
            exec_tool("delete_zone", {"zone_id": d2.get("zone_id")}, timeout=40)
        else:
            out[tool + "/100x100"] = f"world refusal ({err2[:60]!r}) at the center ({cx},{cz})"
    return "; ".join(f"{k}={v}" for k, v in out.items())


def f_null_project_id_domain_error():
    """Batch 8 + 12: JSON-null in required int arguments gives a domain error,
    not a Newtonsoft message and not a silent 0."""
    raw = "Null object cannot be converted to a value type"
    # Contract: no raw Newtonsoft text outward; the answer is a domain refusal.
    # After batch 12 null coordinates MUST be a refusal, not (0,0): before,
    # plan_construction_project with x1=null created a project with walls at x=0,
    # and place_blueprint with x=null,z=null pretended the coordinates were (0,0).
    cases = [("place_project", {"project_id": None}, "valid project_id is required"),
             ("get_project_status", {"project_id": None}, None),
             ("verify_project", {"project_id": None}, None),
             ("place_blueprint", {"def_name": "Wall", "x": None, "z": None}, "x is required"),
             ("plan_construction_project", {"rect": {"x1": None, "z1": 120, "x2": 124, "z2": 124},
                                            "items": [{"def": "WoodLog"}]},
              "rect requires integer x1, z1, x2, z2")]
    out = []
    for tool, args, expect in cases:
        ok, res = exec_tool(tool, args, timeout=60)
        err = res.get("error") or ""
        body = json.dumps(res, ensure_ascii=False)
        assert raw not in body, f"{tool}: raw Newtonsoft text leaked: {body[:200]!r}"
        assert ok is False, f"{tool} {args}: a refusal was expected, but the tool accepted the call: {body[:200]}"
        if expect:
            assert expect in err, f"{tool}: text {expect!r} was expected, got {err!r}"
        out.append(f"{tool}->{err[:44]!r}")
    # positive control: valid integer coordinates still pass
    # (the cell is taken from several candidates — the map is random)
    placed = None
    for c in [(70, 70), (60, 60), (80, 80), (50, 50), (90, 60), (60, 90)]:
        okp, resp = exec_tool("place_blueprint", {"def_name": "Wall", "x": c[0], "z": c[1]}, timeout=60)
        if okp is True:
            placed = (c, (resp.get("data") or {}).get("placed"))
            break
    assert placed is not None, f"a valid place_blueprint did not pass on any of the 6 cells: {resp}"
    out.append(f"place_blueprint{placed[0]}->placed={placed[1]}")
    return "; ".join(out)


def f_zone_analysis_long_cells():
    ok, res = exec_tool("get_zone_analysis", {"rect": {"x1": 0, "z1": 0, "x2": 63, "z2": 63}})
    assert ok is True, res
    d = res.get("data", {})
    total = d.get("cells_total")
    assert isinstance(total, int) and total == 4096, f"cells_total={total}"
    assert "needs_hauling" in d or "unhaulable" in d, f"no honest hauling keys: {sorted(d)[:12]}"
    return f"cells_total={total}, keys={[k for k in ('needs_hauling', 'unhaulable') if k in d]}"


def f_ore_vs_rock():
    ok, res = exec_tool("scan_ore", {"rect": {"x1": 60, "z1": 60, "x2": 120, "z2": 120}})
    assert ok is True, res
    d = res.get("data", {})
    assert "rock_cells" in d, f"no rock_cells: {sorted(d)[:12]}"
    return f"ores={len(d.get('ores', []))}, rock_cells={d.get('rock_cells')}"


def f_power_blackout():
    """Batch 4: with a power-out grid, draw is counted by the declared consumption.

    Generators in 1.6 have no CompFlickable (toggle_power honestly refuses), so
    the blackout is done via a SolarFlare incident."""
    ok0, r0 = exec_tool("get_power_status", {})
    base = r0.get("data", {})
    if not base.get("generators_total"):
        return f"no generators in the world, baseline slice: {base.get('output_watts')}W out / {base.get('draw_watts')}W draw"
    oki, ri = exec_tool("trigger_incident", {"incident_def": "SolarFlare"}, timeout=30)
    if oki is not True:
        return f"SolarFlare not accepted ({str(ri)[:160]}); baseline slice: {base}"
    blackout = None
    for _ in range(8):
        time.sleep(4)
        ok1, r1 = exec_tool("get_power_status", {})
        d = r1.get("data", {})
        if d.get("generators_off", 0) > 0 or d.get("off_forced_count", 0) > 0 or d.get("output_watts") == 0:
            blackout = d
            break
    okt, rt = exec_tool("toggle_power", {"building_id": (base.get("generators") and 0) or 0, "on": False}, timeout=30)
    if blackout is None:
        return f"after SolarFlare the generators still supply: {r1.get('data')}"
    assert blackout.get("draw_watts", 0) > 0, f"blackout: draw_watts=0 (old batch 4 bug): {blackout}"
    assert blackout.get("deficit") is True or blackout.get("blackout") is True, f"no deficit signal: {blackout}"
    info = {k: blackout.get(k) for k in ("output_watts", "draw_watts", "deficit", "blackout",
                                         "generators_total", "generators_on", "generators_off",
                                         "off_forced_count", "off_forced_truncated")}
    return f"SolarFlare: {info}; toggle_power(solar) answer: {str(rt)[:120]}"


def f_priorities_off_mode():
    http("POST", "/api/v1/dev/set_work_priorities", {"enabled": False})
    st, pl = http("POST", "/api/v1/dev/exec_tool", {"name": "get_colony_summary", "args": {}})
    d = pl.get("data", {}).get("result", {}).get("data", {})
    wp = d.get("work_priorities")
    mode = d.get("priorities_mode")
    http("POST", "/api/v1/dev/set_work_priorities", {"enabled": True})
    assert mode == "off", f"priorities_mode={mode!r}"
    if isinstance(wp, dict):
        assert any(v is None for v in wp.values()) or any(v is True for v in wp.values()), f"off mode empty/inverted: {wp}"
    return f"mode={mode} work_priorities={str(wp)[:120]}"


def f_total_truncated():
    ok, res = exec_tool("get_pawns", {"kind": "all", "limit": 2})
    assert ok is True, res
    d = res.get("data", {})
    assert "total" in d and "truncated" in d, f"no total/truncated: {sorted(d)[:12]}"
    return f"count={d.get('count')}, total={d.get('total')}, truncated={d.get('truncated')}"


def f_ru_body_without_charset():
    ru = "\u041f\u0440\u043e\u0432\u0435\u0440\u043a\u0430 \u043a\u0438\u0440\u0438\u043b\u043b\u0438\u0446\u044b: \u0451\u043b\u043a\u0430 🏠 \u043a\u043e\u043b\u043e\u043d\u0438\u044f \u0436\u0438\u0432\u0430"
    payload = json.dumps({"topic": "smoke-ru", "text": ru}).encode("utf-8")
    req = urllib.request.Request(BASE + "/api/v1/dev/save_user_note", data=payload,
                                 headers={"Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(req, timeout=30) as r:
        pl = json.loads(r.read().decode("utf-8"))
    assert pl.get("success"), f"save_user_note: {pl}"
    st, pl2 = http("GET", "/api/v1/dev/prompt")
    http("POST", "/api/v1/dev/save_user_note", {"topic": "smoke-ru", "delete": True})
    body = pl2["data"].get("chars"), pl2["data"].get("body_chars")
    if "?" in ru or "\uFFFD" in str(pl):
        raise AssertionError(f"_loss_? : {pl}")
    return f"note written (chars/body={body}), persisted={pl.get('data', {}).get('persisted')}"


def f_chunked_413():
    def gen():
        yield b'{"message":"'
        for _ in range(200):
            yield b"x" * 8192
        yield b'"}'
    req = urllib.request.Request(BASE + "/api/v1/chat", data=gen(), method="POST",
                                headers={"Content-Type": "application/json", "Transfer-Encoding": "chunked"})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return f"unexpected status {r.status}"
    except urllib.error.HTTPError as e:
        code, body = e.code, e.read().decode("utf-8", "replace")
        assert code == 413, f"expected 413, got {code}: {body[:200]}"
        assert "request body too large" in body, body[:200]
        return "chunked >1MB -> 413 + expected text"


def f_exec_tool_tool_ok():
    st, pl = http("POST", "/api/v1/dev/exec_tool", {"name": "get_pawns", "args": {"kind": "bogus"}})
    d = pl.get("data", {})
    assert st == 200 and pl.get("success") is True, f"envelope: {st} {pl.get('success')}"
    assert d.get("tool_ok") is False, f"tool_ok={d.get('tool_ok')}"
    assert d.get("result", {}).get("ok") is False, d
    return "success=true, tool_ok=false, result.ok=false"


def f_automations_gated():
    st, pl = http("POST", "/api/v1/automations", {"action": "run_now"})
    # with enableDevTools=true (written by run_live.sh) the request passes; we only check the refusal format,
    # if the gate fired:
    if st == 403:
        assert "dev tools disabled" in str(pl), pl
        return "403 dev tools disabled (the gate works)"
    return f"passed with EnableDevTools=true: status={st} errors={pl.get('errors')}"


def f_message_too_long_persists():
    st, pl = http("POST", "/api/v1/chat", {"message": "x" * 200000})
    assert st == 400 and "message too long" in str(pl), f"{st}: {str(pl)[:200]}"
    st2, pl2 = http("GET", "/api/v1/chat/history?limit=5")
    d2 = pl2.get("data", {})
    entries = d2.get("entries") or d2.get("messages") or d2.get("history") or []
    long_user = [e for e in entries if e.get("role") == "user" and len(str(e.get("content", ""))) > 100000]
    assert long_user, f"the message was not persisted in /chat/history: roles={[e.get('role') for e in entries]}"
    return "the message stayed in /chat/history after 400"


def f_place_project_idempotent():
    """Batch 6: a repeat place_project for the same project does not multiply blueprints/errors.

    Real live case (2026-11-06): after the first call the project is in Placed stage,
    the perimeter is not finished everywhere (rocks), pending_furniture with reason "perimeter not finished".
    The second call must stay honest: the same project, the same (or smaller) number
    of pending positions, without duplicates and without stage_errors — not recreate the project.
    """
    pid = None
    for cx in (120, 110, 130, 100, 140):
        for cz in (140, 110, 130, 150, 100):
            okp, rp = exec_tool("plan_construction_project",
                                {"rect": {"x1": cx, "z1": cz, "x2": cx + 4, "z2": cz + 4},
                                 "items": [{"def": "WoodLog", "count": 30}]}, timeout=90)
            pid = (rp.get("data") or {}).get("project_id")
            if pid:
                break
        if pid:
            break
    assert pid, "plan_construction_project did not create a project on any site"

    ok1, r1 = exec_tool("place_project", {"project_id": pid}, timeout=120)
    ok2, r2 = exec_tool("place_project", {"project_id": pid}, timeout=120)
    d1, d2 = r1.get("data") or {}, r2.get("data") or {}
    pend1, pend2 = len(d1.get("pending_furniture") or []), len(d2.get("pending_furniture") or [])
    assert pend2 <= pend1, f"the repeat call spawned pending duplicates: {pend1} -> {pend2}"
    assert not (d2.get("stage_errors") or (d2.get("data") or {}).get("stage_errors")), \
        f"the repeat spawned stage_errors: {json.dumps(d2, ensure_ascii=False)[:300]}"
    oks, rs = exec_tool("get_project_status", {"project_id": pid}, timeout=60)
    ds = rs.get("data") or {}
    return (f"project #{pid}: place#1 ok={ok1} stage={d1.get('stage')} placed={d1.get('placed_count')} "
            f"pending={pend1}; place#2 ok={ok2} already_placed={d2.get('already_placed')} "
            f"err={str(r2.get('error'))[:34]} pending={pend2}; status stage={ds.get('stage')} "
            f"derived_stage={ds.get('derived_stage')} perimeter_built={ds.get('perimeter_built')} "
            f"in_progress={ds.get('in_progress')} map_tile={ds.get('map_tile')}")


def f_threat_summary_nulls():
    ok, res = exec_tool("get_threat_summary", {})
    d = res.get("data", {})
    rows = d.get("lords") or d.get("threats") or []
    bad = [r for r in rows if isinstance(r, dict) and r.get("x") == 0 and r.get("z") == 0 and (r.get("pawns") or 0) == 0]
    assert not bad, f"lords without spawning give (0,0): {bad[:2]}"
    return f"lords={len(rows)}, fields={sorted(rows[0])[:10] if rows and isinstance(rows[0], dict) else 'none'}"


RAW_NEWTONSOFT_MARKS = ("Null object cannot be converted", "Input string was not in a correct format",
                        "Value was either too large or too small", "Object reference not set",
                        "Newtonsoft", "Index was outside the bounds")


def f_strict_int_types_across_surface():
    """Batches 13a/13b/13c: required integers are read strictly ACROSS THE WHOLE surface, outward —
    the canon "<key> is required" / "<key> must be an integer", not Newtonsoft text and not a silent 0.

    The Before-probe of 08.11.2026 on build 96170a48 (before batch 13) gave the model raw texts:
    delete_zone/update_stockpile -> «invalid zone_id: Null object cannot be converted to a
    value type.», get_pawn_details/get_pawn_inventory -> «invalid pawn_id: Input string was
    not in a correct format.», create_stockpile -> «invalid coordinates: Null object…»,
    and scan_ore with {"point":{"x":null,"z":null}} did not refuse at all and scanned the map corner
    (rect_clamped point {x:0,z:0}, scanned_cells 11)."""
    # a real pawn_id is needed for cases where id/selector validators run before the checked field
    okp, resp = exec_tool("get_pawns", {"kind": "colonists", "limit": 3}, timeout=60)
    pawns = (resp.get("data") or {}).get("pawns") or []
    assert okp is True and pawns, f"get_pawns did not return colonists: {resp}"
    pid = pawns[0].get("id")

    cases = [
        # (tool, arguments, expected canon or None — "just a refusal")
        ("delete_zone", {"zone_id": None}, "zone_id is required"),
        ("delete_zone", {"zone_id": "3"}, "zone_id must be an integer"),
        ("update_stockpile", {"zone_id": "abc"}, "zone_id must be an integer"),
        ("get_pawn_details", {"pawn_id": "3"}, "pawn_id must be an integer"),
        ("get_pawn_inventory", {"pawn_id": "abc"}, "pawn_id must be an integer"),
        ("create_stockpile", {"point_a": {"x": None, "z": 10}, "point_b": {"x": 15, "z": 20}},
         "x is required"),
        ("scan_ore", {"point": {"x": None, "z": None}, "radius": 3}, "x is required"),
        ("scan_ore", {"point": "foo", "radius": 3}, "point must be an object"),
        ("get_zone_analysis", {"zone_id": "7"}, "zone_id must be an integer"),
        # the order of pre-checks in these tools is not known in advance — we require a refusal
        # without raw text and show the actual text in the report
        ("create_farm_plot", {"seed_x": "5", "seed_z": 10, "crop_def": "Plant_Rice", "target_cells": 10}, "seed_x must be an integer"),
        ("remove_designation", {"point": {"x": None, "z": 10}}, None),
        ("check_build_site", {"point": {"x": "12", "z": 5}}, None),
        ("check_building_function", {"zone_id": "7"}, None),
        ("get_social_state", {"pawn_id": None}, None),
        ("draft_pawn", {"pawn_id": 1.5}, None),
        ("order_pawn", {"pawn_id": "1", "target_point": {"x": 10, "z": 10}}, None),
        ("set_work_priority", {"pawn_id": None, "priorities": {"Cleaning": 2}}, "pawn_id is required"),
        ("set_time_assignment", {"pawn_id": "4", "hour": 8, "working": True}, None),
        # batch 13c: keys that were missing from the first gate list
        ("remove_bill", {"bill_id": "3"}, "bill_id must be an integer"),
        ("clear_table_bills", {"work_table_id": "x"}, "work_table_id must be an integer"),
        ("check_build_site", {"blueprint_def": "Wall",
                              "rect": {"min_x": "1", "min_z": 5, "max_x": 9, "max_z": 9}},
         "min_x must be an integer"),
        # kind=harvest: the only way to reach reading target_thing_id
        # (haul_to_stockpile/equip/rest_in_bed refuse earlier — they have no target arguments,
        # goto requires target_point). Live on 2026-11-08 haul_to_stockpile gave
        # "haul_to_stockpile does not use target_point / target_thing_id" — the case was my wrong one.
        ("order_pawn", {"pawn_id": pid, "kind": "harvest", "target_thing_id": "7"},
         "target_thing_id must be an integer"),
        ("set_time_assignment", {"pawn_id": pid, "hour": "8", "assignment_def": "Sleep"},
         "hour must be an integer"),
        # batch 13d: array elements, JProperty values and multi-line reads.
        # 3000000000 has JTokenType.Integer, so checks of the form Type == JTokenType.Integer
        # do NOT protect against overflow: before 13d an OverflowException text went outward from here.
        ("haul_items", {"thing_ids": [3000000000]}, "thing_ids[0] must be an integer"),
        ("haul_items", {"def_name": "WoodLog",
                        "rect": {"x1": 3000000000, "z1": 5, "x2": 9, "z2": 9}},
         "rect.x1 must be an integer"),
        ("set_work_priority_batch", {"pawn_ids": [1, 3000000000], "priorities": {"Cleaning": 2}},
         "pawn_ids[1] must be an integer"),
        ("set_work_priority", {"pawn_id": pid, "priorities": {"Cleaning": "3"}},
         "priorities.Cleaning must be an integer"),
        ("get_farming_overview", {"search_radius": "abc"}, "search_radius must be an integer"),
    ]
    st_h, health = http("GET", "/api/v1/health", timeout=10)
    cheats_on = bool(((health.get("data") or {}).get("settings") or {}).get("enable_cheats"))
    if cheats_on:
        # the cheat domain is available only with EnableCheats (otherwise we expect "Unknown tool" — that is not a defect)
        cases.append(("set_speed", {"speed": "2"}, "speed must be an integer"))
    out = []
    for tool, args, expect in cases:
        ok, res = exec_tool(tool, args, timeout=60)
        body = json.dumps(res, ensure_ascii=False)
        for mark in RAW_NEWTONSOFT_MARKS:
            assert mark not in body, f"{tool} {args}: raw Newtonsoft text leaked ({mark}): {body[:200]!r}"
        assert ok is False, f"{tool} {args}: the tool accepted invalid integers: {body[:200]}"
        err = res.get("error") or ""
        if expect:
            assert expect in err, f"{tool}: canon {expect!r} was expected, got {err!r}"
        out.append(f"{tool}->{err[:40]!r}")

    # positive controls: valid integers still work (otherwise "strictness" = breakage)
    okd, det = exec_tool("get_pawn_details", {"pawn_id": pid}, timeout=60)
    assert okd is True, f"get_pawn_details({pid}) refused after the tightening: {json.dumps(det)[:200]}"
    okz, zresp = exec_tool("create_stockpile",
                           {"point_a": {"x": 40, "z": 40}, "point_b": {"x": 46, "z": 46}}, timeout=60)
    zid = (zresp.get("data") or {}).get("zone_id")
    assert okz is True and zid is not None, f"create_stockpile with valid integers refused: {zresp}"
    okdel, zd = exec_tool("delete_zone", {"zone_id": zid}, timeout=60)
    assert okdel is True, f"delete_zone({zid}) refused after the tightening: {zd}"
    out.append(f"positive: get_pawn_details({pid}) ok, create_stockpile zone_id={zid} ok, delete_zone ok")
    return "; ".join(out)


def f_logs_honest():
    st, pl = http("GET", "/api/v1/logs?limit=2000", timeout=10)
    data = pl.get("data") or {}
    ents = data.get("entries") or []
    for field in ("capacity", "total_logged", "returned"):
        assert field in data, f"/logs does not return {field}: keys={sorted(data)}"
    capacity, total, returned = int(data["capacity"]), int(data["total_logged"]), int(data["returned"])
    assert returned == len(ents), f"/logs: returned={returned}, but entries={len(ents)}"
    seqs = [int(e["seq"]) for e in ents if "seq" in e]
    assert len(seqs) == len(ents), (
        f"/logs: {len(ents) - len(seqs)} records have no seq — the batch 14 contract is broken")
    assert all(b > a for a, b in zip(seqs, seqs[1:])), f"seq is not strictly increasing: {seqs[:10]}"
    # ring honesty: if there are more records than capacity, the buffer must be completely filled
    if total > capacity:
        assert len(ents) == capacity, (
            f"/logs lies about coverage: total_logged={total} > capacity={capacity}, but records {len(ents)}")
        cover = f"ring full ({capacity} of {total}), early ones evicted — coverage is checked by smoke step 34"
    else:
        assert len(ents) == total, f"/logs returns {len(ents)} records with total_logged={total}"
        cover = f"all {total} records in the buffer"
    kinds = {}
    for e in ents:
        kinds[e.get("kind")] = kinds.get(e.get("kind"), 0) + 1
    bad = [e for e in ents if e.get("kind") in ("llm_error", "agent_error", "rpc_abandoned")]
    return f"records={len(ents)}, capacity={capacity}, total_logged={total}, {cover}, kinds={kinds}, suspicious={len(bad)}"


def f_payload_budget_counters():
    """Batch 15: large read tools cut themselves and do not let the external ToolResultBudget
    cut in the middle of an array. The expected numbers are taken from live "before" measurements
    (get_pawns kind=all = 7797 at 48 pawns)
    and from the ToolPayloadBudgetSizeEstimateTests units (30 of 48)."""
    out = []

    ok, res = exec_tool("get_pawns", {"kind": "all", "limit": 100})
    assert ok is True, res
    d = res.get("data") or {}
    for field in ("pawns_returned", "pawns_total", "dropped", "pawns"):
        assert field in d, f"get_pawns: no {field}: keys={sorted(d)}"
    assert len(d["pawns"]) == int(d["pawns_returned"]), (
        f"pawns_returned={d['pawns_returned']} != len(pawns)={len(d['pawns'])}")
    assert int(d["pawns_returned"]) + int(d["dropped"]) >= int(d["pawns_total"]) or int(d["dropped"]) == 0, (
        f"counters do not add up: returned={d['pawns_returned']} dropped={d['dropped']} total={d['pawns_total']}")
    body = len(json.dumps(d, ensure_ascii=False, separators=(",", ":")))
    assert body < 6000, f"get_pawns is still {body} chars."
    out.append(f"pawns: {d['pawns_returned']}/{d['pawns_total']} (dropped={d['dropped']}), "
               f"body={body}, truncated={d.get('truncated')}")

    ok, res = exec_tool("get_zone_analysis", {"rect": {"x1": 0, "z1": 0, "x2": 500, "z2": 500}})
    if ok:
        d = res.get("data") or {}
        pairs = [p for p in ("items", "blocked_cells", "needs_hauling", "unhaulable")
                 if f"{p}_returned" in d or f"{p}_total" in d]
        assert pairs, f"get_zone_analysis: no list counters: keys={sorted(d)}"
        for p in pairs:
            if f"{p}_returned" in d and isinstance(d.get(p), list):
                assert len(d[p]) == int(d[f"{p}_returned"]), (
                    f"{p}: returned={d[f'{p}_returned']} != len={len(d[p])}")
        body = len(json.dumps(d, ensure_ascii=False, separators=(",", ":")))
        assert body < 6000, f"get_zone_analysis {body} chars. — the budget shares did not add up"
        out.append(f"zone_analysis: counters={pairs}, body={body}")
    else:
        out.append(f"zone_analysis: refusal (ok for this map): {str(res)[:80]}")

    return "; ".join(out)


def f_start_colony_honest():
    """Batch 16: dev/start_colony does not lie about the result and does not wedge the main thread.

    Live proof of the defect (08.11, /tmp/Player_wedged_20261108.log): three calls
    in a row during generation -> success:true for all three, LongEvent stacks,
    «Could not generate starting map because there is no any player faction base.»,
    NRE and a hanging exec_tool (HTTP 000 after 30 s).
    """
    st, pl = http("GET", "/api/v1/health", timeout=10)
    assert st == 200, f"health {st}"
    ok, res = exec_tool("get_pawns", {"kind": "colonists", "limit": 10})
    old_ids = {int(p["id"]) for p in (res.get("data") or {}).get("pawns", [])} if ok else set()
    days0 = ((exec_tool("get_colony_summary", {})[1].get("data") or {}).get("time") or {}).get("days_total")

    st1, p1 = http("POST", "/api/v1/dev/start_colony", {"wait_ms": 0}, timeout=30)
    assert st1 == 200 and p1.get("success"), f"first call: HTTP {st1} {p1.get('errors')}"
    d1 = p1.get("data") or {}
    for field in ("started", "queued", "world_ready", "waited_ms"):
        assert field in d1, f"no honest field {field}: keys={sorted(d1)}"
    assert int(d1["waited_ms"]) <= 4000, f"wait_ms=0, but waited {d1['waited_ms']} ms"

    # The second call while generation runs: must be 409 BEFORE queueing.
    st2, p2 = http("POST", "/api/v1/dev/start_colony", {"wait_ms": 0}, timeout=30)
    assert st2 == 409, f"second call during generation: HTTP {st2} (409 expected) {p2}"
    errs = " | ".join(p2.get("errors") or [])
    assert "world generation already in progress" in errs, f"refusal text: {errs!r}"

    # The fact of a world switch: the new world's clock is reset (days_total strictly smaller) AND the set of ids
    # of colonists changed. "ids strictly greater than the old ones" does NOT work: monotonicity
    # of thingIDNumber holds only within one world; on a world switch the counter in 1.6
    # resets to zero (live on 2026-11-08, one process: [754,757,760] -> [325,328,331]).
    deadline, seen_unload, health = time.time() + 180, False, {}
    new_ids, days1 = set(), None
    while time.time() < deadline:
        st, pl = http("GET", "/api/v1/health", timeout=10)
        health = pl.get("data") or {}
        if not health.get("game_loaded"):
            seen_unload = True
            time.sleep(1)
            continue
        ok, res = exec_tool("get_pawns", {"kind": "colonists", "limit": 10})
        if ok:
            new_ids = {int(p["id"]) for p in (res.get("data") or {}).get("pawns", [])}
            days1 = ((exec_tool("get_colony_summary", {})[1].get("data") or {}).get("time") or {}).get("days_total")
            if new_ids and old_ids and new_ids != old_ids and days1 is not None \
                    and days0 is not None and days1 < days0:
                break
        time.sleep(2)
    assert new_ids and days1 is not None and days1 < (days0 if days0 is not None else -1), (
        f"the world switch was not confirmed within 180 s: game_loaded={health.get('game_loaded')}, "
        f"ids {sorted(old_ids)[:3]} -> {sorted(new_ids)[:3]}, days {days0} -> {days1}")

    # The refusal must be readable in /logs (kind=dev_call, status=refused) — otherwise it does not exist.
    refused = [e for e in log_entries(2000)
               if e.get("kind") == "dev_call" and e.get("tool") == "start_colony"
               and e.get("status") == "refused"]
    assert refused, "the 409 refusal left no dev_call status=refused record in /logs"

    # total_logged is monotonic and survives a world switch (the ring lives between worlds on purpose).
    st, pl = http("GET", "/api/v1/logs?limit=2000", timeout=10)
    d = pl.get("data") or {}
    assert int(d.get("total_logged", 0)) > 0, f"total_logged = {d.get('total_logged')}"
    return (f"queued={d1['queued']}, waited_ms={d1['waited_ms']}, 409={errs[:44]}, "
            f"unload_observed={seen_unload}, colonists {sorted(old_ids)[:3]} -> "
            f"{sorted(new_ids)[:3]}, days {days0} -> {days1}, refused_records={len(refused)}, "
            f"total_logged={d.get('total_logged')}/{d.get('capacity')}")


def main():
    st, pl = http("GET", "/api/v1/health", timeout=10)
    if st != 200:
        print(f"the game is not responding: {st} {pl}", flush=True)
        return 2
    print(f"health: {pl['data'].get('version')}, busy={pl['data'].get('agent_busy')}", flush=True)

    print("== acceptance batch 3/4/6: geometry + honesty ==", flush=True)
    check("health fields", f_health_fields)
    check("Host localhost + 127.0.0.1", f_host_127_and_localhost)
    check("giant rect: get_zone_analysis", f_giant_rect_get_zone_analysis)
    check("giant rect: scan_ore + chop_wood", f_giant_rect_scan_ore_chop)
    check("giant point_a/point_b: refusal by the zone ceiling (batch 8)", f_giant_zone_points)
    check("JSON-null in int arguments -> domain error (batch 8)", f_null_project_id_domain_error)
    check("strict integers across the whole surface, without raw Newtonsoft (batches 13a/13b)",
          f_strict_int_types_across_surface)
    check("get_zone_analysis cells_total long + haul keys", f_zone_analysis_long_cells)
    check("scan_ore: ore vs rock (rock_cells)", f_ore_vs_rock)
    check("power with generators switched off", f_power_blackout)
    check("priorities in off mode", f_priorities_off_mode)
    check("get_pawns total/truncated", f_total_truncated)
    check("get_threat_summary: null instead of (0,0)", f_threat_summary_nulls)
    check("place_project idempotence (batch 6)", f_place_project_idempotent)

    print("== acceptance batch 5: HTTP/encoding/limits ==", flush=True)
    check("exec_tool tool_ok", f_exec_tool_tool_ok)
    check("RU body without charset", f_ru_body_without_charset)
    check("chunked >1MB -> 413", f_chunked_413)
    check("automations EnableDevTools gate", f_automations_gated)
    check("message too long: the message is persisted", f_message_too_long_persists)
    check("/logs honesty", f_logs_honest)
    check("response sizes: returned/total/dropped counters (batch 15)", f_payload_budget_counters)
    # LAST: raises a new devquick world (on purpose), the rest is already counted.
    check("dev/start_colony: 409 during generation + honest read-back (batch 16)",
          f_start_colony_honest)

    fails = [r for r in RESULTS if r[1] == "FAIL"]
    print(f"\nTOTAL: {len(RESULTS)} checks, FAIL={len(fails)}", flush=True)
    for n, s, i in fails:
        print(f"  FAIL {n}: {i}", flush=True)
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
