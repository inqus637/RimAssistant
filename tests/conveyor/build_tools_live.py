#!/usr/bin/env python3
"""Live acceptance of assess_build_site + order_build (det, no LLM).

Usage: ./tests/conveyor/build_tools_live.py [--base http://localhost:8766] [--chat]
Requires EnableDevTools=true and a running game. Writes raw evidence to
/tmp/build_tools_live_results.jsonl and a compact table to stdout.
Never launches or kills the game.
"""
import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.request

BASE = "http://localhost:8766"
EVIDENCE = "/tmp/build_tools_live_results.jsonl"
PLAYER_LOG = os.path.expanduser(
    "~/.config/unity3d/Ludeon Studios/RimWorld by Ludeon Studios/Player.log")

results = []


def http(method, path, body=None, timeout=60):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(
        BASE + path, data=data, method=method,
        headers={"Content-Type": "application/json", "Origin": "http://localhost:8766"})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.status, json.loads(r.read().decode("utf-8", "replace"))
    except urllib.error.HTTPError as e:
        raw = e.read().decode("utf-8", "replace")
        try:
            return e.code, json.loads(raw)
        except Exception:
            return e.code, {"raw": raw}
    except (urllib.error.URLError, OSError) as e:
        return 0, {"conn_error": str(e)}


def body_of(parsed):
    """Tools return {"ok":..,"data":{...}}; the keys of interest lie in data."""
    if isinstance(parsed, dict):
        d = parsed.get("data")
        if isinstance(d, dict):
            return d
        return parsed
    return {}


def tool(name, args, note=""):
    st, env = http("POST", "/api/v1/dev/exec_tool", {"name": name, "args": args})
    data = env.get("data") or {}
    raw = data.get("result")
    parsed = raw if isinstance(raw, dict) else None
    if isinstance(raw, str):
        try:
            parsed = json.loads(raw)
        except Exception:
            parsed = None
    rec = {"tool": name, "args": args, "http": st, "tool_ok": data.get("tool_ok"),
           "note": note, "result": parsed if parsed is not None else raw}
    results.append(rec)
    with open(EVIDENCE, "a", encoding="utf-8") as f:
        f.write(json.dumps(rec, ensure_ascii=False) + "\n")
    body = body_of(parsed)
    if name == "assess_build_site":
        ASSESS_BUDGET.append((note, assess_selfbudget_check(parsed)))
    keys = ""
    if isinstance(parsed, dict):
        interesting = ["ok", "status", "verdict", "project_id", "plan_id", "walls_placed",
                       "doors_placed", "floors_placed", "shared_walls", "wall_def", "floor_def",
                       "door_def", "rect", "cells", "errors", "error", "note", "reasons",
                       "prep_work", "deficit", "materials", "floors_available_now",
                       "walls_available_now", "blocked_cells", "obstacles_designated",
                       "unreachable_after_build", "already_unreachable", "reachability_unverified",
                       "derived_stage", "perimeter_built", "candidates_returned", "terrain",
                       "nearest_shift", "hint", "hints", "finished", "current"]
        keys = " ".join(
            f"{k}={json.dumps(body[k], ensure_ascii=False)[:220]}"
            for k in interesting if k in body)
    print(f"--- {name} {note}\n    http={st} tool_ok={data.get('tool_ok')} {keys}")
    if isinstance(parsed, dict) and not parsed.get("ok", True):
        print(f"    ERRORS: {json.dumps(parsed.get('errors') or parsed.get('error') or body.get('errors'), ensure_ascii=False)[:400]}")
    return parsed


BUDGET_KEYS = ["candidates", "prep_work", "obstacles", "shared_wall_cells", "floors_available_now",
               "walls_available_now", "cost_positions", "deficit", "notes",
               "materials_available", "materials_in_storage", "materials_on_ground"]

# (note, verdict) per live assess_build_site of the run
ASSESS_BUDGET = []


def assess_selfbudget_check(parsed):
    """D11: assess_build_site must budget itself. The external ToolResultBudget (6000)
    must not cut it (otherwise the agent gets a payload with `...[truncated]`), and for every budget
    key the sum returned + dropped == total must hold."""
    out = {"ok": False, "payload_chars": 0, "problems": [], "counters": {}}
    if not isinstance(parsed, dict):
        out["problems"] = ["no response parse"]
        return out
    raw = json.dumps(parsed, ensure_ascii=False)
    out["payload_chars"] = len(raw)
    body = body_of(parsed)
    problems = []
    if "...[truncated]" in raw or body.get("truncated"):
        problems.append("external truncation marker (payload did not fit into 6000)")
    for k in BUDGET_KEYS:
        rk, tk, dk = k + "_returned", k + "_total", k + "_dropped"
        if rk in body and tk in body and dk in body:
            vals = (body[rk], body[tk], body[dk])
            if not all(isinstance(v, int) and not isinstance(v, bool) for v in vals):
                problems.append(f"{k}: counters not integers {vals}")
            elif vals[0] + vals[2] != vals[1]:
                problems.append(f"{k}: {vals[0]}+{vals[2]} != {vals[1]}")
            out["counters"][k] = list(vals)
    if len(raw) > 6000:
        problems.append(f"payload {len(raw)} > 6000")
    out["problems"] = problems[:6]
    out["ok"] = not problems
    return out


def main():
    global BASE
    ap = argparse.ArgumentParser()
    ap.add_argument("--base", default=BASE)
    ap.add_argument("--chat", action="store_true", help="also probe one LLM build scenario")
    ap.add_argument("--skip-start", action="store_true", help="colony already started")
    a = ap.parse_args()
    BASE = a.base

    open(EVIDENCE, "w").close()
    log_offset = os.path.getsize(PLAYER_LOG) if os.path.exists(PLAYER_LOG) else 0

    # 1. health
    t0 = time.time()
    while time.time() - t0 < 180:
        st, env = http("GET", "/api/v1/health", timeout=5)
        if st == 200:
            print(f"health ok after {time.time()-t0:.1f}s")
            break
        time.sleep(2)
    else:
        print("FAIL: /health never answered")
        return 1

    if not a.skip_start:
        # 409 from pre-flight = any LongEvent is running (on the main menu this is routine
        # asset warm-up), not "generation already running" -> we try again.
        deadline = time.time() + 90
        while time.time() < deadline:
            st, env = http("POST", "/api/v1/dev/start_colony", {"wait_ms": 20000}, timeout=40)
            print(f"start_colony http={st} data={json.dumps(env.get('data'), ensure_ascii=False)[:300]}")
            if st == 409:
                time.sleep(6)
                continue
            break
        for _ in range(45):
            st, env = http("GET", "/api/v1/health", timeout=5)
            d = env.get("data") or {}
            if d.get("game_loaded"):
                break
            time.sleep(4)
        else:
            print("FAIL: game_loaded never became true")
            return 1

    # 2. B0 facts: research state of a fresh start, defs inventory
    tool("get_research_status", {}, "(B0: what is researched in capsule start)")
    tool("lookup_defs", {"category": "buildings", "query": "Wall", "limit": 10}, "(B0: wall defs)")
    tool("lookup_defs", {"category": "buildings", "query": "Door", "limit": 10}, "(B0: door defs)")
    tool("lookup_defs", {"category": "research", "query": "Stone", "limit": 10}, "(B0: stonecutting)")

    # 3. assess_build_site — defaults and research gating
    a1 = tool("assess_build_site", {"near": "colony_center", "size": [7, 7]}, "(default floor => research gate expected)")
    a2 = tool("assess_build_site", {"near": "colony_center", "size": [7, 7],
                                    "wall_material": "WoodLog", "floor_material": "WoodPlankFloor"},
              "(stuff + research-ready floor)")
    tool("assess_build_site", {"near": "colony_center", "size": [7, 7], "wall_material": "WoodLg"},
         "(typo: did-you-mean)")
    tool("assess_build_site", {"near": "colony_center", "size": [7, 7], "wall_material": "Unobtainium"},
         "(not constructible)")
    tool("assess_build_site", {"near": "colony_center", "size": [7, 7], "purpose": "sleep", "floor_material": "Concrete"},
         "(explicit research-locked floor)")
    budget_a1 = assess_selfbudget_check(a1)
    budget_a2 = assess_selfbudget_check(a2)

    # pick a workable rect from the assess output
    rect = None
    for cand in (a2, a1):
        if isinstance(cand, dict):
            cand = body_of(cand)
            r = cand.get("rect")
            if isinstance(r, dict) and all(k in r for k in ("x1", "z1", "x2", "z2")):
                rect = r
                break
            cands = cand.get("candidates") or []
            if cands and isinstance(cands[0], dict):
                r0 = cands[0].get("rect") or cands[0]
                if all(k in r0 for k in ("x1", "z1", "x2", "z2")):
                    rect = r0
                    break
    if rect is None:
        print("FAIL: could not extract a rect from assess_build_site output")
        print(json.dumps(a1, ensure_ascii=False)[:1200])
        return 1
    CX, CZ = rect["x1"], rect["z1"]
    print(f"base site: {json.dumps(rect)}")

    def site(dx, dz, w=7, h=7):
        """A separate site for each group of checks: past blueprints must not
        poison later calls (exactly so in the first run at 19:50 were born
        project_id 2..6 at the same spot)."""
        return {"x1": CX + dx, "z1": CZ + dz, "x2": CX + dx + w - 1, "z2": CZ + dz + h - 1}

    checks = []
    skipped = []

    def check(name, ok, observed):
        checks.append((name, bool(ok)))
        print(f"    {'CHECK PASS' if ok else 'CHECK FAIL'} {name} :: {json.dumps(observed, ensure_ascii=False)[:260]}")

    def skip(name, observed):
        # SKIP is allowed only when the world physically gives no material for the check
        # (e.g. the map has no water at all) and must land in the final line.
        skipped.append(name)
        print(f"    [SKIP] {name} :: {json.dumps(observed, ensure_ascii=False)[:260]}")

    # D11: assess budgets itself — the payload must not reach external truncation,
    # and for every budget key sum returned + dropped == total.
    for tag, bs in (("a1", budget_a1), ("a2", budget_a2)):
        check(f"assess {tag}: self-budget, honest counters",
              bs["ok"], {"payload_chars": bs["payload_chars"], "problems": bs["problems"],
                         "counters": {k: v for k, v in list(bs["counters"].items())[:6]}})

    WOOD = {"walls": {"stuff": "WoodLog"}, "floor": {"material": "WoodPlankFloor"}, "doors": "auto"}

    # 4. site S0: dry-run -> apply -> progress -> repeat order (idempotence)
    s0 = site(0, 0)
    d1 = tool("order_build", dict(site=s0, apply=False, **WOOD), "(S0 plan_only)")
    b = body_of(d1)
    check("plan_only: the world is unchanged (no project_id/plan_id)",
          all(b.get(k) is None for k in ("project_id", "plan_id")), b.get("project_id"))
    check("C1 contract: plan_only answers ok:true", d1.get("ok") is True, {"ok": d1.get("ok"), "status": b.get("status")})

    o1 = tool("order_build", dict(site=s0, apply=True, **WOOD), "(S0 apply=true)")
    b1 = body_of(o1)
    pid = b1.get("project_id")
    placed = (b1.get("walls_placed") or 0) + (b1.get("doors_placed") or 0) + (b1.get("floors_placed") or 0)
    check("apply=true: something was placed", placed > 0, {k: b1.get(k) for k in ("walls_placed", "doors_placed", "floors_placed", "blocked_cells_total")})
    check("C1 contract: a successful partial placement answers ok:true", o1.get("ok") is True, {"ok": o1.get("ok"), "status": b1.get("status")})
    check("C2: cells with wild grass are not counted as blocked", not any(str(x.get("info", "")).startswith("plant:") for x in (b1.get("blocked_cells") or [])),
          {"blocked_total": b1.get("blocked_cells_total"), "sample": [x.get("info") for x in (b1.get("blocked_cells") or [])[:6]]})
    if pid is not None:
        tool("get_project_status", {"project_id": pid}, "(S0 progress)")
        tool("verify_project", {"project_id": pid}, "(S0 verify, not built yet)")

    # live vanilla control: does the vanilla path place a blueprint where order_build
    # refused because of a plant (if yes — the blocking is entirely ours, see OrderBuildTool:580-588)
    grass = next((x for x in (b1.get("blocked_cells") or []) if str(x.get("info", "")).startswith("plant:")), None)
    if grass:
        pb = tool("place_blueprint", {"def_name": "Wall", "x": grass["x"], "z": grass["z"], "stuff_def_name": "WoodLog"},
                  f"(vanilla control: place_blueprint on the cell {grass['info']})")
        check("C2 control: vanilla places a blueprint over a non-blocking plant",
              body_of(pb).get("placed") is True, {"cell": grass, "resp": body_of(pb)})
    else:
        print("    CHECK SKIP C2 control: no cells blocked by a plant")

    o2 = tool("order_build", dict(site=s0, apply=True, **WOOD), "(S0 repeat order at the same place)")
    b2 = body_of(o2)
    check("C3 idempotence: the repeat does not create a second project",
          b2.get("project_id") in (None, pid) or b2.get("status") == "already_planned",
          {"first": pid, "second": b2.get("project_id"), "status": b2.get("status"),
           "walls_placed": b2.get("walls_placed")})

    # 5. validation refusals must happen BEFORE placement (clean sites)
    # C5: research-locked floor. The WORLD research state must not be hardcoded: in the world
    # 2026-11-08 21:05 Stonecutting turned out researched (ClassicStart), and a refusal on Concrete would be
    # a false requirement. We take a pair deliberately far from the starter set (SterileTile ->
    # SterileMaterials), and ASK the tool whether this world locks it.
    st5 = site(18, 0)
    a5 = tool("assess_build_site", {"rect": st5, "wall_material": "WoodLog", "floor_material": "SterileTile"},
              "(C5 prep: research_ready for SterileTile in this world)")
    a5b = body_of(a5)
    fd5 = a5b.get("floor_def") or {}
    if fd5.get("research_ready") is True:
        print("    CHECK SKIP C5: SterileTile research_ready:true (the pair is not locked by this world) ::",
              json.dumps(fd5, ensure_ascii=False))
    else:
        r = tool("order_build", {"site": st5, "walls": {"stuff": "WoodLog"},
                                 "floor": {"material": "SterileTile"}, "doors": "auto", "apply": True},
                 "(C5 research-locked floor)")
        bb = body_of(r)
        check("C5 research-locked floor: refusal without project_id and without placement",
              r.get("ok") is False and bb.get("project_id") is None
              and not any(bb.get(k) for k in ("walls_placed", "doors_placed", "floors_placed"))
              and bool(bb.get("requires_research")) and bool(bb.get("floors_available_now")),
              {"ok": r.get("ok"), "project_id": bb.get("project_id"),
               "requires_research": bb.get("requires_research"),
               "floors_available_now": (bb.get("floors_available_now") or [])[:4],
               "error": r.get("error") or bb.get("error")})

    cases = [
        ("C4 door offset 0 = corner", site(-18, 0), {"doors": [{"wall": "south", "offset": 0}]}, None),
        ("C4 door wall=diagonal", site(0, 18), {"doors": [{"wall": "diagonal", "offset": 2}]}, None),
        ("C4 degenerate 2x2", site(18, 18, 2, 2), {}, None),
    ]
    core_refusals = []
    for name, st_rect, over, _ in cases:
        args = {"site": st_rect, "walls": {"stuff": "WoodLog"}, "floor": "none", "doors": "auto", "apply": True}
        args.update(over)
        r = tool("order_build", args, f"({name})")
        bb = body_of(r)
        core_refusals.append((name, r, bb))
        check(name + ": refusal without project_id and without placement",
              r.get("ok") is False and bb.get("project_id") is None
              and not any(bb.get(k) for k in ("walls_placed", "doors_placed", "floors_placed")),
              {"ok": r.get("ok"), "status": bb.get("status"), "project_id": bb.get("project_id"),
               "error": r.get("error") or bb.get("error")})

    r = tool("order_build", {"site": site(0, -18), "walls": {"stuff": "WoodLog"}, "floor": "none",
                             "doors": [{"wall": "south", "offset": "5"}], "apply": True}, "(offset type)")
    check("offset:\"5\" — honest type error", "must be an integer" in json.dumps(r, ensure_ascii=False), r.get("error") or body_of(r).get("error"))
    r = tool("order_build", {"site": site(0, -18), "walls": {"stuff": "WoodLog"}, "floor": "none",
                             "apply": True, "bogus": 1}, "(RejectExtra)")
    check("RejectExtra works", "unexpected argument" in json.dumps(r, ensure_ascii=False), r.get("error"))
    r = tool("order_build", {"site": {"x1": 0, "z1": 0, "x2": 100, "z2": 100}, "walls": {"stuff": "WoodLog"},
                             "floor": "none", "doors": "auto"}, "(oversize must be refused)")
    check("oversize refusal", "too large" in json.dumps(r, ensure_ascii=False), r.get("error"))

    # 6. two boxes with a shared wall (CLEAN land is needed: the world may give boulders/forest,
    # and then the honest refusal "perimeter is fully blocked" masks the geometry check).
    # A dry run (apply:false) mutates nothing, so the site can be picked with it.
    bx1 = bx2 = None
    bb = {}
    tried = []
    seen_blocked = None
    for dx, dz in [(18, -18), (18, 18), (-9, -18), (9, 18), (27, 0), (-27, 0), (0, 27), (-9, 27)]:
        b1 = site(dx, dz, 5, 5)
        b2 = {"x1": b1["x2"], "z1": b1["z1"], "x2": b1["x2"] + 4, "z2": b1["z2"]}
        r = tool("order_build", {"boxes": [b1, b2], "walls": {"stuff": "WoodLog"},
                                 "floor": {"material": "WoodPlankFloor"}, "doors": "auto", "apply": False},
                 f"(S two boxes shared wall, dry-run @{dx},{dz})")
        bb = body_of(r)
        # The site must be CLEAN: run #14 accepted a dry run with
        # blocked_cells_total=25, because of which half of the plan dropped out and shared_walls
        # became 4 instead of 5 — the geometry check stopped checking geometry.
        # We check the shared wall geometry, not the cleanliness of the whole site. Run #24:
        # all 8 sites had `blocked_cells_total>0` (chunk:ChunkSlate,
        # tree:Plant_TreeTeak), so the picker rejected them all and the check-of-check did
        # nothing (`shared_walls: null`). Yet on the same site the tool
        # honestly counted `shared_walls: 5`. So the requirement "not a single blocked cell"
        # is excessive: it is enough that the shared wall itself (column x=b1.x2) is clean.
        blocked = bb.get("blocked_cells") or []
        on_shared = [c for c in blocked
                     if c.get("x") == b1["x2"] and b1["z1"] <= c.get("z", -99999) <= b1["z2"]]
        tried.append({"off": [dx, dz], "ok": r.get("ok"), "shared_walls": bb.get("shared_walls"),
                      "blocked_total": bb.get("blocked_cells_total"), "blocked_on_shared": len(on_shared),
                      "error": bb.get("error")})
        if r.get("ok") is True and not on_shared and (bb.get("shared_walls") or 0) > 0:
            bx1, bx2, bb = b1, b2, bb
            break
        if "fully blocked" in json.dumps(r, ensure_ascii=False):
            seen_blocked = seen_blocked or (r, bb)
        bb = {"shared_walls": None} if bx1 is None else bb
    check("shared wall is not double-counted", bb.get("shared_walls") == 5,
          {"boxes": [bx1, bx2], "shared_walls": bb.get("shared_walls"),
           "shared_wall_cells": bb.get("shared_wall_cells"),
           "blocked_on_shared": (bb.get("blocked_cells_total") or 0),
           "tried": tried})

    # D4: the core refusal must be provable in the live JSON: blocked_cells + prep_work
    # (+ a hint about placement-blocked cells if such cells are on the perimeter).
    # We look first for the exact defect 'perimeter is fully blocked', but the proof
    # must come from ANY core refusal — otherwise the check is tied to a random world.
    refused = [x for x in core_refusals if (x[2].get("error") or x[1].get("error"))]
    if seen_blocked:
        refused.append(("shared-wall scan", seen_blocked[0], seen_blocked[1]))
    hard = next((x for x in refused if "fully blocked" in json.dumps(x[2], ensure_ascii=False)), None)
    pick = hard or next((x for x in refused
                         if x[2].get("blocked_cells_total") and x[2].get("blocked_cells")), None) \
        or next((x for x in refused if "blocked_cells" in x[2] and "prep_work" in x[2]), None)
    if pick:
        p_name, p_r, p_bb = pick
        bt = p_bb.get("blocked_cells_total") or 0
        keys_ok = "blocked_cells" in p_bb and "prep_work" in p_bb and "prep_work_total" in p_bb
        ev_ok = (bt == 0) or (bool(p_bb.get("blocked_cells"))
                              and any("placement-blocked" in h for h in (p_bb.get("hints") or [])))
        check("D4: the core refusal carries blocked_cells/prep_work"
              + (" (perimeter is fully blocked)" if hard else ""),
              keys_ok and ev_ok and not any(p_bb.get(k) for k in ("project_id", "walls_placed")),
              {"case": p_name, "error": p_r.get("error") or p_bb.get("error"), "blocked_cells_total": bt,
               "blocked_cells": (p_bb.get("blocked_cells") or [])[:2],
               "prep_work": p_bb.get("prep_work"),
               "hints": [h for h in (p_bb.get("hints") or []) if "blocked" in h]})
    else:
        print("    CHECK SKIP D4: no core refusal returned the blocked_cells/prep_work keys")

    # 7. intersection with a stockpile (we pick the site: a zone may not be created on boulders)
    zid = None
    ov_rect = None
    for dx, dz in [(-18, -36), (-18, -27), (-27, -18), (-36, 0), (0, -36), (-18, 36), (36, -18), (-36, -36)]:
        r1 = site(dx, dz)
        z = tool("create_stockpile", {"point_a": {"x": r1["x1"], "z": r1["z1"]},
                                      "point_b": {"x": r1["x2"], "z": r1["z2"]}},
                 f"(zone for overlap test @{dx},{dz})")
        zb = body_of(z)
        if z.get("ok") is True and zb.get("zone_id") is not None:
            zid, ov_rect = zb["zone_id"], r1
            break
    if ov_rect:
        r = tool("order_build", {"site": ov_rect, "walls": {"stuff": "WoodLog"}, "floor": "none",
                                 "doors": "auto", "apply": True}, "(overlaps fresh stockpile)")
        check("zone overlap — refusal", "overlaps zone" in json.dumps(r, ensure_ascii=False),
              r.get("error") or body_of(r).get("error"))
        if zid is not None:
            tool("delete_zone", {"zone_id": zid}, "(cleanup)")
    else:
        print("    CHECK SKIP overlap: could not create a stockpile anywhere (rocks/buildings everywhere)")

    # 8. clear_obstacles designation: we pick the site with a dry run carrying the same flag,
    # a site is required where the plan is valid AND there are overbuilt plants (otherwise there is nothing to designate).
    chosen = None
    for dx, dz in [(-18, 18), (18, -9), (-9, -9), (9, -27), (27, 9), (-27, 9), (0, -27), (27, -27)]:
        rr = tool("order_build", {"site": site(dx, dz), "walls": {"stuff": "WoodLog"}, "floor": "none",
                                  "doors": "auto", "apply": False, "clear_obstacles": True},
                  f"(clear_obstacles probe @{dx},{dz})")
        rb = body_of(rr)
        if rr.get("ok") is True and (rb.get("plants_overbuilt_total") or 0) > 0:
            chosen = site(dx, dz)
            break
    if chosen:
        r = tool("order_build", {"site": chosen, "walls": {"stuff": "WoodLog"}, "floor": "none",
                                 "doors": "auto", "apply": True, "clear_obstacles": True}, "(clear_obstacles)")
        bb = body_of(r)
        od = bb.get("obstacles_designated") or {}
        check("clear_obstacles designation", (od.get("plants", 0) + od.get("rock", 0) + od.get("buildings", 0)) > 0,
              {"obstacles_designated": od, "plants_overbuilt_total": bb.get("plants_overbuilt_total"),
               "blocked_total": bb.get("blocked_cells_total")})
    else:
        print("    CHECK SKIP clear_obstacles: no valid site with overbuilt plants")

    # 9. LIVE REPRO of the reachability area defect (B2b) + D5 (walking != placement).
    far = tool("create_stockpile", {"point_a": {"x": CX + 45, "z": CZ + 6}, "point_b": {"x": CX + 50, "z": CZ + 11}},
               "(far stockpile, outside the +-12 cut)")
    fb = body_of(far)
    farid = fb.get("zone_id")
    r = tool("order_build", {"site": site(9, 9), "walls": {"stuff": "WoodLog"}, "floor": "none",
                             "doors": "auto", "apply": True}, "(site 9 cells from colonists, far stockpile 45 away)")
    bb = body_of(r)
    un = bb.get("unreachable_after_build") or []
    check("B2b: the far stockpile (45 cells) is not attributed to our order",
          not un, {"unreachable_after_build": un[:4], "error": r.get("error"), "status": bb.get("status")})
    if farid is not None and fb.get("skipped_incompatible") == 0 and (fb.get("area") or 0) > 0:
        aur = bb.get("already_unreachable") or []
        offenders = []
        for s in aur:
            m = re.search(r"stockpile\s*\(\s*(-?\d+)\s*,\s*(-?\d+)\s*\)", str(s))
            if m and CX + 45 <= int(m.group(1)) <= CX + 50 and CZ + 6 <= int(m.group(2)) <= CZ + 11:
                offenders.append(s)
        check("D5: a fresh stockpile (0 incompatible cells) cannot be 'already unreachable'",
              not offenders, {"already_unreachable": aur[:6], "already_unreachable_total": bb.get("already_unreachable_total"),
                              "targets_considered": bb.get("targets_considered"), "offenders": offenders[:4]})
    else:
        print("    CHECK SKIP D5: the stockpile was not created clean ::", json.dumps({k: fb.get(k) for k in ("error", "skipped_incompatible", "area")}, ensure_ascii=False)[:160])
    if farid is not None:
        tool("delete_zone", {"zone_id": farid}, "(cleanup)")

    # 10. D3: the floor is NOT requested => the algorithm picks one and MUST say which.
    # Contract: ok:true, the floor_def key is present; if 0 floors were placed (no research-ready
    # variant or no materials) — an honest line in hints/note about the floor.
    r = tool("order_build", {"site": site(9, -9), "walls": {"stuff": "WoodLog"}, "doors": "auto",
                             "apply": True}, "(auto floor: the floor field was not passed)")
    bb = body_of(r)
    honest_floor = any("floor" in str(h).lower() for h in (bb.get("hints") or [])) or "floor" in str(bb.get("note", "")).lower()
    check("D3 auto-floor: the floor was picked by the algorithm and echoed back",
          r.get("ok") is True and "floor_def" in bb
          and (bb.get("floor_def") or (bb.get("floors_placed") or 0) == 0 and honest_floor),
          {"ok": r.get("ok"), "floor_def": bb.get("floor_def"), "floors_placed": bb.get("floors_placed"),
           "hints": bb.get("hints"), "note": str(bb.get("note", ""))[:120]})

    # 11. D2: get_research_status must budget itself honestly (without silent truncation).
    # We do NOT pin record numbers: the research state and label lengths are world-dependent.
    rs = tool("get_research_status", {}, "(D2: counters on research lists)")
    rb = body_of(rs)
    inv = []
    for key in ("available", "finished"):
        got, total, dropped = rb.get(f"{key}_returned"), rb.get(f"{key}_total"), rb.get(f"{key}_dropped")
        inv.append({"key": key, "returned": got, "total": total, "dropped": dropped,
                    "listed": len(rb.get(key) or [])})
    arith = all(i["returned"] is not None and i["total"] is not None and i["dropped"] is not None
                and i["returned"] + i["dropped"] == i["total"] and i["returned"] == i["listed"] for i in inv)
    notes_ok = all((i["dropped"] > 0) == bool(rb.get("note") and "not listed" in str(rb.get("note"))) or i["dropped"] == 0
                   for i in inv)
    check("D2 research: honest counters (returned+dropped==total, listed==returned)", arith, inv)
    check("D2 research: finished comes from IsFinished and is not silently truncated",
          rb.get("finished_total") is not None and notes_ok,
          {"finished_total": rb.get("finished_total"), "finished_dropped": rb.get("finished_dropped"),
           "note": str(rb.get("note", ""))[:150]})

    # 11b. E2E: the algorithm places the blueprint, but the COLONISTS build it. This is the main live meaning
    #      of the order: order_build does not build instantly, it plans/places, and then
    #      vanilla jobs (haul stuff + build) must bring the box to real walls.
    #      Requires cheats (spawn_thing/set_speed): without them the block prints an explicit SKIP line,
    #      not a green check.
    e_probe = tool("set_speed", {"speed": 1}, "(E0: are the cheat tools available for E2E)")
    e_cheats = e_probe is not None and "Unknown tool" not in json.dumps(e_probe, ensure_ascii=False)
    if not e_cheats:
        print("\n=== E2E (colonist finishing) SKIPPED: enableCheats=false, no way to provide material")
    else:
        # the site is taken by a dry run: a clean status=planned without blocked_cells is needed,
        # otherwise the box physically cannot be finished and the check would be wrong
        e_site, e_dry = None, None
        # We take the site close to the colony, without plants under the plan and on land
        # (assess verdict). Plants and water are grounds for false conclusions: in #12
        # the colonists built not a single blueprint in 300s (unanalyzed, D10), and in #13
        # the site turned out 25/25 water, where order_build promised plan_only (D9a).
        # In run #15 none of the 8 points turned out clean (rock/boulders/roof),
        # and the suite silently lost 8 checks -> the points were expanded, refusal reasons are printed,
        # and the very fact of the site's absence became a separate check E0.
        rejected = []
        accepted = []
        for off in ((-12, 0), (12, 0), (0, -12), (0, 12), (-20, 0), (20, 0), (0, -20), (0, 20),
                    (-24, -24), (24, 24), (-24, 24), (24, -24), (-40, 0), (0, 40)):
            cand = site(off[0], off[1], 5, 5)
            dry = tool("order_build", dict(site=cand, apply=False, walls={"stuff": "WoodLog"},
                                           floor="none", doors="auto"),
                       f"(E: dry-run of the site {off})")
            db = body_of(dry)
            # dry passes answer status="plan_only" (not "planned" — that is the apply=true answer),
            # the cell plan is visible in cost_positions, not in walls_placed (there it is always 0)
            wall_cells = sum((p.get("cells") or 0) for p in (db.get("cost_positions") or [])
                             if p.get("role") == "wall")
            # Second line — assess: it sees the terrain (run #13: the site
            # (118,153)-(122,157) was 25/25 water, assess answered verdict
            # "not_suitable" + reasons ["water: 25 cells"], while order_build in dry-run
            # gave plan_only with blocked_cells_total:0 and then rejected all 16 cells).
            ab = body_of(tool("assess_build_site", {"rect": cand, "wall_material": "WoodLog"},
                              f"(E: assessment of the site {off} before picking)"))
            terrain = ab.get("terrain") or {}
            plants = int(db.get("plants_overbuilt_total") or len(db.get("plants_overbuilt") or []))
            why = []
            if not (ab.get("verdict") in ("ok", "ok_with_prep") and not (ab.get("reasons") or [])
                    and (terrain.get("water") or 0) == 0):
                why.append("assess:" + str(ab.get("verdict")) + " " + str(ab.get("reasons") or ""))
            if db.get("ok") is not True or db.get("status") != "plan_only":
                why.append("dry:" + str(db.get("status")))
            if (db.get("blocked_cells_total") or 0) != 0:
                why.append("blocked:" + str(db.get("blocked_cells_total")))
            if wall_cells <= 0:
                why.append("wall_cells:" + str(wall_cells))
            if why:
                rejected.append({"off": list(off), "why": why, "plants": plants})
            else:
                accepted.append({"off": list(off), "rect": cand, "dry": db, "plants": plants})
        # Plants under the plan do NOT block placement (run #11: 1 plant -> the box
        # was finished; in a devquick world grass/bushes on 11-12 cells out of 25 is normal).
        # Therefore the site is chosen from all suitable ones by the minimum number of plants.
        # Run #16 showed that a hard plants==0 makes E2E impossible: 14 points,
        # all rejected, and the asynchronous building was not checked at all.
        accepted.sort(key=lambda c: c["plants"])
        if accepted:
            e_site, e_dry = accepted[0]["rect"], accepted[0]["dry"]
            print("=== E2E candidates:", json.dumps(
                [{"off": c["off"], "plants": c["plants"]} for c in accepted], ensure_ascii=False))
        check("E0: a site for E2E was found (otherwise the asynchronous building is not checked)",
              e_site is not None,
              {"tried_and_rejected": rejected[:8], "accepted":
                   [{"off": c["off"], "plants": c["plants"]} for c in accepted]})
        if e_site is None:
            print("=== E2E SKIPPED: no 5x5 site is suitable "
                  "(plan_only, blocked_cells_total=0, no water) — see the reasons table above")
        else:
            print(f"=== E2E site: {json.dumps(e_site)}")
            e_stock = {"x1": e_site["x2"] + 3, "z1": e_site["z1"],
                       "x2": e_site["x2"] + 6, "z2": e_site["z1"] + 3}
            zs = tool("create_stockpile",
                      {"point_a": {"x": e_stock["x1"], "z": e_stock["z1"]},
                       "point_b": {"x": e_stock["x2"], "z": e_stock["z2"]}, "priority": 1},
                      "(E: stockpile for material near the site)")
            zsb = body_of(zs)
            e_cx = (e_stock["x1"] + e_stock["x2"]) // 2
            e_cz = (e_stock["z1"] + e_stock["z2"]) // 2
            # The WoodLog stack is limited to 75 (spawn_thing honestly answers spawned:75 out of 400),
            # so we provide the material with several calls.
            # D6 (iteration 38): material availability is counted as vanilla — over the whole map,
            # and in_storage/on_ground is a separate breakdown. At the same time A/B: does the predicate
            # of storage distinguish our freshly created stockpile the same way as the colony stockpile.
            def e_mats(tag):
                b = body_of(tool("assess_build_site", {"rect": e_site, "wall_material": "WoodLog"}, tag))
                return (b.get("materials_available") or {}, b.get("materials_in_storage") or {},
                        b.get("materials_on_ground") or {}, b)

            spawned = 0
            sp = tool("spawn_thing", {"def": "WoodLog", "count": 75,
                                      "point": {"x": e_cx, "z": e_cz}}, "(E: one stack into OUR fresh stockpile)")
            spawned += body_of(sp).get("spawned") or 0
            time.sleep(2)
            av1, st1, gr1, _ = e_mats("(E: snapshot A — material in our stockpile)")
            # D7 removed the pseudo-key "stuff": we sum over all def keys.
            def total(d):
                return sum((v or 0) for v in (d or {}).values())
            fresh_in = total(st1)

            zlist = body_of(tool("get_zones", {}, "(E: zones for the storage A/B)"))
            vanilla = next((z for z in (zlist.get("zones") or [])
                            if z.get("kind") == "stockpile" and z.get("zone_id") != zsb.get("zone_id")), None)
            van_in = None
            if vanilla:
                vx = (vanilla["min_x"] + vanilla["max_x"]) // 2
                vz = (vanilla["min_z"] + vanilla["max_z"]) // 2
                sp = tool("spawn_thing", {"def": "WoodLog", "count": 75,
                                          "point": {"x": vx, "z": vz}}, "(E: stack into the colony vanilla stockpile)")
                spawned += body_of(sp).get("spawned") or 0
                time.sleep(2)
                av2, st2, gr2, _ = e_mats("(E: snapshot B — the vanilla stockpile was added)")
                van_in = total(st2) - fresh_in
            else:
                print("=== E6 A/B: no vanilla stockpile found in this world, only ours is compared")
            for n in range(2):
                sp = tool("spawn_thing", {"def": "WoodLog", "count": 75,
                                          "point": {"x": e_cx, "z": e_cz}}, f"(E: material into the stockpile #{n+2})")
                spawned += body_of(sp).get("spawned") or 0
            time.sleep(3)
            # Control: how does the vanilla cut (get_zone_analysis) look at the same stockpile.
            # If items/needs_hauling in the zone cells are visible, but materials_in_storage=0 —
            # it means the IsInAnyStorage predicate is blind to zones, not that the stockpile was not created.
            za = {}
            if zsb.get("zone_id") is not None:
                za = body_of(tool("get_zone_analysis", {"zone_id": zsb.get("zone_id")},
                                  "(E: control — the vanilla view of our stockpile)"))
            za_items = za.get("items_total") if za else None
            za_needs = za.get("needs_hauling_total") if za else None
            za_cover = za.get("cells_covered_by_stockpile") if za else None
            ma, stor, ground, eab = e_mats("(E: final snapshot — availability and breakdown)")
            defs = eab.get("deficit") or []
            # The check rail: walls and a door were ordered in the E block; the floor is requested "none",
            # but assess also evaluates the autofloor (Concrete -> Steel) and honestly puts it
            # into the deficit. This is not a material accounting failure, so a role cut.
            core_defs = [p for p in defs if str(p.get("role")) in ("wall", "door")]
            other_defs = [p for p in defs if str(p.get("role")) not in ("wall", "door")]
            check("E1: material counted as vanilla (over the map), no deficit for the box",
                  any((v or 0) > 0 for v in (ma or {}).values())
                  and not any((p.get("missing") or 0) > 0 for p in core_defs),
                  {"materials_available": ma, "materials_in_storage": stor,
                   "materials_on_ground": ground, "spawned_woodlog": spawned,
                   "deficit_ordered_roles": core_defs[:3], "deficit_other_roles": other_defs[:2],
                   "wall_def": eab.get("wall_def"),
                   "payload_chars": len(json.dumps(eab, ensure_ascii=False))})
            # D7: assess must name the REAL stuff-def of the wall. Before the fix
            # GetMatchingStuffDefs filtered candidates by ThingDef.stuffCategories
            # (for material things it is empty, the categories lie in stuffProps.categories),
            # so the options list was empty and assess answered have:0 +
            # "no stuff options available on map", while order_build at the same moment
            # saw 225 logs.
            wall_rows = [px for px in (eab.get("cost_positions") or []) if px.get("role") == "wall"]
            check("E1b (D7): assess names the real stuff-def of the wall, not the pseudo-key stuff with a zero",
                  bool(wall_rows)
                  and all(px.get("item_def_name") not in (None, "", "stuff") for px in wall_rows)
                  and any((px.get("have") or 0) > 0 for px in wall_rows),
                  {"wall_rows": wall_rows, "materials_available": ma,
                   "walls_available_now": eab.get("walls_available_now")})
            check("E6a: the in_storage + on_ground == available invariant per def",
                  bool(ma) and all(((stor.get(k) or 0) + (ground.get(k) or 0) == (ma.get(k) or 0))
                                   for k in ma),
                  {"available": ma, "in_storage": stor, "on_ground": ground})
            print("=== E6 storage A/B:", json.dumps({
                "our_zone_id": zsb.get("zone_id"), "our_zone_rect": e_stock,
                "fresh_zone_in_storage": fresh_in,
                "vanilla_zone": vanilla and {k: vanilla.get(k) for k in
                                             ("zone_id", "kind", "min_x", "min_z", "max_x", "max_z")},
                "vanilla_zone_in_storage_delta": van_in,
                "zone_analysis_items_total": za_items, "zone_analysis_needs_hauling_total": za_needs,
                "zone_analysis_cells_covered_by_stockpile": za_cover}, ensure_ascii=False))
            check("E6b: the storage predicate distinguishes at least one real stockpile zone",
                  fresh_in > 0 or (van_in or 0) > 0,
                  {"fresh_zone_in_storage": fresh_in, "vanilla_delta": van_in,
                   "zone_analysis_items_total": za_items, "zone_analysis_needs_hauling_total": za_needs,
                   "zone_analysis_cells_covered_by_stockpile": za_cover,
                   "razgranica": "if zone_analysis sees things in the zone cells (or needs_hauling>0), "
                                 "but materials_in_storage=0 -> the IsInAnyStorage predicate is blind to zones; "
                                 "if zone_analysis is also empty -> the zone is really not registered"})

            ec_x = (e_site["x1"] + e_site["x2"]) // 2
            ec_z = (e_site["z1"] + e_site["z2"]) // 2

            def rect_scan(center_x, center_z, radius, rect, tag, tool_name="scan_area"):
                """Grid symbol counting ONLY inside the site rectangle. Run #18
                showed why the overall count over 13x13 is wrong: inside (121,123)-(125,127)
                there were {'#': 13, 'B': 3, '.': 9} (our box 13 of 16), while over the whole grid
                'B' was 22 and '#' 21 — other people's buildings nearby got in there."""
                scb = body_of(tool(tool_name, {"center": {"x": center_x, "z": center_z},
                                               "radius": radius}, tag))
                grid = scb.get("grid") or []
                counts, water = {}, 0
                # ScanAreaTool.cs:81 — the grid rows go z DESCENDING (the first row =
                # center_z + radius). Run #20 caught me on the reversed mapping:
                # the water was in the grid, but the coordinate came out mirrored, assess on it
                # answered water:0 and F0 fell on a suite bug, not on the product.
                counts, water = {}, 0
                for ri, row in enumerate(grid):
                    z = center_z + radius - ri
                    for ci, ch in enumerate(row):
                        x = center_x - radius + ci
                        if rect["x1"] <= x <= rect["x2"] and rect["z1"] <= z <= rect["z2"]:
                            counts[ch] = counts.get(ch, 0) + 1
                            if ch == "~":
                                water += 1
                blob = "\n".join(grid) if isinstance(grid, list) else str(grid)
                return {"B": counts.get("B", 0), "hash": counts.get("#", 0), "water": water,
                        "in_rect": counts, "whole_grid": {"B": blob.count("B"),
                                                          "hash": blob.count("#"),
                                                          "water": blob.count("~")}}

            def e_scan(tag):
                return rect_scan(ec_x, ec_z, 6, e_site, f"(E: {tag})")

            def e_status():
                st = tool("get_project_status", {"project_id": e_pid}, "(E: project status)")
                b = body_of(st)
                return {"derived_stage": b.get("derived_stage"), "perimeter_built": b.get("perimeter_built"),
                        "in_progress": b.get("in_progress"),
                        "perimeter_holes": len(b.get("perimeter_holes") or [])}

            e0 = tool("order_build", dict(site=e_site, walls={"stuff": "WoodLog"}, floor="none",
                                          doors="auto", apply=True), "(E: order to build the 5x5 box)")
            e0b = body_of(e0)
            e_pid = e0b.get("project_id")
            before = e_scan("before building")
            check("E2: the order placed the blueprint and named the project",
                  e_pid is not None and ((e0b.get("walls_placed") or 0) + (e0b.get("doors_placed") or 0)) > 0,
                  {"project_id": e_pid, "status": e0b.get("status"), "scan_before": before})

            # We lay the second batch of material right at the blueprints: this speeds up the building and
            # simultaneously the D8 control (D8 was closed in iteration 39: vanilla sees our stockpile,
            # `fresh_zone_in_storage 75`), but now it is just a pace control.
            site_drop = []
            for k in range(2):
                px, pz = e_site["x1"] + k, e_site["z2"] + 1
                sp = tool("spawn_thing", {"def": "WoodLog", "count": 75,
                                          "point": {"x": px, "z": pz}},
                          f"(E: material at the blueprints #{k+1}, D8 experiment)")
                site_drop.append({"point": {"x": px, "z": pz},
                                  "spawned": body_of(sp).get("spawned")})
            built = None
            timeline = []
            if e_pid is not None:
                pw = body_of(tool("get_pawns", {"kind": "colonists", "details": "full"},
                                  "(E: who must build — colonists snapshot, D10)"))
                recs = pw.get("pawns") or []
                print("=== E2E colonists:", json.dumps(recs[:2], ensure_ascii=False)[:700])
                tool("set_speed", {"speed": 3}, "(E: ultrafast, the colonists must build)")
                # Live pace: #14 — 11 of 16 in 300s; #17 — finished within the 600s window;
                # #18 — 13 of 16 in 600s without a single error. The window was raised to 900s,
                # once per ~60s the B/# curve inside the site is taken; three identical
                # readings in a row (180s without movement) = idle, check E4a.
                t_end = time.time() + 900
                poll_i = 0
                stall = None
                curve = []
                tail = []
                while time.time() < t_end:
                    time.sleep(10)
                    poll_i += 1
                    snap = e_status()
                    if poll_i % 6 == 0:
                        snap["scan"] = e_scan(f"(E: building curve, probe {poll_i})")
                        curve.append(snap["scan"]["B"])
                        # Run #20: the B curve = [16, 3, 1, 1, 1] — 15 of 16 built,
                        # ONE corner (137,148) stuck, and my own stall detector cut
                        # the window, after which E4 honestly failed. We distinguish: >=2 blueprints without
                        # movement for 180s = stall; 1 blueprint = a tail, we keep waiting.
                        if len(curve) >= 3 and curve[-1] == curve[-2] == curve[-3] and curve[-1] >= 2:
                            stall = {"unchanged_blueprints": curve[-1],
                                     "window_seconds": 180, "curve": curve}
                        elif len(curve) >= 3 and curve[-1] == curve[-2] == curve[-3] == 1:
                            tail.append({"curve": list(curve), "seconds_without_move": 180})
                    timeline.append({"t": int(time.time() % 100000), **snap})
                    if snap["perimeter_built"]:
                        built = snap
                        break
                    if stall:
                        break
                after = e_scan("after building")
                tool("set_speed", {"speed": 1}, "(E: speed back)")
                check("E3: the building started — there are fewer blueprints (the colonists work)",
                      after["B"] < before["B"], {"scan_before": before, "scan_after": after})
                check("E4: the colonists finished the box (perimeter_built=true, stage=Built)",
                      bool(built) and built["perimeter_built"] and str(built["derived_stage"]) == "Built",
                      {"final": built if built else (timeline[-1] if timeline else None),
                       "scan_after": after, "built_cells_in_rect": after["hash"],
                       "timeline_tail": timeline[-3:]})
                check("E4a: the building did not stall (no 180s without movement with >=2 blueprints)",
                      stall is None, {"curve_B_in_rect": curve, "stall": stall,
                                      "tail_single_blueprint_waits": tail,
                                      "built_in_rect": after["hash"]})
                check("E5: after finishing no blueprints are left on the site",
                      bool(built) and after["B"] == 0,
                      {"scan_after": {k: after[k] for k in ("B", "hash", "in_rect")}})
                print("=== E2E timeline:", json.dumps(timeline[-6:], ensure_ascii=False))
                print("=== D8 material at the blueprints:", json.dumps(site_drop, ensure_ascii=False))
                if not built:
                    print("=== D8 conclusion: with material both in the stockpile and at the blueprints (see the line above) "
                          "the colonists did not finish the box -> the defect is not only in the stockpile")

    # 11b. D9a: the order must refuse on terrain that the assessment already named unsuitable.
    # Live repro of run #13: the rectangle (118,153)-(122,157) — 25/25 water
    # (assess: verdict "not_suitable", reasons ["water: 25 cells"], scan_area: the whole grid "~"),
    # while order_build in dry-run answered ok:true/status "plan_only" and only on apply:true
    # it showed 16x {"reason":"cannot_place","info":"placement_rejected"}.
    # Water is searched by the scan_area grid, not by enumerating sites: in run #18 none of
    # the 14 5x5 points hit water (`CHECK FAIL F0 :: {"water": null}`), although water on
    # the map could have been there — enumerating sites does not prove it. scan_area radius 16 gives
    # a 33x33 grid, the symbol `~` = water (ScanAreaTool.cs:139), the coordinate is restored
    # from the index. If there is no water even in the wide survey_terrain (radius 40) — it is a SKIP, not a FAIL.
    def grid_of(center_x, center_z, radius, tag):
        b = body_of(tool("scan_area", {"center": {"x": center_x, "z": center_z},
                                       "radius": radius}, tag))
        return b.get("grid") or []

    anchors = ((-12, 0), (12, 0), (0, -12), (0, 12), (-20, 0), (20, 0), (0, -20), (0, 20),
               (-24, -24), (24, 24), (-24, 24), (24, -24), (-40, 0), (0, 40))
    water = None
    scanned = []
    for off in anchors:
        cx, cz = CX + off[0], CZ + off[1]
        grid = grid_of(cx, cz, 16, f"(F: water search around {off})")
        hits = 0
        first = None
        for ri, row in enumerate(grid):
            for ci, ch in enumerate(row):
                if ch == "~":
                    hits += 1
                    if first is None:
                        first = (cx - 16 + ci, cz + 16 - ri)
        scanned.append({"off": list(off), "water_cells": hits})
        if first:
            wx, wz = first
            rect = {"x1": wx - 2, "z1": wz - 2, "x2": wx + 2, "z2": wz + 2}
            ab = body_of(tool("assess_build_site", {"rect": rect, "wall_material": "WoodLog"},
                              "(F: assessment of the water site)"))
            terr = ab.get("terrain") or {}
            water = {"rect": rect, "water_cells_in_scan": hits, "first_water_cell": [wx, wz],
                     "assess_verdict": ab.get("verdict"), "assess_terrain": terr,
                     "assess_reasons": ab.get("reasons") or []}
            break
    if water is None:
        # Run #21: the SKIP looked like "no water", but the evidence was fictitious —
        # survey_terrain expects {x, z, radius, detail}, but I passed {"center": {...}},
        # and the tool answered `unexpected argument(s): center`. Now the call follows the schema,
        # and "no water" is confirmed by the `water.count` number, not by the absence of the key.
        surveys = []
        best = None
        for off in anchors:
            sv = body_of(tool("survey_terrain", {"x": CX + off[0], "z": CZ + off[1],
                                                 "radius": 40},
                              f"(F: is there water around {off})"))
            wsum = sv.get("water") or {}
            surveys.append({"off": list(off), "water": wsum})
            if (wsum.get("count") or 0) > 0 and best is None:
                best = (off, wsum)
            if best is not None:
                break
        if best is None:
            skip("F0: the world has no water within radius 40 from the base (D9a on water is not checked)",
                 {"scanned_anchors": scanned, "surveys": surveys})
        else:
            # Water is in the ring 16..40 — we search for it with scans by directions.
            (boff, bw) = best
            for d in (12, 24, 32):
                if water:
                    break
                for ddx, ddz in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1)):
                    ax, az = CX + boff[0] + ddx * d, CZ + boff[1] + ddz * d
                    grid = grid_of(ax, az, 16, f"(F: water search refinement d={d} dir={ddx},{ddz})")
                    first = None
                    for ri, row in enumerate(grid):
                        for ci, ch in enumerate(row):
                            if ch == "~":
                                first = (ax - 16 + ci, az + 16 - ri)
                                break
                        if first:
                            break
                    if first:
                        wx, wz = first
                        rect = {"x1": wx - 2, "z1": wz - 2, "x2": wx + 2, "z2": wz + 2}
                        ab = body_of(tool("assess_build_site",
                                          {"rect": rect, "wall_material": "WoodLog"},
                                          "(F: assessment of the water site)"))
                        water = {"rect": rect, "water_cells_in_scan": 1,
                                 "first_water_cell": [wx, wz],
                                 "assess_verdict": ab.get("verdict"),
                                 "assess_terrain": ab.get("terrain") or {},
                                 "assess_reasons": ab.get("reasons") or [],
                                 "survey_hint": {"off": list(boff), "water": bw}}
                        break
            if water is None:
                check("F0: water found by survey_terrain but not found by scans (a suite hole)",
                      False, {"survey_hint": {"off": list(boff), "water": bw},
                              "scanned_anchors": scanned})
    if water:
        check("F0: the water site was found and the assessment rejects it",
              water["assess_verdict"] == "not_suitable" and (water["assess_terrain"].get("water") or 0) > 0,
              {k: water.get(k) for k in ("rect", "water_cells_in_scan", "first_water_cell",
                                        "assess_verdict", "assess_terrain", "assess_reasons")})
    # Fallback to rock. Run #23: there is no water around the base at all — `survey_terrain` at 14
    # points gave `water {"count": 0, "distance_to_nearest": null}`, while `rock: 599`.
    # So the terrain refusal in such a world is checked on rock, we do not live on SKIP.
    rock = None
    if not water:
        for off in anchors:
            cand = site(off[0], off[1], 5, 5)
            ab = body_of(tool("assess_build_site", {"rect": cand, "wall_material": "WoodLog"},
                              f"(F: rock site search {off})"))
            rs = [str(r) for r in (ab.get("reasons") or [])]
            if ab.get("verdict") == "not_suitable" and any(r.startswith("rock:") for r in rs):
                rock = {"rect": cand, "reasons": rs, "terrain": ab.get("terrain") or {}}
                break

    bad, bad_kind = None, None
    if water:
        if water.get("assess_verdict") == "not_suitable":
            bad = {"rect": water["rect"], "reasons": water.get("assess_reasons") or [],
                   "terrain": water.get("assess_terrain") or {}}
            bad_kind = "water"
        else:
            skip("F1: dry order on water", {"reason": "the assessment did not reject the site, nothing to check"})
            skip("F2: apply=true on water", {"reason": "the assessment did not reject the site, nothing to check"})
    elif rock:
        check("F0: the rock site was found and the assessment rejects it",
              (rock["terrain"].get("rock") or 0) > 0,
              {"rect": rock["rect"], "reasons": rock["reasons"], "terrain": rock["terrain"]})
        bad, bad_kind = rock, "rock"
    else:
        skip("F0/F1/F2: the world has neither water nor a 5x5 rock spot (D9a is not checked)", {})

    if bad:
        rect = bad["rect"]
        cx, cz = (rect["x1"] + rect["x2"]) // 2, (rect["z1"] + rect["z2"]) // 2

        def f_scan(tag):
            fb = body_of(tool("scan_area", {"center": {"x": cx, "z": cz}, "radius": 6}, f"(F: {tag})"))
            grid = fb.get("grid") or []
            counts = {}
            for ri, row in enumerate(grid):
                z = cz + 6 - ri
                for ci, ch in enumerate(row):
                    x = cx - 6 + ci
                    if rect["x1"] <= x <= rect["x2"] and rect["z1"] <= z <= rect["z2"]:
                        counts[ch] = counts.get(ch, 0) + 1
            return {"B": counts.get("B", 0), "hash": counts.get("#", 0),
                    "water": counts.get("~", 0), "in_rect": counts}

        def f_order(apply_flag, tag):
            return body_of(tool("order_build", dict(site=rect, apply=apply_flag,
                                                    walls={"stuff": "WoodLog"}, floor="none",
                                                    doors="auto"), tag))

        scan_before = f_scan("scan before the order")
        dry = f_order(False, f"(F: order on {bad_kind}, apply=false)")
        check(f"F1: the dry order on {bad_kind} refuses instead of promising plan_only",
              dry.get("ok") is False and dry.get("status") == "terrain_unsuitable"
              and any(bad_kind in str(r) for r in (dry.get("reasons") or []))
              and (dry.get("terrain") or {}).get(bad_kind, 0) > 0
              and "project_id" not in dry and "walls_placed" not in dry,
              {"site": rect, "assess_reasons": bad["reasons"],
               "dry": {k: dry.get(k) for k in ("ok", "status", "reasons", "terrain", "error")},
               "scan_before": scan_before})
        wet = f_order(True, f"(F: order on {bad_kind}, apply=true)")
        scan_after = f_scan("scan after the order")
        check(f"F2: apply=true on {bad_kind} also refuses and leaves no blueprints",
              wet.get("ok") is False and wet.get("status") == "terrain_unsuitable"
              and scan_after["B"] == scan_before["B"]
              and "project_id" not in wet and "walls_placed" not in wet,
              {"wet": {k: wet.get(k) for k in ("ok", "status", "error", "hint")},
               "scan_before": scan_before, "scan_after": scan_after})

    bad_assess = [(n[:40], b["problems"]) for n, b in ASSESS_BUDGET if not b["ok"]]
    worst = max(((b["payload_chars"], n[:40]) for n, b in ASSESS_BUDGET), default=(0, ""))
    counters_seen = sum(1 for _, b in ASSESS_BUDGET if b["counters"])
    # The tool self-budgeting ceiling is 5200 on `data`; the ok/data envelope adds ~20.
    # On the build without D11 the live payload was 5814 chars and there were no counters at all (run #25).
    check("D11: all assess_build_site answers budgeted themselves (without external truncation)",
          len(ASSESS_BUDGET) > 0 and not bad_assess
          and worst[0] <= 5400 and counters_seen > 0,
          {"assess_calls": len(ASSESS_BUDGET), "worst_payload_chars": worst[0],
           "worst_call": worst[1], "calls_with_counters": counters_seen,
           "problems": bad_assess[:3]})

    print("\n=== checks: %d/%d (SKIP=%d)" % (sum(1 for _, ok in checks if ok), len(checks),
                                             len(skipped)))
    for name, ok in checks:
        if not ok:
            print("  FAILED:", name)
    for name in skipped:
        print("  SKIPPED:", name)

    # 12. chat probe (optional): does the model route to order_build from the schema alone?
    if a.chat:
        t0 = time.time()
        st, env = http("POST", "/api/v1/chat",
                       {"message": "Build a house 6 by 5 with a door on the south side 3 cells from the corner. "
                                   "Walls of wood, wooden floor. One call — and tell me the project id."},
                       timeout=300)
        print(f"chat http={st} in {time.time()-t0:.0f}s reply={json.dumps((env.get('data') or {}).get('reply'), ensure_ascii=False)[:400]}")
        st, env = http("GET", "/api/v1/chat/history?limit=40", timeout=20)
        for e in (env.get("data") or {}).get("messages", []):
            if e.get("role") == "assistant" and e.get("tool_calls"):
                print(f"    tool_calls: {json.dumps(e['tool_calls'], ensure_ascii=False)[:500]}")

    # 13. Player.log red-text gate on the window we just ran
    print("\n=== Player.log since offset", log_offset)
    if os.path.exists(PLAYER_LOG):
        with open(PLAYER_LOG, encoding="utf-8", errors="replace") as f:
            f.seek(log_offset)
            tail = f.read()
        pats = [(r"Exception|\[Error\]|ERROR:", r"RimAssistant"),
                (r"MakeThing error", None),
                (r"Cannot get AdjustedCostList", None),
                (r"^Exception$", None)]
        for line in tail.splitlines():
            if "MakeThing error" in line or "Cannot get AdjustedCostList" in line:
                print("RED:", line[:200])
            elif re.search(r"Exception|\[Error\]|ERROR:", line) and "RimAssistant" in line:
                print("RED:", line[:200])
        exc = sum(1 for l in tail.splitlines() if l.startswith("Exception"))
        nre = sum(1 for l in tail.splitlines() if "NullReferenceException" in l)
        print(f"lines={len(tail.splitlines())} Exception_lines={exc} NRE={nre}")
    print("evidence:", EVIDENCE)
    return 0


if __name__ == "__main__":
    sys.exit(main())
