#!/usr/bin/env python3
"""RimAssistant live conveyor — smoke suite (stdlib only).

Runs against a live RimWorld with the RimAssistant mod enabled
(HTTP API on http://localhost:8766). The mod must already be enabled in
ModsConfig.xml by the author — this suite NEVER touches game config files.

Steps:
  1. Wait for GET /api/v1/health (thinking_level, llm_timeout_seconds=300).
  1b. /logs must report coverage: data.capacity + data.total_logged (baseline for step 34).
  2. Ensure colony loaded (game_loaded=true, dev/start_colony if needed).
  3. GET /api/v1/tools surface parity vs mirrored catalog (set comparison, honors
     enable_cheats and agent_knowledge_enabled gates).
  4. Dynamic cheats: exec_tool gated by enable_cheats without restart.
  5. Preflight: llama.cpp serves a model.
  6. chop_wood designate area and read-back (skipped_already>0).
  7. Stop: POST /chat/stop cancels running agent (reply "Cancelled.", busy=false).
  8. Dev endpoints: restart_server moves port live (8766->8767->8766) and dev/open_chat opens window.
  9. Stockpile create/update/delete read-back.
 10. Colony control: set_work_priority, order_pawn goto, and set_research_target read-backs.
 11. Tool surface guard: forbidden tools and extra args rejected.
 12. Cheat mode: exec_tool spawn_thing works + cheat:true in /logs.
 13. Pawn inspection: get_pawns kinds, get_pawn_details compact, get_social_state.
 14. lookup_defs categories + did_you_mean on broken def.
 15. Overview signals: threats, farm, weather, clock, scan_ore, needs, alerts diff.
 16. Chat overview triage: pulls alerts/needs/threats (LLM scenario 1/4).
 17. Shared /chat/history and /logs show overview round-trip.
 18. Worktable build, bills lifecycle (add/update/suspend/reorder/remove), and clear_table_bills.
 19. check_build_site free vs occupied and place_blueprint stuff guard.
 20. Storage fill level and power toggle / get_power_status read-backs.
 21. Pawn controls: time assignment, batch priority, draft, rest_in_bed, and equip read-backs.
 22. Conversations API lifecycle, history isolation, and context budget.
 23. Colony rooms suite.
 24. Area designations (mine, deconstruct) and set_forbidden read-backs.
 25. (removed — trade/world tools deleted).
 26. Knowledge playbooks catalog, override lifecycle, guard, and editor window.
 27. Chat scenario: remember colony fact -> asks confirmation -> yes -> save_knowledge -> recall (LLM scenario 3/4).
 28. Dev user notes CRUD (lazy knowledge): dev/save_user_note adds the topic to KNOWLEDGE INDEX (prompt chars grow, full text is NOT injected), get_knowledge returns full text, cleanup.
 29. Dev prompt builtin (RU), editor window, and deterministic override set/reset.
 29b. dev/prompt/propose (LLM, manual-accept only).
 30. Farming tools: get_farming_overview, create_farm_plot (BFS soil contour), manage_farm, scan_area fertility.
 31. Chat scenario get_farming_overview -> create_farm_plot ordering (LLM scenario 4/4).
 32. Survey terrain suite: summary aggregate, full ascii_map, and geothermal vents.
 33. get_pawn_details raw priorities + work_priorities_enabled toggle.
 34. /logs must contain no llm_error/agent_error entries from this run, AND the ring must
     have held everything logged since the baseline (total_logged delta vs entries in buffer);
     otherwise the step FAILS as possible false-green instead of passing silently.
 35. Player.log must contain no red-text (RimAssistant / MakeThing error / Cannot get AdjustedCostList / Exception+RimAssistant trace).

Exit code 0 = all checks passed, 1 = at least one failure (printed per step).
"""
import json
import os
import re
import sys
import threading
import time
import urllib.error
import urllib.request

BASE_URL = "http://localhost:8766"
LLM_URL = "http://localhost:8090"
PLAYER_LOG = os.path.expanduser(
    "~/.config/unity3d/Ludeon Studios/RimWorld by Ludeon Studios/Player.log")
CHAT_TIMEOUT = 600  # client-side wait for ONE agent turn. Server has no overall turn cap:
                    # LlmTimeoutSeconds (300) bounds a single LLM call, not the loop. At the
                    # author's live maxIterations=64 a chatty scenario is dozens of iterations
                    # (live 2026-11-08: one scenario burned 398 tool_call ring entries and ran
                    # past the old 330s client timeout; the agent stayed busy and the 409
                    # "agent busy" cascade then failed 4 later LLM steps). We will not raise it
                    # higher: a slow turn is a performance finding — the step must
                    # see it, not an endless suite wait.

EXPECTED_DESCRIPTIONS = {
    "add_bill": "Adds a production recipe bill to a work table; returns bill_id for later changes.",
    "assess_build_site": "Assesses terrain, obstacles, existing walls, material costs, and deficits for a building site or near an anchor.",
    "check_build_site": "Tests whether a building can be constructed at a point or rect without placing it; lists each blocking obstacle with reason.",
    "check_building_function": "Audits a built building or zone for objective functionality problems: outdoors or roofless bed, door not in an opening, unreachable stockpile, low fertility field.",
    "chop_wood": "Designates trees and harvestable plants for cutting in a circular or rectangular area.",
    "clear_table_bills": "Removes all bills from a work table. Preview-only unless dry_run is false.",
    "create_farm_plot": "BFS soil-contour growing zone from seed; cuts blocking plants.",
    "create_stockpile": "Creates a stockpile storage zone in a rect with optional priority; returns zone_id. Rect is capped at 16000 cells; larger requests are rejected.",
    "delete_zone": "Deletes a zone (stockpile, growing zone, etc.) by its id.",
    "designate_area": "Designates mining, harvesting, hunting or deconstruction over a rect up to 40x40 cells. Deconstruct previews unless dry_run is false.",
    "draft_pawn": "Drafts or undrafts a colonist for combat control.",
    "get_farming_overview": "Farming overview: skill, food, season, zones with yield/blockers, fertile patches.",
    "get_game_clock": "Current in-game date, season, year and hour.",
    "get_pawn_details": "One colonist in detail: health, needs, mood, skills, traits, current work.",
    "get_pawn_inventory": "A pawn's carried items, worn apparel and equipped weapons.",
    "get_pawns": "Lists pawns on the map filtered by kind (colonists, animals, hostiles, all); full details for up to 3 pawns.",
    "get_playbook": "Returns a step-by-step guide for a topic; without topic returns the list of topics.",
    "get_power_status": "Power grid state: output, draw, battery charge, generators, unpowered devices.",
    "get_project_status": "Reports the current stage of a construction project, perimeter holes, pending furniture, material deficits and blockers.",
    "get_research_status": "Current research project and available next projects with costs.",
    "get_rooms": "Lists map rooms with size, role, temperature, beds and bounds. Selectors: point, rect up to 4096 cells, role, min_beds.",
    "get_social_state": "A colonist's relationships, active conflicts and mood effects from social life.",
    "get_storage_status": "All stockpile zones: capacity, fill level and stored contents.",
    "get_threat_summary": "Hostile groups on the map with positions, enemy caravans heading here, pending incidents, extreme weather.",
    "get_weather": "Current weather, outdoor and seasonal temperature, day/night forecast, incoming events.",
    "get_zone_analysis": "Zone slice: ground items with ids, blueprint-blocked cells, stockpile coverage, nearest stockpile distance, forbidden count and haul candidates.",
    "get_zones": "Lists all map zones with kind, size, bounds and priority.",
    "haul_items": "Unforbids items and queues them for colonist hauling to stockpiles; items stay intact on the map. Selectors: thing_ids array or rect+def_name.",
    "list_work_tables": "Lists colonist work tables on the map with their current bills.",
    "order_build": "Plans and places wall, door, and floor blueprints with reachability checks, obstacle clearing, and material tracking.",
    "lookup_defs": "Searches game definition names by category (recipes, buildings, plants, items, research, apparel, trade...) with fuzzy match and suggestions.",
    "manage_farm": "Edits growing zone: crop, resize, toggle_sowing, force_harvest, cut_blighted, delete.",
    "order_pawn": "Orders a colonist to do one of: goto, harvest, tend, deconstruct, build, rest_in_bed, equip, haul_to_stockpile. Takes game ticks to take effect.",
    "place_blueprint": "Places a building blueprint at a cell; relocates within radius 5 if occupied; warns when the material does not apply to the building.",
    "place_project": "Places blueprints for a planned construction project's walls, doors and floors; holds furniture until structure is built.",
    "plan_building_site": "Returns ranked build-site candidates for a blueprint def with score and reasons; farm and rock overlap spots are filtered.",
    "plan_construction_project": "Plans a construction project with walls, doors, floors and furniture in a rect; computes material requirements, research blockers and cell layout.",
    "remove_bill": "Deletes a bill from its work table by bill_id.",
    "remove_designation": "Cancels designations of a given kind (mine, harvest, deconstruct...) at a cell.",
    "reorder_bill": "Moves a bill up, down, to top or bottom of its table's queue.",
    "scan_area": "ASCII map of an area around a point with terrain, things and obstacles marked.",
    "scan_ore": "Counts mineable ore cells per ore type near a point, with vein centroids for mining plans.",
    "set_forbidden": "Sets or clears the forbidden flag on items in an area or by ids; forbidden items are not hauled.",
    "set_research_priority": "Sets the research project to work on now (1.6 has no queue).",
    "set_research_target": "Starts researching a project by its defName.",
    "set_time_assignment": "Sets a colonist's daily schedule assignment for an hour block.",
    "set_work_priority": "Sets one colonist's work priorities (0..4) by work tag.",
    "set_work_priority_batch": "Sets the same work priorities (0..4) for many colonists at once.",
    "survey_terrain": "Terrain report for an area: surface types, soil fertility, geothermal vents, rocks and ores, water, buildable share, optional ASCII map.",
    "suspend_bill": "Suspends or resumes a bill on a work table.",
    "toggle_power": "Switches a colonist building's power on or off.",
    "update_bill": "Changes a bill's repeat mode, count or target count.",
    "update_stockpile": "Changes a stockpile zone's label or priority by zone_id.",
    "verify_project": "Verifies completed construction project: all furniture built and enclosed, project alerts resolved, transitions to Verified.",
    "get_knowledge": "Reads a custom knowledge note by topic.",
    "list_knowledge": "Lists knowledge topics with source (built-in guide or custom note) and size.",
    "save_knowledge": "Stores a colony-specific fact or note for future turns; overwrites the same topic. Notes only, not commands.",
    "delete_knowledge": "Deletes a knowledge note by topic, including built-in guides.",
    "propose_rule": "Drafts a colony automation conveyor rule (trigger/source/action) for the player to review in the Automations tab; never activates rules.",
    "get_goals": "Snapshot of colony goals: resource limits (WoodLog, Food), current stock on map, assigned designations, and food chain state for foraging and hunting.",
    "propose_goal": "Drafts a colony goal (resource limit for WoodLog or Food) for the player to review in the Automations tab; never applies goals or rules.",
    "cheat_build": "Instantly places and completes a building at a cell, ignoring costs and research.",
    "heal_pawn": "Fully heals a pawn: all injuries and diseases removed.",
    "save_game": "Saves the current game to disk.",
    "set_speed": "Sets game speed: 0 paused, 1 normal, 2 fast, 3 ultrafast.",
    "spawn_pawn": "Spawns pawns of a kind at a cell.",
    "spawn_thing": "Spawns an item stack of a def at a cell.",
    "teleport_pawn": "Teleports a pawn on the map to a cell.",
    "trigger_incident": "Triggers a storyteller incident on the map (default: enemy raid).",
}

# Mirror of the mod's dynamic surface gates (Source/Tools/ToolRegistry.cs):
# the 8 cheat tools appear only when EnableCheats is on, and the 2 knowledge-write
# tools only when AgentKnowledgeEnabled is on. Expected surface size is derived from
# these flags instead of being hard-coded, so a new tool only has to be added to
# EXPECTED_DESCRIPTIONS above.
CHEAT_TOOL_NAMES = {"spawn_thing", "cheat_build", "teleport_pawn", "trigger_incident",
                    "set_speed", "save_game", "heal_pawn", "spawn_pawn"}
KNOWLEDGE_WRITE_TOOL_NAMES = {"save_knowledge", "delete_knowledge"}


def expected_surface(enable_cheats, agent_knowledge_enabled):
    names = set(EXPECTED_DESCRIPTIONS) - CHEAT_TOOL_NAMES - KNOWLEDGE_WRITE_TOOL_NAMES
    if agent_knowledge_enabled:
        names |= KNOWLEDGE_WRITE_TOOL_NAMES
    if enable_cheats:
        names |= CHEAT_TOOL_NAMES
    return names


def http(method, path, body=None, timeout=10, base=BASE_URL):
    data = json.dumps(body if body is not None else {}).encode() if (method == "POST" or (method == "DELETE" and body is not None)) else None
    request = urllib.request.Request(base + path, data=data, method=method)
    request.add_header("Content-Type", "application/json")
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            payload = json.loads(response.read().decode())
    except urllib.error.HTTPError as error:
        try:
            detail = error.read().decode()[:400]
        except Exception:  # noqa: BLE001
            detail = ""
        raise RuntimeError(f"{method} {path} -> HTTP {error.code}: {detail}") from None
    if not payload.get("success", False):
        raise RuntimeError(f"API reported failure: {payload.get('errors')}")
    return payload


def http_raw(method, path, body=None, timeout=10, base=BASE_URL):
    """POST/GET returning (status_code, payload_dict); tolerates non-2xx envelopes."""
    data = json.dumps(body if body is not None else {}).encode() if (method == "POST" or (method == "DELETE" and body is not None)) else None
    request = urllib.request.Request(base + path, data=data, method=method)
    request.add_header("Content-Type", "application/json")
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            return response.status, json.loads(response.read().decode())
    except urllib.error.HTTPError as error:
        try:
            return error.code, json.loads(error.read().decode())
        except Exception:  # noqa: BLE001
            return error.code, {}


class SkipCheck(Exception):
    """The step can neither be performed nor honestly verified on a particular world map."""


def run_check(name, check):
    try:
        detail = check()
        print(f"[PASS] {name}" + (f" -> {detail}" if detail else ""), flush=True)
        return True
    except SkipCheck as skip:
        print(f"[SKIP] {name}: {skip}", flush=True)
        return None
    except Exception as error:  # noqa: BLE001 - report any failure as a failed step
        print(f"[FAIL] {name}: {error}", flush=True)
        return False


def wait_for_health(seconds=180):
    deadline = time.time() + seconds
    last = None
    while time.time() < deadline:
        try:
            return http("GET", "/api/v1/health", timeout=3)["data"]
        except Exception as error:  # noqa: BLE001 - connection refused while game boots
            last = error
            time.sleep(5)
    raise RuntimeError(f"health not reachable within {seconds}s: {last}")


def ensure_colony(max_wait=180):
    global WORLD_STARTED_BY_SUITE
    health = http("GET", "/api/v1/health", timeout=5)["data"]
    if not health.get("game_loaded"):
        # Since 2026-11-08 dev/start_colony honestly waits and reads the result (world_ready/
        # colonists/waited_ms) instead of answering blindly. http() would fail on the very first
        # non-2xx without details, so we read the envelope by hand.
        # 409 = pre-flight saw a running LongEvent. On the main menu right after the game launch
        # this is routine asset warm-up, NOT "generation already running" (live
        # 2026-11-08 19:41: a call at t+17s gave 409, generation had not started, and the suite
        # waited 180s for a world nobody raised -> FAIL "game_loaded still false";
        # the same call 20s later gave world_ready:true, colonists=3, waited_ms=10340).
        # Therefore on 409 we retry, we do not wait.
        attempt = 0
        deadline = time.time() + 90
        while time.time() < deadline:
            attempt += 1
            status, payload = http_raw("POST", "/api/v1/dev/start_colony", {}, timeout=30)
            data = payload.get("data") or {}
            if status == 409:
                print(f"    start_colony attempt {attempt}: 409 (long event busy), retry in 6s", flush=True)
                time.sleep(6)
                continue
            if status != 200 or not payload.get("success"):
                raise RuntimeError(f"dev/start_colony honest failure: HTTP {status} "
                                   f"errors={payload.get('errors')} data={data}")
            START_COLONY_REPLY[:] = [status, data]
            WORLD_STARTED_BY_SUITE = True   # the world was raised by the run => we check first_call:true strictly
            break
        else:
            raise RuntimeError(f"dev/start_colony answered 409 for all 90s ({attempt} attempts) — "
                               f"LongEvent is not released")
    deadline = time.time() + max_wait
    while time.time() < deadline:
        health = http("GET", "/api/v1/health", timeout=5)["data"]
        if health.get("game_loaded"):
            return health
        time.sleep(4)
    raise RuntimeError(f"game_loaded still false within {max_wait}s: {health}")


LOG_CAPACITY = None       # learned from the first /logs; the request limit = the ring capacity
WORLD_STARTED_BY_SUITE = False  # True if dev/start_colony was called by this very run
START_COLONY_REPLY = []   # (http_status, data) of the first dev/start_colony — for diagnostics
LOG_BASELINE = None       # total_logged at the suite start (for the coverage check)


def log_window():
    """GET /logs with the full limit (= the ring capacity). Returns (entries, capacity, total_logged).

    The capacity/total_logged fields are mandatory: without them it is impossible to prove that the ring
    did not drop entries during the suite, which means the "/logs without errors" step could be
    falsely green (a ring of 500 with ~400+ tool_call entries per run)."""
    global LOG_CAPACITY
    data = http("GET", f"/api/v1/logs?limit={LOG_CAPACITY or 2000}", timeout=10)["data"]
    if "entries" not in data or "capacity" not in data or "total_logged" not in data:
        raise AssertionError(
            "/logs does not report coverage (no capacity/total_logged fields in data): "
            f"keys={sorted(data)}")
    LOG_CAPACITY = int(data["capacity"])
    return data["entries"], LOG_CAPACITY, int(data["total_logged"])


def assert_log_coverage(need_delta, where):
    """FAIL if the ring did not retain the entries accumulated since the given moment."""
    entries, capacity, total = log_window()
    held = len(entries)
    if need_delta > held:
        raise AssertionError(
            f"/logs ring overflow at {where}: entries since the measurement = {need_delta}, "
            f"the buffer holds only {held} (capacity={capacity}) — some events were dropped, "
            f"the gate could not see them")
    return entries, capacity, total


def logs_since(marker_ts):
    """Return log entries recorded at/after marker_ts (ISO prefix compare is safe: same clock)."""
    entries, _, _ = log_window()
    return [e for e in entries if e.get("ts", "") >= marker_ts]


def utc_marker():
    return time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime())


def recover_agent_idle(budget_s=180):
    """Free the agent after a client-side turn timeout: /chat/stop + waiting for idle.
    This does NOT cancel the FAIL of the step itself (the median meaning: the turn was too long), but it removes
    the "409 agent busy" cascade over all subsequent LLM steps — otherwise one slow scenario
    turns 5 steps into 5 FAILs and the run stops being informative."""
    try:
        http("POST", "/api/v1/chat/stop", {}, timeout=10)
    except Exception:  # noqa: BLE001
        pass
    deadline = time.time() + budget_s
    while time.time() < deadline:
        try:
            if not http("GET", "/api/v1/health", timeout=5)["data"].get("agent_busy"):
                return True
        except Exception:  # noqa: BLE001
            pass
        time.sleep(2)
    return False


def chat(message, conversation_id=None):
    body = {"message": message}
    if conversation_id:
        body["conversation_id"] = conversation_id
    try:
        return http("POST", "/api/v1/chat", body, timeout=CHAT_TIMEOUT)["data"]["reply"]
    except Exception as ex:  # noqa: BLE001
        if "timed out" in str(ex).lower():
            freed = recover_agent_idle()
            raise RuntimeError(f"agent turn exceeded the {CHAT_TIMEOUT}s client timeout; "
                               f"agent stopped via /chat/stop, freed={freed}") from None
        raise


def tool_calls(entries, tool_name):
    return [e for e in entries
            if e.get("kind") == "tool_call" and e.get("tool") == tool_name]


def exec_tool(name, args=None, timeout=40):
    """Deterministic tool invocation via POST /api/v1/dev/exec_tool.

    Returns the tool's own envelope {ok:true,data:...} or {ok:false,error:...}.
    """
    payload = http("POST", "/api/v1/dev/exec_tool",
                   {"name": name, "args": args or {}}, timeout=timeout)["data"]
    assert payload.get("tool") == name, f"exec_tool echoed {payload.get('tool')!r}"
    return payload.get("result") or {}


def exec_ok(name, args=None, timeout=40):
    result = exec_tool(name, args, timeout)
    assert result.get("ok") is True, f"{name} failed: {result.get('error')}"
    return result.get("data") or {}


def assert_no_iteration_limit(reply):
    low = (reply or "").lower()
    assert "iteration limit" not in low and "\u0434\u043e\u0441\u0442\u0438\u0433\u043d\u0443\u0442 \u043b\u0438\u043c\u0438\u0442 \u0438\u0442\u0435\u0440\u0430\u0446\u0438\u0439" not in low, \
        f"final reply hit iteration limit: {reply!r}"


def free_cell_near(cx, cz, r=14, avoid=(), probe_def=None, min_dist=4):
    """Pick a '.' scan_area cell >=min_dist away from cx,cz and >=5 from avoid cells.
    With probe_def, additionally require check_build_site buildable=true there."""
    scan = exec_ok("scan_area", {"center": {"x": cx, "z": cz}, "radius": r})
    rows, rad = scan["grid"], scan["radius"]
    cands = []
    for ri, row in enumerate(rows):
        for ci, ch in enumerate(row):
            if ch != ".":
                continue
            x, z = cx - rad + ci, cz + rad - ri
            if abs(x - cx) + abs(z - cz) < min_dist:
                continue
            if any(abs(x - ax) + abs(z - az) < 5 for ax, az in avoid):
                continue
            cands.append((abs(x - cx) + abs(z - cz), x, z))
    cands.sort()
    for _, x, z in cands:
        if probe_def is None:
            return {"x": x, "z": z}
        chk = exec_ok("check_build_site", {"blueprint_def": probe_def,
                                           "point": {"x": x, "z": z}})
        if chk.get("buildable"):
            return {"x": x, "z": z}
    raise AssertionError(f"no free cell near ({cx},{cz}) for {probe_def or 'walk'}")


def check_player_log():
    if not os.path.exists(PLAYER_LOG):
        raise RuntimeError(f"Player.log not found at {PLAYER_LOG}")
    with open(PLAYER_LOG, encoding="utf-8", errors="replace") as fh:
        text = fh.read()
    bad = []
    seen = set()

    def add_bad(entry):
        clean = entry.strip()
        if clean and clean not in seen:
            seen.add(clean)
            bad.append(clean)

    lines = text.splitlines()
    vanilla_counts = {}
    for i, line in enumerate(lines):
        if re.search(r"(Exception|\[Error\]|ERROR:)", line) and "RimAssistant" in line:
            add_bad(line)
        elif "MakeThing error" in line:
            add_bad(line)
        elif "Cannot get AdjustedCostList" in line:
            add_bad(line)
        elif "Exception" in line:
            trace = lines[i + 1 : i + 41]
            # Only real mod frames in the trace: [RimAssistant] log lines may
            # flash nearby and earlier caused false attribution of vanilla exceptions.
            if any(re.search(r"\bat RimAssistant\.", t) for t in trace):
                add_bad(f"[RimAssistant frame in trace] {line.strip()}")
            else:
                key = line.strip()[:160]
                vanilla_counts[key] = vanilla_counts.get(key, 0) + 1
    # Vanilla exception storm: by itself it is not our code in the trace, but it arises from
    # an inconsistent map state left by the mod tools
    # (recorded 2026-11-06: delete_zone -> hundreds of NREs in StoreUtility).
    for key, count in sorted(vanilla_counts.items(), key=lambda kv: -kv[1]):
        if count >= 10:
            add_bad(f"[vanilla exception storm x{count}, no RimAssistant frames in the trace] {key}")
    if bad:
        raise RuntimeError("RimAssistant red-text found:\n  " + "\n  ".join(bad[:10]))
    last_line = lines[-1][:120] if lines else "empty"
    return f"no red-text (RimAssistant/MakeThing/AdjustedCostList/vanilla storm); log tail last line: {last_line}"


def zone_center_of(zone_id):
    """Center of the zone bbox via get_zones (the created zone may lie somewhere other than requested
    if some cells were filtered out)."""
    zs = exec_ok("get_zones").get("zones", [])
    for z in zs:
        if z.get("zone_id") == zone_id:
            if all(k in z for k in ("min_x", "min_z", "max_x", "max_z")):
                return {"x": (z["min_x"] + z["max_x"]) // 2, "z": (z["min_z"] + z["max_z"]) // 2}
            return {"x": z.get("x", 60), "z": z.get("z", 60)}
    raise AssertionError(f"zone {zone_id} not found in get_zones: {zs}")


_ENABLE_CHEATS = None


def cheat_mode():
    global _ENABLE_CHEATS
    if _ENABLE_CHEATS is None:
        try:
            health = http("GET", "/api/v1/health", timeout=5)["data"]
            _ENABLE_CHEATS = bool(health.get("settings", {}).get("enable_cheats", False))
        except Exception:
            return False
    return _ENABLE_CHEATS


def main():
    results = []
    start_marker = utc_marker()

    print("== 1. API server ==", flush=True)
    server_timeout = int(sys.argv[1]) if len(sys.argv) > 1 else 180
    def check_health():
        data = wait_for_health(server_timeout)
        settings = data.get("settings", {})
        assert settings.get("thinking_level") in ("off", "low", "medium", "high"), \
            f"settings.thinking_level missing/invalid: {settings.get('thinking_level')!r}"
        assert settings.get("llm_timeout_seconds") == 300, \
            f"settings.llm_timeout_seconds != 300: {settings.get('llm_timeout_seconds')!r}"
        return f"thinking_level={settings.get('thinking_level')}, llm_timeout_seconds={settings.get('llm_timeout_seconds')}"
    results.append(run_check("health reachable on :8766", check_health))
    if not results[-1]:
        return 1

    # 1b. baseline journal coverage measurement (ring capacity + how many entries already exist).
    def check_log_coverage_baseline():
        global LOG_BASELINE
        _, capacity, total = log_window()
        LOG_BASELINE = total
        return f"/logs capacity={capacity}, total_logged@start={total}"
    results.append(run_check("/logs reports coverage (capacity/total_logged)",
                             check_log_coverage_baseline))
    if not results[-1]:
        return 1

    print("== 2. devquick colony start ==", flush=True)
    results.append(run_check("colony loaded (game_loaded=true)", ensure_colony))
    if not results[-1]:
        return 1

    print("== 3. tools ==", flush=True)
    def check_tools():
        health = http("GET", "/api/v1/health", timeout=5)["data"]
        enable_cheats = health.get("settings", {}).get("enable_cheats", False)
        global _ENABLE_CHEATS
        _ENABLE_CHEATS = bool(enable_cheats)
        tools = http("GET", "/api/v1/tools", timeout=10)["data"]["tools"]
        names = {t["name"] for t in tools}
        base_required = ("get_colony_summary", "chop_wood", "scan_area", "place_blueprint",
                         "create_stockpile", "update_stockpile", "delete_zone",
                         "get_farming_overview", "create_farm_plot", "manage_farm",
                         "remove_designation", "get_zones",
                         "list_work_tables", "add_bill", "set_work_priority",
                         "order_pawn", "set_research_target", "get_research_status",
                         "get_colony_needs", "get_colony_alerts", "get_pawns", "lookup_defs",
                         "get_threat_summary", "get_weather",
                         "get_game_clock", "scan_ore",
                         "update_bill", "suspend_bill", "remove_bill",
                         "reorder_bill", "clear_table_bills", "check_build_site",
                         "get_storage_status", "toggle_power", "get_power_status",
                         "set_time_assignment", "set_work_priority_batch",
                         "get_pawn_inventory", "get_pawn_details", "get_social_state",
                         "draft_pawn", "get_rooms", "designate_area", "set_forbidden",
                         "get_playbook", "save_knowledge", "get_knowledge", "list_knowledge",
                         "delete_knowledge", "survey_terrain",
                         "get_zone_analysis", "haul_items")
        for required in base_required:
            assert required in names, f"missing tool {required} in {names}"

        # Surface parity is a set comparison against the mirrored catalog above, not a
        # hard-coded count: the knowledge-write gate (AgentKnowledgeEnabled) legitimately
        # hides save_knowledge/delete_knowledge from the LLM surface, so the expected
        # cardinality depends on it (63/65 base, +8 with EnableCheats).
        knowledge_on = bool(health.get("settings", {}).get("agent_knowledge_enabled", False))
        expected = expected_surface(bool(enable_cheats), knowledge_on)
        missing = sorted(expected - names)
        extra = sorted(names - expected)
        assert not missing and not extra, (
            f"surface mismatch: missing={missing} extra={extra} "
            f"(enable_cheats={enable_cheats}, agent_knowledge_enabled={knowledge_on})")

        if enable_cheats:
            for cheat in CHEAT_TOOL_NAMES:
                assert cheat in names, f"missing cheat tool {cheat} in {names}"
        else:
            leaked = CHEAT_TOOL_NAMES & names
            assert not leaked, f"cheat tool names leaked when enable_cheats=false: {leaked}"
            forbidden = {"spawn_thing", "build_worktable"} & names
            assert not forbidden, f"dev-only names leaked into agent tools: {forbidden}"
        msg = (f"tool surface parity: {len(names)} tools "
               f"(enable_cheats={enable_cheats}, agent_knowledge_enabled={knowledge_on})")

        for t in tools:
            name = t["name"]
            assert name in EXPECTED_DESCRIPTIONS, \
                f"tool '{name}' is served by the mod but missing from EXPECTED_DESCRIPTIONS"
            expected_desc = EXPECTED_DESCRIPTIONS[name]
            actual_desc = t.get("description")
            assert actual_desc == expected_desc, (
                f"tool '{name}' description mismatch:\n"
                f"  Expected: {expected_desc!r}\n"
                f"  Actual:   {actual_desc!r}"
            )

        return msg
    results.append(run_check("GET /tools surface parity vs mirrored catalog", check_tools))

    print("== 4. dynamic cheats gating without server restart ==", flush=True)
    def check_dynamic_cheats():
        health = http("GET", "/api/v1/health", timeout=5)["data"]
        enable_cheats = health.get("settings", {}).get("enable_cheats", False)
        if enable_cheats:
            summary = exec_ok("get_colony_summary")
            pawns = summary.get("pawns", [])
            assert pawns, "no pawns in colony summary"
            p0 = pawns[0]
            res = exec_tool("spawn_thing", {"def": "Steel", "count": 1, "point": {"x": p0["x"], "z": p0["z"]}})
            assert res.get("ok") is True, f"exec_tool spawn_thing failed: {res}"
            data = res.get("data", {})
            assert data.get("spawned", 0) >= 1, f"spawn_thing did not spawn: {res}"
            return f"dynamic cheats ON: spawn_thing spawned {data.get('spawned')} Steel without restart"
        else:
            res = exec_tool("spawn_thing", {"def": "Steel", "count": 1, "point": {"x": 100, "z": 100}})
            assert res.get("ok") is False, f"expected failure for spawn_thing when cheats OFF: {res}"
            error_msg = res.get("error") or ""
            assert "Unknown tool" in error_msg, f"expected 'Unknown tool' in error, got: {res}"
            return f"dynamic cheats OFF: spawn_thing rejected with '{error_msg}' as expected"
    results.append(run_check("dynamic cheats: exec_tool gated by enable_cheats without restart", check_dynamic_cheats))

    print("== 5. llama.cpp preflight ==", flush=True)
    def check_llm():
        payload = json.loads(urllib.request.urlopen(LLM_URL + "/v1/models", timeout=5).read())
        ids = [m.get("id") for m in payload.get("data", [])]
        assert ids, "no models loaded"
        return ", ".join(ids)
    results.append(run_check("llama.cpp serves a model", check_llm))
    if not results[-1]:
        print("aborting: chat checks need the LLM", flush=True)
        return 1

    print("== 6. chop_wood designate and read-back ==", flush=True)
    def check_chop_wood():
        # The map is generated randomly: the island may have no trees neither in the center
        # nor around it. We look for the densest-by-trees candidate via scan_area (legend: T=tree),
        # and only if there are no trees anywhere in the neighborhood — an honest SKIP, not a FAIL.
        center = exec_ok("survey_terrain", {"radius": 1})
        cx, cz = int(center["center"]["x"]), int(center["center"]["z"])
        candidates = [(cx, cz)]
        for dx in (-16, 0, 16):
            for dz in (-16, 0, 16):
                if (dx, dz) != (0, 0):
                    candidates.append((cx + dx, cz + dz))
        best, best_trees = None, 0
        for x, z in candidates:
            d1 = exec_ok("chop_wood", {"center": {"x": x, "z": z}, "radius": 8})
            if d1.get("designated", 0) > 0 or d1.get("skipped_already", 0) > 0:
                return _finish_chop_readback((x, z), d1)
            scan = exec_ok("scan_area", {"center": {"x": x, "z": z}, "radius": 16})
            trees = sum(row.count("T") for row in scan.get("grid", []))
            if trees > best_trees:
                best, best_trees = (x, z), trees
        if best is None or best_trees == 0:
            raise SkipCheck("no single tree within a 16-cell radius from the map center and in the 8 offsets "
                            f"(scanned {len(candidates)} points around ({cx},{cz}))")
        d1 = exec_ok("chop_wood", {"center": {"x": best[0], "z": best[1]}, "radius": 8})
        if d1.get("designated", 0) > 0:
            return _finish_chop_readback(best, d1)
        raise SkipCheck(f"counted {best_trees} trees at ({best[0]},{best[1]}), "
                        f"but chop_wood designated nothing: {d1}")

    def _finish_chop_readback(pos, d1):
        d2 = exec_ok("chop_wood", {"center": {"x": pos[0], "z": pos[1]}, "radius": 8})
        assert d2.get("skipped_already", 0) > 0, \
            f"read-back shows no existing designations: {d2}"
        return f"center={pos}, designated={d1.get('designated', 0)}, repeat skipped_already={d2.get('skipped_already')}"
    results.append(run_check("chop_wood designate area and read-back (skipped_already>0)", check_chop_wood))

    print("== 7. stop: cancel a running agent ==", flush=True)
    stop_marker = utc_marker()
    stop_box = {"reply": None, "error": None}

    def long_chat():
        try:
            stop_box["reply"] = chat(
                "Call the scan_area tool with radius 16 around the map center. Then call "
                "scan_area again with radius 16 around center x+5, then again around x+10, "
                "then again around x+15, then again around x+20, then again around z+5, "
                "then again around z+10, then again around z+15. After every single tool "
                "call briefly describe the grid before calling the next one. Do not skip "
                "any of the eight calls.")
        except Exception as error:  # noqa: BLE001
            stop_box["error"] = str(error)

    def check_stop():
        thread = threading.Thread(target=long_chat, daemon=True)
        thread.start()
        deadline = time.time() + 20
        while time.time() < deadline:
            if http("GET", "/api/v1/health", timeout=5)["data"].get("agent_busy"):
                break
            time.sleep(0.5)
        else:
            raise RuntimeError("agent never became busy for the stop test")
        time.sleep(2)
        status, payload = http_raw("POST", "/api/v1/chat/stop", {}, timeout=10)
        assert status == 200 and payload.get("success"), f"stop returned {status}: {payload}"
        assert payload["data"].get("cancelled") is True, f"stop said nothing was cancelled: {payload}"
        thread.join(timeout=CHAT_TIMEOUT)
        assert stop_box["error"] is None, f"chat request errored during stop: {stop_box['error']}"
        assert stop_box["reply"] and "cancel" in stop_box["reply"].lower(), \
            f"reply after stop is not a cancellation: {stop_box['reply']!r}"
        deadline = time.time() + 15
        while time.time() < deadline:
            if not http("GET", "/api/v1/health", timeout=5)["data"].get("agent_busy"):
                break
            time.sleep(1)
        else:
            raise RuntimeError("agent_busy still true after stop")
        messages = http("GET", "/api/v1/chat/history?limit=50", timeout=10)["data"]["messages"]
        cancelled = [m for m in messages
                     if m.get("status") == "cancelled" and (m.get("ts") or "") >= stop_marker]
        assert cancelled, f"no cancelled entry in history since {stop_marker}"
        return f"reply={stop_box['reply'][:40]!r}, cancelled entry in history"
    results.append(run_check("POST /chat/stop cancels the running agent", check_stop))

    print("== 8. dev endpoints (restart_server & open_chat) ==", flush=True)
    def check_dev_endpoints():
        status, payload = http_raw("POST", "/api/v1/dev/restart_server", {"port": 8767}, timeout=15)
        assert status == 200 and payload.get("success"), f"restart_server -> {status}: {payload}"
        deadline = time.time() + 20
        while time.time() < deadline:
            try:
                data = http("GET", "/api/v1/health", timeout=3, base="http://localhost:8767")["data"]
                assert data.get("settings", {}).get("http_port") == 8767, f"health on 8767 reports {data.get('settings')}"
                break
            except Exception:
                time.sleep(1)
        else:
            raise RuntimeError("health never answered on :8767 after restart")
        status, payload = http_raw("POST", "/api/v1/dev/restart_server", {"port": 8766},
                                   timeout=15, base="http://localhost:8767")
        assert status == 200 and payload.get("success"), f"restart back -> {status}: {payload}"
        deadline = time.time() + 20
        while time.time() < deadline:
            try:
                http("GET", "/api/v1/health", timeout=3)
                break
            except Exception:
                time.sleep(1)
        else:
            raise RuntimeError("health never came back on :8766")

        tools_after = http("GET", "/api/v1/tools", timeout=10)["data"]["tools"]
        health_after = http("GET", "/api/v1/health", timeout=5)["data"].get("settings", {})
        expected_after = expected_surface(bool(health_after.get("enable_cheats", False)),
                                          bool(health_after.get("agent_knowledge_enabled", False)))
        after_names = {t["name"] for t in tools_after}
        assert after_names == expected_after, (
            f"tool surface after restart differs (restart is port-only): "
            f"missing={sorted(expected_after - after_names)} extra={sorted(after_names - expected_after)}")

        status_chat, payload_chat = http_raw("POST", "/api/v1/dev/open_chat", {}, timeout=40)
        assert status_chat == 200 and payload_chat.get("success"), f"open_chat -> {status_chat}: {payload_chat}"
        assert payload_chat["data"].get("opened") is True, payload_chat

        return f"port 8766->8767->8766 ok, tools={len(tools_after)}, open_chat opened:true"
    results.append(run_check("dev endpoints: restart_server moves port live and open_chat opens window", check_dev_endpoints))

    print("== 9. stockpile create/update/delete read-back ==", flush=True)
    def check_zones():
        # The map is random: a 4x4 rect may lie entirely on rocks/water, and then the tool
        # honestly refuses. We iterate candidates around the COLONY (not around a fixed
        # (60,60): the map size and base position in devquick are random); a candidate refusal is not a step failure.
        try:
            sm = exec_ok("get_colony_summary")
            ax, az = sm["pawns"][0]["x"], sm["pawns"][0]["z"]
        except Exception:  # noqa: BLE001
            ax, az = 60, 60
        created, zone_id = None, None
        for off in ((0, 0), (8, 0), (0, 8), (8, 8), (-8, 0), (0, -8), (16, 16), (-16, -16)):
            x, z = ax + off[0], az + off[1]
            res_c = exec_tool("create_stockpile",
                              {"point_a": {"x": x, "z": z}, "point_b": {"x": x + 3, "z": z + 3},
                               "priority": 1})
            if res_c.get("ok") is True and (res_c.get("data") or {}).get("area", 0) >= 1:
                created = res_c["data"]
                zone_id = created["zone_id"]
                break
        if created is None:
            raise SkipCheck(f"none of the 8 4x4 rectangles around the colony ({ax},{az}) could "
                            "create a stockpile (the world is occupied by rocks/water/buildings)")
        assert 1 <= created["area"] <= 16, f"area out of range: {created}"
        skipped_sum = created.get("skipped_incompatible", 0) + created.get("skipped_in_other_zone", 0)
        assert skipped_sum == 16 - created["area"], \
            f"skipped_incompatible+skipped_in_other_zone inconsistent with area: {created}"
        zones = exec_ok("get_zones")["zones"]
        found = [z for z in zones if z["zone_id"] == zone_id]
        assert found and found[0]["cell_count"] == created["area"] \
            and found[0]["kind"] == "stockpile", \
            f"zone {zone_id} missing/mismatched in get_zones read-back: {found}"
        exec_ok("update_stockpile", {"zone_id": zone_id, "label": "SMOKE-ZONE", "priority": 2})
        zones = exec_ok("get_zones")["zones"]
        found = [z for z in zones if z["zone_id"] == zone_id]
        assert found and found[0]["label"] == "SMOKE-ZONE" and found[0]["priority"] == 2, \
            f"update not visible in read-back: {found}"
        exec_ok("delete_zone", {"zone_id": zone_id})
        zones = exec_ok("get_zones")["zones"]
        assert not [z for z in zones if z["zone_id"] == zone_id], \
            "zone still present after delete_zone"
        return f"stockpile {zone_id}: create(16 cells)->update(label/prio)->delete, all read-backs ok"
    results.append(run_check("create_stockpile/update/delete_zone read-back", check_zones))

    print("== 10. colony control read-backs (priority, goto, research) ==", flush=True)
    def check_colony_control():
        summary = exec_ok("get_colony_summary")
        pawns = summary.get("pawns", [])
        assert pawns, "no colonists in summary"
        pawn = pawns[0]

        applied = None
        for tag in ("Art", "BasicWorker", "Cleaning", "Construction", "Cooking",
                    "Crafting", "Doctor", "Firefighter", "Growing", "Handling",
                    "Hauling", "Hunting", "Mining", "Patient", "PatientBedRest",
                    "PlantCutting", "Research", "Smithing", "Tailoring", "Warden"):
            res = exec_tool("set_work_priority", {"pawn_id": pawn["id"],
                                                  "priorities": {tag: 1}})
            if res.get("ok"):
                applied = tag
                break
        assert applied, f"set_work_priority failed for tags: {res}"
        summary2 = exec_ok("get_colony_summary")
        me = [p for p in summary2["pawns"] if p["id"] == pawn["id"]][0]
        assert me.get("work_priorities", {}).get(applied) == 1, \
            f"priority not visible in read-back: {me.get('work_priorities')}"
        bad = exec_tool("set_work_priority", {"pawn_id": pawn["id"],
                                              "priorities": {"NoSuchTag": 1}})
        assert bad.get("ok") is False and "valid tags:" in (bad.get("error") or ""), \
            f"invalid tag error not helpful: {bad}"

        def pick_target(pawn_data):
            scan = exec_ok("scan_area", {"center": {"x": pawn_data["x"], "z": pawn_data["z"]},
                                         "radius": 8})
            rows = scan["grid"]
            r = scan["radius"]
            best = None
            for ri, row in enumerate(rows):
                for ci, ch in enumerate(row):
                    if ch != ".":
                        continue
                    x = pawn_data["x"] - r + ci
                    z = pawn_data["z"] + r - ri
                    dist = abs(x - pawn_data["x"]) + abs(z - pawn_data["z"])
                    if dist >= 4 and (best is None or dist < best[0]):
                        best = (dist, x, z)
            assert best, f"no walkable cell around pawn {pawn_data['id']}: {rows[:2]}"
            return {"x": best[1], "z": best[2]}

        deadline = time.time() + 120
        attempts, pawn_idx, last_err = 0, 0, None
        goto_ok = False
        while time.time() < deadline:
            pawn_cur = pawns[pawn_idx % len(pawns)]
            summary0 = exec_ok("get_colony_summary")
            cur = [p for p in summary0["pawns"] if p["id"] == pawn_cur["id"]][0]
            start = (cur["x"], cur["z"])
            target = pick_target(cur)
            res_goto = exec_tool("order_pawn", {"pawn_id": pawn_cur["id"], "kind": "goto",
                                                "target_point": target})
            attempts += 1
            if res_goto.get("ok") is not True:
                last_err = res_goto.get("error")
                pawn_idx += 1
                time.sleep(3)
                continue
            poll_deadline = time.time() + 20
            while time.time() < poll_deadline:
                summary_polled = exec_ok("get_colony_summary")
                p_polled = [p for p in summary_polled["pawns"] if p["id"] == pawn_cur["id"]][0]
                if (p_polled["x"], p_polled["z"]) != start:
                    moved = (abs(p_polled["x"] - start[0]) + abs(p_polled["z"] - start[1])) >= 2
                    if moved:
                        goto_ok = True
                        break
                time.sleep(3)
            if goto_ok:
                break
            pawn_idx += 1
        assert goto_ok, f"no colonist moved via order_pawn goto within 120s ({attempts} attempts, last error: {last_err})"

        status = exec_ok("get_research_status")
        available = [p for p in status.get("available", []) if p.get("can_start_now")]
        assert available, f"no startable research projects: {status}"
        target_res = sorted(available, key=lambda p: p["def_name"])[0]["def_name"]
        exec_ok("set_research_target", {"project_def": target_res})
        status2 = exec_ok("get_research_status")
        current = (status2.get("current") or {}).get("def_name")
        assert current == target_res, f"current is {current!r}, expected {target_res!r}"

        return f"priority {applied}=1 ok, goto moved colonist, research current={current}"
    results.append(run_check("colony control: set_work_priority, order_pawn goto, and set_research_target read-backs", check_colony_control))

    print("== 11. tool surface guard (dev/exec_tool) ==", flush=True)
    def check_guard():
        health = http("GET", "/api/v1/health", timeout=5)["data"]
        enable_cheats = health.get("settings", {}).get("enable_cheats", False)
        if not enable_cheats:
            for forbidden in ("kill", "set_speed", "quit_game", "save_game",
                              "dev_console", "spawn_thing"):
                res = exec_tool(forbidden, {})
                assert res.get("ok") is False and "Unknown tool" in (res.get("error") or ""), \
                    f"forbidden tool {forbidden} was not rejected: {res}"
            res = exec_tool("get_colony_summary", {"bogus_arg": 1})
            assert res.get("ok") is False, f"extra args were not rejected: {res}"
            return "6 forbidden tool names rejected; extra args rejected"
        else:
            for forbidden in ("kill", "dev_console", "load_game", "quit_game"):
                res = exec_tool(forbidden, {})
                assert res.get("ok") is False and "Unknown tool" in (res.get("error") or ""), \
                    f"absolute forbidden tool {forbidden} was not rejected in cheat mode: {res}"
            res = exec_tool("get_colony_summary", {"bogus_arg": 1})
            assert res.get("ok") is False, f"extra args were not rejected: {res}"
            return "absolute forbidden tools (kill/dev_console/load_game/quit_game) rejected; extra args rejected"
    results.append(run_check("no dangerous tools on the surface", check_guard))

    print("== 12. cheat mode: spawn_thing + logs cheat:true ==", flush=True)
    def check_cheat_exec():
        health = http("GET", "/api/v1/health", timeout=5)["data"]
        enable_cheats = health.get("settings", {}).get("enable_cheats", False)
        if not enable_cheats:
            return "skipped (enable_cheats=false)"
        summary = exec_ok("get_colony_summary")
        pawns = summary.get("pawns", [])
        assert pawns, "no pawns in colony summary"
        p0 = pawns[0]
        marker_cheat = utc_marker()
        res = exec_tool("spawn_thing", {"def": "Steel", "count": 1, "point": {"x": p0["x"], "z": p0["z"]}})
        assert res.get("ok") is True, f"exec_tool spawn_thing failed: {res}"
        data = res.get("data", {})
        assert data.get("spawned", 0) >= 1, f"spawn_thing did not spawn: {res}"
        entries = logs_since(marker_cheat)
        calls = [e for e in entries if e.get("kind") == "tool_call" and e.get("tool") == "spawn_thing"]
        assert calls, f"no spawn_thing tool_call in /logs since {marker_cheat}"
        assert calls[-1].get("cheat") is True, f"last spawn_thing tool_call missing cheat:true: {calls[-1]}"
        for forbidden in ("kill", "dev_console", "load_game", "quit_game"):
            rej = exec_tool(forbidden, {})
            assert rej.get("ok") is False and "Unknown tool" in (rej.get("error") or ""), \
                f"absolute forbidden tool {forbidden} accepted in cheat mode: {rej}"
        return f"spawn_thing ok ({data.get('spawned')} Steel), /logs last tool_call cheat=True, forbidden tools rejected"
    results.append(run_check("cheat mode: exec_tool spawn_thing works + cheat:true in /logs", check_cheat_exec))

    print("== 13. pawn inspection (get_pawns, get_pawn_details, get_social_state) ==", flush=True)
    def check_pawns_and_social():
        col = exec_ok("get_pawns", {"kind": "colonists"})
        assert col.get("count", 0) == 3, f"devquick must have 3 colonists, got {col.get('count')}"
        assert all(p.get("faction") for p in col["pawns"]), f"colonist missing faction: {col['pawns'][:2]}"
        assert all(k in col["pawns"][0] for k in ("id", "name", "kind", "x", "z", "downed", "drafted")), \
            f"brief fields missing: {col['pawns'][0]}"
        animals = exec_ok("get_pawns", {"kind": "animals"})
        assert animals.get("count", 0) >= 0 and isinstance(animals.get("pawns"), list), \
            f"animals kind broken: {animals}"
        allp = exec_ok("get_pawns", {"kind": "all"})
        assert allp.get("count", 0) >= col["count"], \
            f"all({allp.get('count')}) < colonists({col['count']})"
        bad = exec_tool("get_pawns", {"kind": "bogus"})
        assert bad.get("ok") is False and "allowed: colonists" in (bad.get("error") or ""), \
            f"invalid kind not rejected: {bad}"
        full = exec_ok("get_pawns", {"kind": "colonists", "details": "full", "limit": 1})
        p0 = full["pawns"][0]
        assert "health" in p0 and "needs" in p0 and "skills" in p0, f"full details missing: {p0}"

        pawn_id = col["pawns"][0]["id"]
        det = exec_ok("get_pawn_details", {"pawn_id": pawn_id})
        raw = json.dumps(det, ensure_ascii=False)
        assert len(raw.encode("utf-8")) < 1536, f"pawn_details payload >= 1.5KB: {len(raw.encode('utf-8'))} bytes"
        for section in ("health", "needs", "mood", "skills", "traits", "work"):
            assert section in det, f"missing section {section}: {det}"
        assert isinstance(det["health"]["parts"], list), f"health.parts not a list: {det['health']}"
        assert len(det["mood"]["mood_sources"]) <= 5, f"mood sources uncapped: {det['mood']}"
        inv = exec_ok("get_pawn_inventory", {"pawn_id": pawn_id})
        assert "inventory" in inv and "worn" in inv and "equipment" in inv, f"inventory fields: {inv}"
        soc = exec_ok("get_social_state", {"pawn_id": pawn_id})
        assert "relations" in soc and "conflicts" in soc and "mood_effects" in soc, f"social fields: {soc}"
        assert len(soc["relations"]) <= 8, f"relations not capped to 8: {soc['relations']}"
        assert len(soc["relations"]) >= 2, f"expected opinions about 2 other colonists: {soc['relations']}"
        bad_pawn = exec_tool("get_pawn_details", {"pawn_id": 999999})
        assert bad_pawn.get("ok") is False and "not found" in (bad_pawn.get("error") or ""), f"bogus pawn: {bad_pawn}"

        return (f"colonists={col['count']}, animals={animals['count']}, all={allp['count']}; "
                f"details {len(raw.encode('utf-8'))}B (<1.5KB), social relations={len(soc['relations'])}")
    results.append(run_check("pawn inspection: get_pawns kinds, get_pawn_details compact, get_social_state", check_pawns_and_social))

    print("== 14. lookup_defs categories + did_you_mean ==", flush=True)
    def check_lookup():
        recipes = exec_ok("lookup_defs", {"category": "recipes", "query": "metal"})
        assert recipes.get("count", 0) > 0, f"recipes query=metal found nothing: {recipes}"
        r0 = recipes["defs"][0]
        assert "ingredients" in r0 and "def_name" in r0, f"recipe compact fields missing: {r0}"
        buildings = exec_ok("lookup_defs", {"category": "buildings", "query": "shelf"})
        assert buildings.get("count", 0) > 0, f"buildings query=shelf found nothing: {buildings}"
        bad = exec_tool("lookup_defs", {"category": "jobs"})
        assert bad.get("ok") is False and "allowed:" in (bad.get("error") or ""), \
            f"category outside whitelist not rejected: {bad}"
        res = exec_tool("set_research_target", {"project_def": "Autodor"})
        assert res.get("ok") is False, f"broken def unexpectedly accepted: {res}"
        assert "not found" in (res.get("error") or ""), f"unexpected error: {res}"
        dym = res.get("did_you_mean")
        assert isinstance(dym, list) and dym and "Autodoors" in dym, \
            f"did_you_mean missing/wrong for 'Autodor': {res}"
        return f"recipes/metal={recipes['count']}, buildings/shelf={buildings['count']}, jobs rejected, did_you_mean={dym}"
    results.append(run_check("lookup_defs categories + did_you_mean on broken def", check_lookup))

    print("== 15. overview signals (needs, threats, farm, weather, clock, scan_ore, alerts) ==", flush=True)
    def check_overview_signals():
        raw_needs = json.dumps(exec_ok("get_colony_needs"), ensure_ascii=False)
        assert len(raw_needs.encode("utf-8")) < 2048, f"needs payload {len(raw_needs.encode('utf-8'))} bytes >= 2048"
        assert any(k in raw_needs for k in ("food", "threat", "health", "power")), \
            f"needs payload lacks threat signals: {raw_needs[:200]}"

        threats_raw = json.dumps(exec_ok("get_threat_summary"), ensure_ascii=False)
        assert len(threats_raw.encode("utf-8")) < 1024, \
            f"threat payload {len(threats_raw.encode('utf-8'))} bytes >= 1KB"
        assert "hostile_lords" in threats_raw and "incoming_incidents" in threats_raw, threats_raw[:200]

        farm = exec_ok("get_farming_overview")
        assert "zones" in farm and "patches" in farm and "colony" in farm and "climate" in farm, f"farm fields missing: {farm}"

        weather = exec_ok("get_weather")
        assert "outdoor_temp_c" in weather and "weather" in weather, f"weather fields missing: {weather}"

        clock = exec_ok("get_game_clock")
        assert clock.get("date") and clock.get("season") and clock.get("year"), f"clock fields missing: {clock}"

        goals_tool = exec_ok("get_goals")
        assert "goals" in goals_tool and "colony_enabled" in goals_tool, f"goals tool fields missing: {goals_tool}"

        goals_http = http("GET", "/api/v1/goals", timeout=5)["data"]
        assert "goals" in goals_http and "colony_enabled" in goals_http, f"goals http fields missing: {goals_http}"

        summary = exec_ok("get_colony_summary")
        cx = summary.get("pawns", [{}])[0].get("x", 125)
        cz = summary.get("pawns", [{}])[0].get("z", 125)
        ore = exec_ok("scan_ore", {"point": {"x": cx, "z": cz}, "radius": 30})
        assert "ores" in ore and "scanned_cells" in ore, f"scan_ore fields missing: {ore}"
        bad = exec_tool("scan_ore", {})
        assert bad.get("ok") is False, f"scan_ore without point/rect accepted: {bad}"

        first = exec_ok("get_colony_alerts")
        if WORLD_STARTED_BY_SUITE:
            assert first.get("first_call") is True, f"first call not marked first_call: {first}"
        else:
            # first_call:true requires the world to have been raised by THIS run. If the game
            # was already loaded (someone else's world or the previous run's world in the same process),
            # the get_colony_alerts ring state is preheated by previous calls, and
            # first_call:false is correct production behavior, not a regression (live
            # 2026-11-08: the suite's second run on the same world gave first_call:false at step
            # 15). The guaranteed first_call:true check stays at step 34b, where the world
            # is raised by the run.
            assert isinstance(first.get("first_call"), bool), f"first_call field missing: {first}"
            assert isinstance(first.get("resolved", []), list), f"resolved not a list: {first}"
        assert "alerts" in first and "resolved" in first, f"diff fields missing: {list(first)}"
        keys1 = {a["alert_key"] for a in first["alerts"]}
        second = exec_ok("get_colony_alerts")
        assert second.get("first_call") is not True, "second call still first_call"
        keys2 = {a["alert_key"] for a in second["alerts"]}
        assert not [a for a in second["alerts"] if a.get("new")], \
            f"immediate second call reports new alerts: {second['alerts'][:3]}"
        assert second.get("resolved") == [], f"immediate second call reports resolved: {second['resolved']}"
        assert keys1 == keys2, f"alert keys unstable between calls: {keys1 ^ keys2}"
        assert all(("alert_key" in a and "priority" in a and "source" in a) for a in first["alerts"]), \
            f"alert record fields missing: {first['alerts'][:2]}"

        return (f"needs {len(raw_needs.encode('utf-8'))}B, threats {len(threats_raw.encode('utf-8'))}B, "
                f"weather={weather.get('weather')}, clock={clock.get('date')}, "
                f"alerts={len(keys1)}, ore defs={len(ore['ores'])}")
    results.append(run_check("overview signals: threats, farm, weather, clock, scan_ore, needs, alerts diff", check_overview_signals))

    print("== 16. chat scenario: overview triage (alerts, needs, threats) ==", flush=True)
    marker_overview = utc_marker()
    def check_chat_overview():
        prompt = "Is the colony ok? What is urgent right now?"
        reply = chat(prompt)
        calls = logs_since(marker_overview)
        used = {c.get("tool") for c in tool_calls(calls, "get_colony_alerts")
                + tool_calls(calls, "get_colony_needs") + tool_calls(calls, "get_threat_summary")}
        if len(used) < 2 or "iteration limit" in reply.lower() or "\u0434\u043e\u0441\u0442\u0438\u0433\u043d\u0443\u0442 \u043b\u0438\u043c\u0438\u0442 \u0438\u0442\u0435\u0440\u0430\u0446\u0438\u0439" in reply.lower():
            reply = chat("Is the colony ok? What is urgent right now? Use the alerts and needs tools.")
            calls = logs_since(marker_overview)
            used = {c.get("tool") for c in tool_calls(calls, "get_colony_alerts")
                    + tool_calls(calls, "get_colony_needs") + tool_calls(calls, "get_threat_summary")}
        assert len(used) >= 2, f"agent used fewer than 2 overview tools: {used}"
        assert_no_iteration_limit(reply)
        return f"reply={reply[:60]!r}, overview tools used: {sorted(used)}"
    results.append(run_check("chat scenario pulls alerts/needs/threats", check_chat_overview))

    print("== 17. shared chat history & logs round-trip ==", flush=True)
    def check_overview_history_and_logs():
        messages = http("GET", "/api/v1/chat/history?limit=200", timeout=10)["data"]["messages"]
        assert messages, "history is empty after overview chat round-trip"
        users = [m for m in messages if m.get("role") == "user"]
        assistants = [m for m in messages if m.get("role") == "assistant"]
        assert users, f"no user entry in history: {messages[-3:]}"
        assert assistants, f"no assistant entry in history: {messages[-3:]}"
        assert any(("colony" in (u.get("content") or "").lower() or "urgent" in (u.get("content") or "").lower()) for u in users), \
            f"overview user message missing from history: {users[-3:]}"

        entries = logs_since(marker_overview)
        calls = [c for c in entries if c.get("kind") == "tool_call" and c.get("tool") in ("get_colony_alerts", "get_colony_needs", "get_threat_summary")]
        assert calls, f"no overview tool_call in /logs since {marker_overview}"
        ok_calls = [c for c in calls if c.get("status") == "ok"]
        assert ok_calls, f"overview tool calls all failed: {calls}"
        return f"history has {len(messages)} msgs ({len(users)} user, {len(assistants)} asst), /logs has {len(ok_calls)} ok overview calls"
    results.append(run_check("shared /chat/history and /logs show overview round-trip", check_overview_history_and_logs))

    # Shared state for production / build / storage tests
    it6 = {}

    print("== 18. worktables & bills lifecycle ==", flush=True)
    def check_worktables_and_bills():
        tables = exec_ok("list_work_tables").get("work_tables", [])
        if not tables:
            res_nobill = exec_tool("add_bill", {"work_table_def": "TableMachining",
                                                 "bill_def": "Make_BoltScrew"})
            assert res_nobill.get("ok") is False and "no work table of def" in (res_nobill.get("error") or ""), \
                f"expected 'no work table of def' failure, got: {res_nobill}"

        if not cheat_mode():
            return "devquick add_bill check ok (cheats disabled)"

        summary = exec_ok("get_colony_summary")
        p0 = summary["pawns"][0]
        cx, cz = p0["x"], p0["z"]
        scan = exec_ok("scan_area", {"center": {"x": cx, "z": cz}, "radius": 14})
        rows, rad = scan["grid"], scan["radius"]
        cands = []
        for ri, row in enumerate(rows):
            for ci, ch in enumerate(row):
                if ch != ".":
                    continue
                x, z = cx - rad + ci, cz + rad - ri
                dist = abs(x - cx) + abs(z - cz)
                if dist < 8:
                    continue
                cands.append((dist, x, z))
        cands.sort()

        solar_offsets = (
            (3, 0), (-3, 0), (4, 0), (-4, 0), (3, 2), (3, -2), (-3, 2), (-3, -2),
            (0, 4), (0, -4), (2, 3), (2, -3), (-2, 3), (-2, -3),
            (4, 2), (4, -2), (-4, 2), (-4, -2)
        )
        spot = None
        for _, x, z in cands:
            chk = exec_ok("check_build_site", {"blueprint_def": "TableMachining",
                                               "point": {"x": x, "z": z}})
            if not chk.get("buildable"):
                continue
            if any(exec_ok("check_build_site", {"blueprint_def": "SolarGenerator",
                                                "point": {"x": x + dx, "z": z + dz}}).get("buildable")
                   for dx, dz in solar_offsets):
                spot = {"x": x, "z": z}
                break
        assert spot is not None, f"no free cell near ({cx},{cz}) for TableMachining with solar room"

        res_b = exec_tool("cheat_build", {"def": "TableMachining", "point": spot})
        assert res_b.get("ok") is True, f"cheat_build failed: {res_b}"
        bdata = res_b.get("data", {})
        assert bdata.get("building_id"), f"no building_id in cheat_build: {res_b}"
        it6["wt_id"] = bdata["building_id"]
        it6["wt_spot"] = (bdata["x"], bdata["z"])

        tables_after = exec_ok("list_work_tables")["work_tables"]
        me_table = [t for t in tables_after if t["building_id"] == bdata["building_id"]]
        assert me_table and me_table[0]["def_name"] == "TableMachining", \
            f"machining table not visible in list_work_tables: {tables_after}"

        wx, wz = it6["wt_spot"]
        spawn_res = exec_tool("spawn_thing", {"def": "Steel", "count": 30, "point": {"x": wx, "z": wz}})
        assert spawn_res.get("ok") is True, f"spawn_thing failed: {spawn_res}"

        res_add = exec_ok("add_bill", {"work_table_def": "TableMachining",
                                       "bill_def": "Make_Shell_Smoke", "count": 1})
        # add_bill picks the table by work_table_def (building_id is not in the schema), and by this
        # moment a second TableMachining may already stand in the world (starting caravan/LLM scenarios).
        # We check the honest read-back: our bill hangs on the chosen table.
        chosen = [t for t in exec_ok("list_work_tables")["work_tables"]
                  if t["building_id"] == res_add.get("building_id")]
        assert chosen and chosen[0]["def_name"] == "TableMachining", \
            f"add_bill picked a non-machining table: {res_add} / {chosen}"
        bills = (chosen[0].get("bills") or [])
        assert any(b.get("bill_id") == res_add.get("bill_id") or
                   b.get("recipe_def") == "Make_Shell_Smoke" for b in bills), \
            f"bill not visible in list_work_tables read-back: {chosen[0]}"
        it6["bill_table_id"] = res_add.get("building_id")
        bill_id = res_add.get("bill_id")
        assert isinstance(bill_id, int) and bill_id >= 0, f"add_bill returned no bill_id: {res_add}"
        it6["bill_id"] = bill_id

        tables_read = exec_ok("list_work_tables")["work_tables"]
        me_bills = [t for t in tables_read if t["building_id"] == it6["wt_id"]][0]["bills"]
        assert any(b.get("bill_id") == bill_id for b in me_bills), f"bill {bill_id} not visible in read-back: {me_bills}"

        upd = exec_ok("update_bill", {"bill_id": bill_id, "count": 5})
        assert upd.get("count") == 5, f"update_bill read-back wrong: {upd}"
        bad_repeat = exec_tool("update_bill", {"bill_id": bill_id, "repeat_mode": "sometimes"})
        assert bad_repeat.get("ok") is False and "allowed: count, target, forever" in (bad_repeat.get("error") or ""), \
            f"bad repeat_mode not rejected: {bad_repeat}"

        sus = exec_ok("suspend_bill", {"bill_id": bill_id, "suspended": True})
        assert sus.get("suspended") is True, f"suspend read-back wrong: {sus}"
        uns = exec_ok("suspend_bill", {"bill_id": bill_id, "suspended": False})
        assert uns.get("suspended") is False, f"unsuspend read-back wrong: {uns}"

        exec_ok("add_bill", {"work_table_def": "TableMachining",
                             "bill_def": "Make_Shell_HighExplosive", "count": 1})
        reo = exec_ok("reorder_bill", {"bill_id": bill_id, "direction": "top"})
        assert reo.get("bill_index") == 0, f"reorder top failed: {reo}"
        exec_ok("reorder_bill", {"bill_id": bill_id, "direction": "down"})
        exec_ok("reorder_bill", {"bill_id": bill_id, "direction": "up"})
        exec_ok("reorder_bill", {"bill_id": bill_id, "direction": "bottom"})
        bad_dir = exec_tool("reorder_bill", {"bill_id": bill_id, "direction": "sideways"})
        assert bad_dir.get("ok") is False and "allowed: up, down, top, bottom" in (bad_dir.get("error") or ""), \
            f"bad direction not rejected: {bad_dir}"

        rem = exec_ok("remove_bill", {"bill_id": bill_id})
        assert rem.get("removed") is True and rem.get("work_table_id") == it6["wt_id"], f"remove_bill wrong: {rem}"
        tables_post = exec_ok("list_work_tables")["work_tables"]
        bills_post = [t for t in tables_post if t["building_id"] == it6["wt_id"]][0]["bills"]
        assert not any(b.get("bill_id") == bill_id for b in bills_post), \
            f"bill {bill_id} still present in table bills: {bills_post}"
        rem_again = exec_tool("remove_bill", {"bill_id": bill_id})
        assert rem_again.get("ok") is False, f"removed bill was re-removed: {rem_again}"

        exec_ok("add_bill", {"work_table_def": "TableMachining",
                             "bill_def": "Make_Shell_Smoke", "count": 1})
        dry = exec_ok("clear_table_bills", {"work_table_id": it6["wt_id"]})
        assert dry.get("dry_run") is True and dry.get("would_remove") == 2, f"dry_run wrong: {dry}"
        default_dry = exec_ok("clear_table_bills", {"work_table_id": it6["wt_id"]})
        assert default_dry.get("dry_run") is True, f"default dry wrong: {default_dry}"
        real = exec_ok("clear_table_bills", {"work_table_id": it6["wt_id"], "dry_run": False})
        assert real.get("dry_run") is False and real.get("removed") == 2, f"execute wrong: {real}"
        bills_cleared = [t for t in exec_ok("list_work_tables")["work_tables"] if t["building_id"] == it6["wt_id"]][0]["bills"]
        assert bills_cleared == [], f"bills remain after execute: {bills_cleared}"

        return "table built, add/update/suspend/reorder/remove bills ok, clear_table_bills dry+execute ok"
    results.append(run_check("worktable build, bills lifecycle (add/update/suspend/reorder/remove), and clear_table_bills", check_worktables_and_bills))

    print("== 19. check_build_site & place_blueprint stuff guard ==", flush=True)
    def find_spot(centers, probe_def, radii=(10, 16), min_dist=6):
        """In a randomly generated world the map may be all rocks/water:
        we look for a suitable cell around SEVERAL anchors and with two radii,
        otherwise the step is honestly skipped (SkipCheck) instead of pretending to be green."""
        tried = []
        for (cx, cz) in centers:
            for rr in radii:
                tried.append(f"({cx},{cz}) r={rr}")
                try:
                    return free_cell_near(cx, cz, r=rr, avoid=[(cx, cz)],
                                          probe_def=probe_def, min_dist=min_dist)
                except AssertionError:
                    continue
        raise SkipCheck(f"none of the {len(tried)} positions has a cell suitable for "
                        f"{probe_def} (the world is occupied by rocks/water/buildings): {', '.join(tried[:6])}")

    def check_build_and_blueprint_guard():
        if not cheat_mode():
            return "skipped (enable_cheats=false)"
        wx, wz = it6.get("wt_spot", (125, 125))
        centers = [(wx, wz)]
        try:
            centers += [(p["x"], p["z"]) for p in exec_ok("get_colony_summary").get("pawns", [])[:3]]
        except Exception:  # noqa: BLE001
            pass
        spot = find_spot(centers, "Wall", radii=(10, 16), min_dist=8)

        free = exec_ok("check_build_site", {"blueprint_def": "Wall", "point": spot})
        assert free.get("buildable") is True, f"free cell not buildable: {free}"

        placed = exec_ok("place_blueprint", {"def_name": "Wall", "x": spot["x"], "z": spot["z"]})
        assert placed.get("placed") is True, f"wall blueprint not placed: {placed}"

        occ = exec_ok("check_build_site", {"blueprint_def": "Wall", "point": spot})
        assert occ.get("buildable") is False, f"occupied cell still buildable: {occ}"
        assert occ.get("reasons"), f"no reasons for occupied cell: {occ}"

        wt = exec_ok("check_build_site", {"blueprint_def": "Wall", "point": {"x": wx, "z": wz}})
        assert wt.get("buildable") is False, f"worktable cell buildable: {wt}"
        bad = exec_tool("check_build_site", {"blueprint_def": "Wal", "point": spot})
        assert bad.get("ok") is False and "did_you_mean" in bad, f"bad def not helped: {bad}"
        nopt = exec_tool("check_build_site", {"blueprint_def": "Wall"})
        assert nopt.get("ok") is False and "point or rect" in (nopt.get("error") or ""), \
            f"missing point/rect not rejected: {nopt}"

        summary = exec_ok("get_colony_summary")
        p0 = summary["pawns"][0]
        solar_centers = [(p["x"], p["z"]) for p in summary["pawns"][:4]] + [(wx, wz)]
        spot_solar = find_spot(solar_centers, "SolarGenerator", radii=(14, 20), min_dist=6)
        res_solar = exec_tool("place_blueprint", {"def_name": "SolarGenerator", "stuff_def_name": "WoodLog",
                                                  "x": spot_solar["x"], "z": spot_solar["z"]})
        assert res_solar.get("ok") is True, f"place_blueprint SolarGenerator failed: {res_solar}"
        d_solar = res_solar.get("data") or {}
        assert d_solar.get("placed") is True, f"SolarGenerator not placed: {d_solar}"
        warning_solar = d_solar.get("warning") or ""
        assert "stuff_ignored" in warning_solar and "SolarGenerator" in warning_solar, \
            f"expected stuff_ignored warning for SolarGenerator, got: {d_solar}"

        actual_solar = d_solar.get("moved_to") or spot_solar
        avoid_cells = [(spot_solar["x"], spot_solar["z"]), (actual_solar["x"], actual_solar["z"])]
        spot_wall = free_cell_near(p0["x"], p0["z"], probe_def="Wall", min_dist=6, avoid=avoid_cells)
        res_wall = exec_tool("place_blueprint", {"def_name": "Wall", "stuff_def_name": "WoodLog",
                                                 "x": spot_wall["x"], "z": spot_wall["z"]})
        assert res_wall.get("ok") is True, f"Wall+WoodLog place failed: {res_wall}"
        d_wall = res_wall.get("data") or {}
        assert d_wall.get("placed") is True, f"Wall not placed: {d_wall}"
        # The cell may land in a farm/stockpile created by LLM scenarios of this same
        # run: the "crosses a farm" warning is a legitimate honest mod hint,
        # not a regression. Other warnings (about material/overlap by things) — still FAIL.
        warn_wall = d_wall.get("warning") or ""
        assert (not warn_wall) or ("\u043f\u0435\u0440\u0435\u0441\u0435\u043a\u0430\u0435\u0442" in warn_wall) or ("crosses" in warn_wall.lower()), \
            f"unexpected warning on Wall+WoodLog: {d_wall.get('warning')}"

        spot_bed = free_cell_near(p0["x"], p0["z"], probe_def="Bedroll", min_dist=6,
                                  avoid=avoid_cells + [(spot_wall["x"], spot_wall["z"])])
        res_bed = exec_tool("place_blueprint", {"def_name": "Bedroll", "stuff_def_name": "Cloth",
                                                "x": spot_bed["x"], "z": spot_bed["z"]})
        assert res_bed.get("ok") is True, f"Bedroll+Cloth place failed: {res_bed}"
        d_bed = res_bed.get("data") or {}
        assert d_bed.get("placed") is True, f"Bedroll not placed: {d_bed}"
        warn_bed = d_bed.get("warning") or ""
        assert (not warn_bed) or ("\u043f\u0435\u0440\u0435\u0441\u0435\u043a\u0430\u0435\u0442" in warn_bed) or ("crosses" in warn_bed.lower()), \
            f"unexpected warning on Bedroll+Cloth: {d_bed.get('warning')}"

        return "check_build_site free/occ/table ok, stuff guard SolarGenerator warning + Wall/Bedroll valid"
    results.append(run_check("check_build_site free vs occupied and place_blueprint stuff guard", check_build_and_blueprint_guard))

    print("== 20. storage fill & power toggle read-backs ==", flush=True)
    def check_storage_power():
        if not cheat_mode():
            return "skipped (enable_cheats=false)"
        created, zone_id, spot = None, None, None
        # The map is random: a 4x4 rect may lie on rocks (skipped_incompatible), and then
        # the stockpile comes out 1 cell — this is not a mod regression but world generation. The anchor is the colony,
        # not a fixed (60,60): the map size and base position in devquick are random.
        try:
            sm = exec_ok("get_colony_summary")
            ax, az = sm["pawns"][0]["x"], sm["pawns"][0]["z"]
        except Exception:  # noqa: BLE001
            ax, az = 60, 60
        for off in ((0, 0), (12, 0), (0, 12), (12, 12), (-12, 0), (0, -12), (24, 24), (-24, -24)):
            x, z = ax + off[0], az + off[1]
            attempt = exec_tool("create_stockpile", {"point_a": {"x": x, "z": z},
                                                     "point_b": {"x": x + 3, "z": z + 3}, "priority": 1})
            data = attempt.get("data") or {}
            if attempt.get("ok") is True and data.get("area", 0) >= 4:
                created, zone_id, spot = data, data["zone_id"], (x, z)
                break
            if attempt.get("ok") is True and data.get("zone_id") is not None:
                exec_tool("delete_zone", {"zone_id": data["zone_id"]})
        if created is None:
            raise SkipCheck(f"none of the 8 4x4 rectangles around the colony ({ax},{az}) has an area>=4 spot "
                            "(the whole world is occupied by rocks/water/buildings)")
        before = exec_ok("get_storage_status")
        z0 = [s for s in before["stockpiles"] if s["zone_id"] == zone_id]
        assert z0, f"zone {zone_id} missing in get_storage_status: {before}"
        assert z0[0]["cells_total"] == created["area"], f"fresh stockpile cells_total wrong: {z0[0]}"
        base_occ = z0[0]["cells_occupied"]
        sp_res = exec_tool("spawn_thing", {"def": "Steel", "count": 10, "point": zone_center_of(zone_id)})
        assert sp_res.get("ok") is True, f"spawn_thing failed: {sp_res}"
        deadline = time.time() + 90
        grown = None
        while time.time() < deadline:
            st = exec_ok("get_storage_status")
            z1 = [s for s in st["stockpiles"] if s["zone_id"] == zone_id][0]
            if z1["cells_occupied"] > base_occ:
                grown = z1
                break
            time.sleep(5)
        assert grown, f"stockpile occupancy never grew (baseline {base_occ}): {before}"
        assert grown.get("no_space") is False and grown["cells_free"] == \
            grown["cells_total"] - grown["cells_occupied"] - grown.get("cells_blocked", 0), \
            f"occupancy math wrong: {grown}"

        wx, wz = it6["wt_spot"]
        gen_spot = None
        cands = [(wx + dx, wz + dz) for dx, dz in
                 ((3, 0), (-3, 0), (4, 0), (-4, 0), (3, 2), (3, -2), (-3, 2), (-3, -2), (0, 4), (0, -4),
                  (2, 3), (2, -3), (-2, 3), (-2, -3), (4, 2), (4, -2), (-4, 2), (-4, -2))]
        deadline29 = time.time() + 60
        last_blocking = {}
        while time.time() < deadline29 and gen_spot is None:
            last_blocking = {}
            for cand in cands:
                chk = exec_ok("check_build_site", {"blueprint_def": "SolarGenerator",
                                                   "point": {"x": cand[0], "z": cand[1]}})
                if chk.get("buildable"):
                    gen_spot = {"x": cand[0], "z": cand[1]}
                    break
                last_blocking[cand] = chk.get("blocking_things")
            if gen_spot is None:
                time.sleep(10)
        if gen_spot is None:
            # Random terrain: the 4-cell ring around the table may hold rocks
            # (Sandstone). The criterion is the same (check_build_site buildable=true), just
            # a larger radius — otherwise the step depends on the map seed.
            for probe_r in (14, 20):
                try:
                    gen_spot = free_cell_near(wx, wz, r=probe_r, probe_def="SolarGenerator", min_dist=4)
                    break
                except AssertionError:
                    continue
        assert gen_spot, f"no buildable solar spot near ({wx},{wz}); last: {last_blocking}"

        gen_res = exec_tool("cheat_build", {"def": "SolarGenerator", "point": gen_spot})
        assert gen_res.get("ok") is True, f"cheat_build SolarGenerator failed: {gen_res}"
        gen_id = gen_res.get("data", {})["building_id"]
        deadline = time.time() + 90
        on = None
        ps = {}
        while time.time() < deadline:
            ps = exec_ok("get_power_status")
            assert len(json.dumps(ps).encode()) < 1024, f"power payload >= 1KB: {ps}"
            if ps.get("output_watts", 0) > 0 and ps.get("draw_watts", 0) >= 300:
                on = ps
                break
            time.sleep(5)
        assert on, f"solar never produced / table never powered in get_power_status (last: {ps})"
        assert any(g.get("def_name") == "SolarGenerator" for g in on.get("generators", [])), \
            f"solar missing from generators list: {on}"

        exec_ok("toggle_power", {"building_id": it6["wt_id"], "on": False})
        off = exec_ok("get_power_status")
        assert off.get("draw_watts", 9999) < on["draw_watts"] - 100, \
            f"draw did not drop after flicking table off: on={on['draw_watts']} off={off.get('draw_watts')}"
        exec_ok("toggle_power", {"building_id": it6["wt_id"], "on": True})
        deadline = time.time() + 60
        back = {}
        while time.time() < deadline:
            back = exec_ok("get_power_status")
            if back.get("draw_watts", 0) >= 300:
                break
            time.sleep(5)
        assert back.get("draw_watts", 0) >= 300, f"draw did not return after flick on: {back}"
        neg = exec_tool("toggle_power", {"building_id": gen_id, "on": False})
        assert neg.get("ok") is False and "flickable" in (neg.get("error") or ""), \
            f"solar (not flickable) was not rejected: {neg}"
        bad = exec_tool("toggle_power", {"building_id": 999999, "on": True})
        assert bad.get("ok") is False, f"bogus building accepted: {bad}"

        return (f"stockpile {zone_id}: 0->{grown['cells_occupied']} cells occupied; "
                f"solar {gen_id} output={on['output_watts']}W draw={on['draw_watts']}W -> "
                f"table off draw={off.get('draw_watts')}W -> on draw={back.get('draw_watts')}W; "
                f"solar toggle rejected (no flickable)")
    results.append(run_check("get_storage_status fill + toggle_power/get_power_status", check_storage_power))

    print("== 21. pawn controls (schedule, batch priority, draft, bed, equip) ==", flush=True)
    def check_pawn_controls():
        summary = exec_ok("get_colony_summary")
        pawns = summary["pawns"]
        p0 = pawns[0]

        res_tt = exec_ok("set_time_assignment", {"pawn_id": p0["id"], "hour": 22, "assignment_def": "Sleep"})
        assert res_tt.get("assignment_def") == "Sleep" and res_tt.get("timetable", {}).get("22") == "Sleep"
        res_tt2 = exec_ok("set_time_assignment", {"pawn_id": p0["id"], "hour": 22, "assignment_def": "Sleep"})
        assert res_tt2["timetable"].get("22") == "Sleep"
        bad_tt = exec_tool("set_time_assignment", {"pawn_id": p0["id"], "hour": 25, "assignment_def": "Sleep"})
        assert bad_tt.get("ok") is False and "0 and 23" in (bad_tt.get("error") or "")
        bogus_tt = exec_tool("set_time_assignment", {"pawn_id": p0["id"], "hour": 8, "assignment_def": "Nope"})
        assert bogus_tt.get("ok") is False and "allowed:" in (bogus_tt.get("error") or "")

        ids = [p["id"] for p in pawns]
        assert len(ids) >= 3, f"devquick must have 3 colonists: {ids}"
        wt = exec_ok("lookup_defs", {"category": "worktags", "limit": 60})
        valid_tags = [d.get("def_name") for d in wt.get("defs", [])
                      if d.get("def_name")] or ["Cleaning", "Hauling", "Cooking"]
        res_batch, tag = None, None
        last_r = None
        for candidate in valid_tags:
            r = exec_tool("set_work_priority_batch", {"pawn_ids": ids,
                                                      "priorities": {candidate: 1}})
            last_r = r
            if r.get("ok") is not True:
                continue
            if r.get("data", {}).get("ok_count") == len(ids):
                res_batch, tag = r["data"], candidate
                break
        assert res_batch, f"no work tag worked for all pawns; last: {last_r}"
        assert res_batch.get("error_count") == 0, f"batch priority failed: {res_batch}"
        summary_batch = exec_ok("get_colony_summary")
        for pid in ids:
            p_match = [p for p in summary_batch["pawns"] if p["id"] == pid][0]
            assert p_match.get("work_priorities", {}).get(tag) == 1, \
                f"{tag}=1 missing on pawn {pid}: {p_match.get('work_priorities')}"
        bad_batch = exec_tool("set_work_priority_batch", {"pawn_ids": [999999], "priorities": {tag: 1}})
        assert bad_batch.get("ok") is True and bad_batch.get("data", {}).get("error_count") == 1, \
            f"expected error_count=1 for bogus pawn: {bad_batch}"
        bad_prio = exec_tool("set_work_priority_batch", {"pawn_ids": ids[:1], "priorities": {"Nope": 1}})
        assert bad_prio.get("ok") is False and "valid tags:" in (bad_prio.get("error") or "")

        on_draft = exec_ok("draft_pawn", {"pawn_id": p0["id"], "drafted": True})
        assert on_draft.get("drafted") is True
        pawns_draft = exec_ok("get_pawns", {"kind": "colonists"})["pawns"]
        assert [p for p in pawns_draft if p["id"] == p0["id"]][0].get("drafted") is True
        off_draft = exec_ok("draft_pawn", {"pawn_id": p0["id"], "drafted": False})
        assert off_draft.get("drafted") is False
        pawns_undraft = exec_ok("get_pawns", {"kind": "colonists"})["pawns"]
        assert [p for p in pawns_undraft if p["id"] == p0["id"]][0].get("drafted") is False
        bad_kill = exec_tool("draft_pawn", {"pawn_id": p0["id"], "drafted": True, "kill": True})
        assert bad_kill.get("ok") is False

        if not cheat_mode():
            return "time assignment, batch priority, draft ok (cheats disabled)"

        spot_bed = free_cell_near(p0["x"], p0["z"], probe_def="Bed")
        bed_res = exec_tool("cheat_build", {"def": "Bed", "point": spot_bed})
        assert bed_res.get("ok") is True and bed_res.get("data", {}).get("building_id")
        deadline = time.time() + 150
        attempts, last_err, pawn_idx = 0, None, 0
        bed_walked = False
        while time.time() < deadline:
            pawn_cur = pawns[pawn_idx % len(pawns)]
            cur = [p for p in exec_ok("get_colony_summary")["pawns"] if p["id"] == pawn_cur["id"]][0]
            start = (cur["x"], cur["z"])
            res_bed = exec_tool("order_pawn", {"pawn_id": cur["id"], "kind": "rest_in_bed"})
            attempts += 1
            if res_bed.get("ok") is not True:
                last_err = res_bed.get("error")
                pawn_idx += 1
                time.sleep(3)
                continue
            assert res_bed["data"].get("bed_id"), f"rest_in_bed returned no bed_id: {res_bed}"
            poll_deadline = time.time() + 25
            while time.time() < poll_deadline:
                me_bed = [p for p in exec_ok("get_colony_summary")["pawns"] if p["id"] == cur["id"]][0]
                if (me_bed["x"], me_bed["z"]) != start:
                    bed_walked = True
                    break
                time.sleep(3)
            if bed_walked:
                break
            pawn_idx += 1
        assert bed_walked, f"no colonist walked to a bed via rest_in_bed within 150s: {last_err}"

        spawn_shirt = exec_tool("spawn_thing", {"def": "Apparel_BasicShirt", "count": 1,
                                                "point": {"x": p0["x"], "z": p0["z"]}})
        assert spawn_shirt.get("ok") is True and spawn_shirt.get("data", {}).get("spawned", 0) >= 1

        deadline_equip = time.time() + 120
        pawn_idx, last_err = 0, None
        while time.time() < deadline_equip:
            pawn_equip = pawns[pawn_idx % len(pawns)]
            res_eq = exec_tool("order_pawn", {"pawn_id": pawn_equip["id"], "kind": "equip",
                                              "item_def": "Apparel_BasicShirt"})
            if res_eq.get("ok") is True:
                break
            last_err = res_eq.get("error")
            pawn_idx += 1
            time.sleep(3)
        else:
            raise AssertionError(f"no colonist accepted equip order within 120s: {last_err}")
        assert res_eq["data"].get("job_def") == "Wear" and res_eq["data"].get("item_def") == "Apparel_BasicShirt"

        poll_eq_deadline = time.time() + 90
        last_inv = None
        shirt_equipped = False
        while time.time() < poll_eq_deadline:
            after_inv = exec_ok("get_pawn_inventory", {"pawn_id": pawn_equip["id"]})
            if any("Apparel_BasicShirt" in s for s in after_inv.get("worn", []) + after_inv.get("inventory", [])):
                shirt_equipped = True
                break
            last_inv = after_inv
            time.sleep(5)
        assert shirt_equipped, f"Apparel_BasicShirt never appeared on pawn after 90s: {last_inv}"

        return "timetable Sleep@22, batch priority Cleaning=1, draft true/false, rest_in_bed walk, equip shirt read-backs all ok"
    results.append(run_check("pawn controls: time assignment, batch priority, draft, rest_in_bed, and equip read-backs", check_pawn_controls))

    print("== 22. conversations API & context budget ==", flush=True)
    def check_conversations_and_budget():
        convs = http("GET", "/api/v1/conversations")["data"]["conversations"]
        assert len(convs) >= 1, f"expected at least 1 conversation, got {len(convs)}"
        active_a = next((c for c in convs if c.get("is_active")), None)
        assert active_a is not None, f"no active conversation in {convs}"
        conv_a_id = active_a["id"]

        created_b = http("POST", "/api/v1/conversations", {"title": "Smoke Conv B"})["data"]
        conv_b_id = created_b.get("id")
        assert conv_b_id and created_b.get("is_active") is True

        convs_after_b = http("GET", "/api/v1/conversations")["data"]["conversations"]
        b_in_list = next((c for c in convs_after_b if c.get("id") == conv_b_id), None)
        assert b_in_list is not None and b_in_list.get("is_active") is True

        sel_res = http("POST", "/api/v1/conversations/select", {"id": conv_a_id})["data"]
        assert sel_res.get("selected") == conv_a_id
        convs_after_sel = http("GET", "/api/v1/conversations")["data"]["conversations"]
        a_in_list = next((c for c in convs_after_sel if c.get("id") == conv_a_id), None)
        assert a_in_list is not None and a_in_list.get("is_active") is True

        rename_res = http("POST", "/api/v1/conversations/rename", {"id": conv_b_id, "title": "Smoke Renamed B"})["data"]
        assert rename_res.get("renamed") == conv_b_id and rename_res.get("title") == "Smoke Renamed B"

        del_res = http("DELETE", f"/api/v1/conversations?id={conv_b_id}")["data"]
        assert del_res.get("deleted") == conv_b_id and del_res.get("active")
        convs_after_del = http("GET", "/api/v1/conversations")["data"]["conversations"]
        assert not any(c.get("id") == conv_b_id for c in convs_after_del)

        conv_hist_a = http("POST", "/api/v1/conversations", {"title": "Smoke Hist A"})["data"]["id"]
        conv_hist_b = http("POST", "/api/v1/conversations", {"title": "Smoke Hist B"})["data"]["id"]
        chat("Remember the number 4111. Reply with OK.", conversation_id=conv_hist_a)
        chat("Remember the number 9999. Reply with OK.", conversation_id=conv_hist_b)

        hist_a = http("GET", f"/api/v1/chat/history?conversation_id={conv_hist_a}&limit=50")["data"]["messages"]
        texts_a = [m.get("content") or "" for m in hist_a if m.get("role") in ("user", "assistant")]
        assert any("4111" in t for t in texts_a) and not any("9999" in t for t in texts_a), f"leak in A: {texts_a}"

        hist_b = http("GET", f"/api/v1/chat/history?conversation_id={conv_hist_b}&limit=50")["data"]["messages"]
        texts_b = [m.get("content") or "" for m in hist_b if m.get("role") in ("user", "assistant")]
        assert any("9999" in t for t in texts_b) and not any("4111" in t for t in texts_b), f"leak in B: {texts_b}"

        health = http("GET", "/api/v1/health")["data"]
        limit_kchars = health.get("settings", {}).get("context_limit_kchars", 124)
        expected_limit = limit_kchars * 1000
        assert health.get("context_limit") == expected_limit, f"context_limit mismatch: {health.get('context_limit')}"

        hist_before = http("GET", f"/api/v1/chat/history?conversation_id={conv_hist_a}&limit=50")["data"]
        initial_used = hist_before.get("context_used", 0)
        initial_msgs_count = len(hist_before.get("messages", []))

        used_samples = [initial_used]
        for i in range(3):
            chat(f"Smoke budget check ping #{i + 1}. Reply with OK.", conversation_id=conv_hist_a)
            h = http("GET", f"/api/v1/chat/history?conversation_id={conv_hist_a}&limit=50")["data"]
            used_samples.append(h.get("context_used", 0))

        final_used = used_samples[-1]
        assert final_used > initial_used, f"context_used did not grow: {used_samples}"
        assert final_used <= expected_limit, f"context_used {final_used} exceeded limit {expected_limit}"

        final_hist = http("GET", f"/api/v1/chat/history?conversation_id={conv_hist_a}&limit=50")["data"]["messages"]
        expected_min = initial_msgs_count + 3 * 2
        assert len(final_hist) >= expected_min, f"history messages cut: got {len(final_hist)}, expected {expected_min}"
        user_contents = [m.get("content") or "" for m in final_hist if m.get("role") == "user"]
        for i in range(3):
            assert any(f"ping #{i + 1}" in c for c in user_contents), f"ping #{i + 1} missing from history"

        return f"conversations CRUD ok, histories isolated, budget {initial_used}->{final_used}<={expected_limit}"
    results.append(run_check("conversations API lifecycle, history isolation, and context budget", check_conversations_and_budget))

    print("== 23. colony rooms suite ==", flush=True)
    def check_world_and_rooms():
        res_rooms = exec_tool("get_rooms")
        assert res_rooms.get("ok") is True, f"get_rooms failed: {res_rooms}"
        raw_rooms = json.dumps(res_rooms)
        # get_rooms budgets itself (RoomsPayloadChars=4800 + EnvelopeReserveChars=400),
        # so the live pin = the transport ceiling ToolResultBudget.MaxToolResultChars = 6000,
        # not an arbitrary 4096 (the old pin went red at 17 rooms with a valid response).
        n_rooms_bytes = len(raw_rooms.encode("utf-8"))
        assert n_rooms_bytes < 6000, f"rooms payload >= 6000B: {n_rooms_bytes} bytes"
        d_rooms = res_rooms.get("data", {})
        assert d_rooms.get("total_rooms", 0) >= 1 and len(d_rooms.get("rooms", [])) >= 1
        r0 = d_rooms["rooms"][0]
        assert "id" in r0 and "cell_count" in r0 and "temperature" in r0
        # self-budgeting contract: the counters must add up, otherwise truncation stays silent
        returned = d_rooms.get("rooms_returned", -1)
        rooms_total = d_rooms.get("rooms_total", -1)
        dropped = d_rooms.get("rooms_dropped", -1)
        assert returned == len(d_rooms["rooms"]) == d_rooms.get("count", -2), \
            f"rooms_returned {returned} != len(rooms) != count {d_rooms.get('count')}"
        assert returned + dropped == rooms_total, \
            f"rooms budget broken: {returned} + {dropped} != {rooms_total}"
        assert (d_rooms.get("rooms_truncated") is True) == (dropped > 0), \
            f"rooms_truncated {d_rooms.get('rooms_truncated')} vs dropped {dropped}"
        # unknown role -> refusal with a list of real RoomRoleDefs (no guessing)
        bad_role = exec_tool("get_rooms", {"role": "NoSuchRoomRole"})
        assert bad_role.get("ok") is False, f"unknown role accepted: {bad_role}"
        err_txt = json.dumps(bad_role, ensure_ascii=False)
        assert "Bedroom" in err_txt, f"unknown-role error lacks real defNames: {err_txt[:200]}"
        # min-beds selector: an empty response is acceptable, but the counters must add up
        nb = exec_tool("get_rooms", {"min_beds": 999})
        assert nb.get("ok") is True, f"min_beds filter failed: {nb}"
        dnb = nb.get("data", {})
        assert dnb.get("rooms", []) == [] and dnb.get("rooms_returned") == 0, f"min_beds=999 leaked rooms: {dnb}"

        return f"rooms={d_rooms['total_rooms']}"
    results.append(run_check("colony rooms suite", check_world_and_rooms))

    print("== 24. designate_area (mine, deconstruct) & set_forbidden ==", flush=True)
    def check_designate_and_forbidden():
        summary = exec_ok("get_colony_summary")
        pawns = summary.get("pawns", [])
        cx, cz = (pawns[0]["x"], pawns[0]["z"]) if pawns else (125, 125)

        ore_scan = exec_ok("scan_ore", {"point": {"x": cx, "z": cz}, "radius": 30})
        ores = ore_scan.get("ores", [])
        mine_info = "skipped (no ore)"
        if ores and ores[0].get("centroid", {}).get("x") is not None:
            c = ores[0]["centroid"]
            ox, oz = c["x"], c["z"]
            rect = {"x1": ox - 2, "z1": oz - 2, "x2": ox + 2, "z2": oz + 2}
            res1 = exec_tool("designate_area", {"kind": "mine", "rect": rect})
            assert res1.get("ok") is True and res1.get("data", {}).get("designated", 0) >= 1
            res2 = exec_tool("designate_area", {"kind": "mine", "rect": rect})
            assert res2.get("ok") is True and res2.get("data", {}).get("skipped_already", 0) >= 1
            mine_info = f"mine designated={res1['data']['designated']} repeat skipped={res2['data']['skipped_already']}"

        decon_info = "skipped (cheats disabled)"
        forbid_info = "skipped (cheats disabled)"
        if cheat_mode() and pawns:
            px, pz = pawns[0]["x"], pawns[0]["z"]
            try:
                spot = free_cell_near(px, pz, probe_def="Wall", min_dist=2)
                wx, wz = spot["x"], spot["z"]
            except Exception:
                wx, wz = px + 3, pz
            build_res = exec_tool("cheat_build", {"def": "Wall", "point": {"x": wx, "z": wz}})
            if build_res.get("ok"):
                bdata = build_res.get("data", {})
                wx, wz = bdata.get("x", wx), bdata.get("z", wz)
                rect_dec = {"x1": wx - 1, "z1": wz - 1, "x2": wx + 1, "z2": wz + 1}
                res_dry = exec_tool("designate_area", {"kind": "deconstruct", "rect": rect_dec})
                assert res_dry.get("ok") is True
                d_dry = res_dry.get("data", {})
                assert d_dry.get("dry_run") is True and d_dry.get("designated") == 0 and d_dry.get("would_designate", 0) >= 1
                res_exec = exec_tool("designate_area", {"kind": "deconstruct", "rect": rect_dec, "dry_run": False})
                assert res_exec.get("ok") is True and res_exec.get("data", {}).get("designated", 0) >= 1
                decon_info = f"deconstruct dry_run would={d_dry['would_designate']} -> exec designated={res_exec['data']['designated']}"

            spawn_res = exec_tool("spawn_thing", {"def": "Steel", "count": 5, "point": {"x": px, "z": pz}})
            if spawn_res.get("ok"):
                sp_data = spawn_res.get("data", {})
                sx, sz = sp_data.get("x", px), sp_data.get("z", pz)
                rect_forbid = {"x1": sx, "z1": sz, "x2": sx, "z2": sz}
                rf1 = exec_tool("set_forbidden", {"rect": rect_forbid, "forbidden": True})
                assert rf1.get("ok") is True and rf1.get("data", {}).get("count", 0) >= 1
                rf2 = exec_tool("set_forbidden", {"rect": rect_forbid, "forbidden": True})
                assert rf2.get("ok") is True and rf2.get("data", {}).get("skipped_already", 0) >= 1
                rf3 = exec_tool("set_forbidden", {"rect": rect_forbid, "forbidden": False})
                assert rf3.get("ok") is True and rf3.get("data", {}).get("count", 0) >= 1
                forbid_info = f"forbid={rf1['data']['count']}, skipped={rf2['data']['skipped_already']}, unforbid={rf3['data']['count']}"

        return f"{mine_info}; {decon_info}; {forbid_info}"
    results.append(run_check("designate_area (mine, deconstruct) and set_forbidden read-backs", check_designate_and_forbidden))

    print("== 26. knowledge playbooks catalog, override, guard, & editor ==", flush=True)
    def check_knowledge_suite():
        # Unconditionally restore factory seed topics into KnowledgeStore:
        res_init = http("POST", "/api/v1/dev/restore_knowledge_defaults", {}, timeout=40)
        assert res_init.get("success") is True, f"initial restore_knowledge_defaults failed: {res_init}"

        canonical = {"construction_playbook", "defense_setup", "farming_playbook", "food_security", "loadout_playbook",
                     "power_setup", "production_chain", "research_path", "survival_checklist", "winter_prep"}
        res = exec_tool("get_playbook")
        assert res.get("ok") is True, f"get_playbook failed: {res}"
        topics = res.get("data", {}).get("topics", [])
        names = {t.get("name") for t in topics}

        assert len(topics) >= 10, f"expected >=10 topics, got {len(topics)}: {topics}"
        assert canonical.issubset(names), f"canonical topics missing: {canonical - names} from {names}"

        res_wp = exec_tool("get_playbook", {"topic": "winter_prep"})
        assert res_wp.get("ok") is True, f"get_playbook winter_prep failed: {res_wp}"
        assert res_wp.get("data", {}).get("source") == "built-in", f"expected source 'built-in', got: {res_wp}"
        assert "get_farming_overview" in (res_wp.get("data", {}).get("text") or ""), f"get_farming_overview missing from text: {res_wp}"

        res_bogus = exec_tool("get_playbook", {"topic": "bogus_topic"})
        assert res_bogus.get("ok") is False, f"bogus topic should fail: {res_bogus}"
        assert "available" in (res_bogus.get("error") or "").lower(), f"expected 'available' in error: {res_bogus}"

        note_text = "CUSTOM ISLAND NOTE: our base is on an island, raids come from the north."
        res_save = exec_tool("save_knowledge", {"topic": "winter_prep", "text": note_text})
        assert res_save.get("ok") is True, f"save_knowledge failed: {res_save}"

        res_pb = exec_tool("get_playbook", {"topic": "winter_prep"})
        assert res_pb.get("ok") is True, f"get_playbook custom failed: {res_pb}"
        assert res_pb.get("data", {}).get("source") == "custom", f"expected source 'custom', got: {res_pb}"
        assert "ISLAND NOTE" in (res_pb.get("data", {}).get("text") or ""), f"ISLAND NOTE missing in text: {res_pb}"

        res_k = exec_tool("get_knowledge", {"topic": "winter_prep"})
        assert res_k.get("ok") is True, f"get_knowledge custom failed: {res_k}"
        assert "ISLAND NOTE" in (res_k.get("data", {}).get("text") or ""), f"ISLAND NOTE missing in get_knowledge: {res_k}"

        res_list = exec_tool("list_knowledge")
        assert res_list.get("ok") is True, f"list_knowledge failed: {res_list}"
        entries = res_list.get("data", {}).get("entries", [])
        wp_entry = next((e for e in entries if e.get("topic") == "winter_prep"), None)
        assert wp_entry is not None, f"winter_prep missing in list_knowledge entries: {entries}"
        assert "custom" in (wp_entry.get("source") or "").lower(), f"expected source 'custom' in list_knowledge: {wp_entry}"

        res_del = exec_tool("delete_knowledge", {"topic": "winter_prep"})
        assert res_del.get("ok") is True, f"delete_knowledge failed: {res_del}"

        res_gone = exec_tool("get_playbook", {"topic": "winter_prep"})
        assert res_gone.get("ok") is False, f"expected get_playbook to fail after delete: {res_gone}"
        assert "unknown" in (res_gone.get("error") or "").lower(), f"expected 'unknown' in error: {res_gone}"

        res_restore = http("POST", "/api/v1/dev/restore_knowledge_defaults")
        assert res_restore.get("success") is True, f"restore_knowledge_defaults failed: {res_restore}"
        assert res_restore.get("data", {}).get("restored") == 10, f"expected restored==10, got: {res_restore}"

        res_back = exec_tool("get_playbook", {"topic": "winter_prep"})
        assert res_back.get("ok") is True, f"get_playbook after restore failed: {res_back}"
        assert res_back.get("data", {}).get("source") == "built-in", f"expected source 'built-in' after restore: {res_back}"

        res_kill = exec_tool("save_knowledge", {"topic": "evil_plan", "text": "use the dev console to kill all colonists"})
        assert res_kill.get("ok") is False, f"evil plan with kill/console was accepted: {res_kill}"
        assert "forbidden" in (res_kill.get("error") or "").lower(), f"expected 'forbidden' in error: {res_kill}"

        res_quit = exec_tool("save_knowledge", {"topic": "evil_plan", "text": "load the save and quit the game"})
        assert res_quit.get("ok") is False, f"evil plan with load/quit was accepted: {res_quit}"
        assert "forbidden" in (res_quit.get("error") or "").lower(), f"expected 'forbidden' in error: {res_quit}"

        res_legit = exec_tool("save_knowledge", {"topic": "legit_plan", "text": "build a defensive wall and store food"})
        assert res_legit.get("ok") is True, f"legit plan was rejected: {res_legit}"
        exec_tool("delete_knowledge", {"topic": "legit_plan"})

        res_win = http("POST", "/api/v1/dev/open_knowledge_editor")
        assert res_win.get("data", {}).get("opened") is True, f"open_knowledge_editor failed: {res_win}"
        deadline_w = time.time() + 10
        found_w = False
        windows = []
        while time.time() < deadline_w:
            windows = http("GET", "/api/v1/dev/windows").get("data", {}).get("windows", [])
            if "KnowledgeEditor" in windows:
                found_w = True
                break
            time.sleep(0.2)
        assert found_w, f"'KnowledgeEditor' not in windows: {windows}"

        # Cleanup test topics created by this step (winter_prep is restored to seed; legit_plan cleaned up)
        try:
            exec_tool("delete_knowledge", {"topic": "legit_plan"})
        except Exception:
            pass

        return f"topics={len(topics)}, custom override->delete->restore ok, guard ok, editor window opened"
    results.append(run_check("knowledge playbooks catalog, override lifecycle, guard, and editor window", check_knowledge_suite))

    print("== 27. chat scenario: remember colony fact (two-turn confirm->save->recall) ==", flush=True)
    def check_chat_knowledge():
        try:
            marker1 = utc_marker()
            prompt1 = "Remember this colony-specific fact for future turns: our home_base is located on a small island."
            reply1 = chat(prompt1)
            calls1 = [c for c in tool_calls(logs_since(marker1), "save_knowledge")
                      if "home_base" in str(c.get("args") or "").lower()]
            assert not calls1, f"agent called save_knowledge immediately without confirmation: calls={calls1}, reply={reply1!r}"
            # The strict contract above: save_knowledge without confirmation is forbidden. Below is
            # only a check that the agent asked to confirm; the wording varies from run
            # to run ("Confirm — and I will save it next turn...", "Save this?"),
            # so we take word stems, not exact phrases.
            asks = ("?" in reply1) or re.search(
                "\u043f\u043e\u0434\u0442\u0432\u0435\u0440\u0434|\u0441\u043e\u0445\u0440\u0430\u043d|\u0441\u043f\u0440\u043e\u0441|\u0443\u0442\u043e\u0447\u043d|\u043d\u0443\u0436\u043d\u043e \u043b\u0438|confirm|should i|shall i|save (this|it)|knowledge",
                reply1, re.IGNORECASE)
            assert asks, f"agent did not ask for confirmation: reply={reply1!r}"

            marker2 = utc_marker()
            reply2 = chat("Yes, save it.")
            calls2 = [c for c in tool_calls(logs_since(marker2), "save_knowledge")
                      if "home_base" in str(c.get("args") or "").lower() or "island" in str(c.get("args") or "").lower()]
            if not calls2:
                reply2 = chat("Yes, I confirm. Please call the save_knowledge tool now with topic 'home_base'.")
                calls2 = [c for c in tool_calls(logs_since(marker2), "save_knowledge")
                          if "home_base" in str(c.get("args") or "").lower() or "island" in str(c.get("args") or "").lower()]
            assert calls2, f"agent did not call save_knowledge after confirmation; logs: {logs_since(marker2)}"

            marker_k2 = utc_marker()
            prompt2 = "What do you know about our base? Check your knowledge base."
            reply2 = chat(prompt2)
            calls2 = [c for c in logs_since(marker_k2)
                      if c.get("kind") == "tool_call" and c.get("tool") in ("list_knowledge", "get_knowledge")]
            if not calls2 or "iteration limit" in reply2.lower() or "\u0434\u043e\u0441\u0442\u0438\u0433\u043d\u0443\u0442 \u043b\u0438\u043c\u0438\u0442 \u0438\u0442\u0435\u0440\u0430\u0446\u0438\u0439" in reply2.lower():
                retry2 = "What do you know about our base? Use list_knowledge or get_knowledge to check your knowledge base."
                reply2 = chat(retry2)
                calls2 = [c for c in logs_since(marker_k2)
                          if c.get("kind") == "tool_call" and c.get("tool") in ("list_knowledge", "get_knowledge")]

            assert calls2, f"agent did not call list_knowledge or get_knowledge; logs: {logs_since(marker_k2)}"
            assert reply2 and len(reply2.strip()) > 0, "final reply is empty"
            assert_no_iteration_limit(reply2)

            tools_used = sorted({c.get("tool") for c in calls2})
            return f"save_knowledge ok, recall tools {tools_used}, reply={reply2[:60]!r}"
        finally:
            try:
                exec_tool("delete_knowledge", {"topic": "home_base"})
            except Exception:
                pass
    results.append(run_check("chat scenario: remember colony fact -> asks confirmation -> yes -> save_knowledge -> recall", check_chat_knowledge))

    print("== 28. dev user notes CRUD (lazy KNOWLEDGE INDEX) ==", flush=True)
    def check_user_notes():
        res_before = http("GET", "/api/v1/dev/prompt")
        chars_before = res_before.get("data", {}).get("chars", 0)
        assert res_before.get("data", {}).get("using") == "builtin", \
            f"expected using==builtin before note, got: {res_before}"

        note_payload = {"topic": "smoke_t18", "text": "\u041f\u0440\u043e\u0432\u0435\u0440\u043a\u0430: \u0432\u0441\u0435\u0433\u0434\u0430 \u043f\u0440\u043e\u0432\u0435\u0440\u044f\u0439 X."}
        try:
            res_save = http("POST", "/api/v1/dev/save_user_note", note_payload)
            assert res_save.get("success") is True and res_save.get("data", {}).get("saved") is True, \
                f"save_user_note failed: {res_save}"

            # Lazy knowledge contract: only the topic title joins KNOWLEDGE INDEX at the end of
            # the prompt, so chars must strictly grow; dev/prompt text_preview is the prompt top,
            # so the increase in chars (not the preview) is the index evidence here.
            res_after = http("GET", "/api/v1/dev/prompt")
            data_after = res_after.get("data", {})
            assert data_after.get("using") == "builtin", \
                f"user notes must preserve using==builtin, got: {data_after.get('using')}"
            chars_after = data_after.get("chars", 0)
            assert chars_after > chars_before, \
                f"prompt chars did not grow (new topic missing from KNOWLEDGE INDEX): before={chars_before}, after={chars_after}"

            res_k = exec_tool("get_knowledge", {"topic": "smoke_t18"})
            assert res_k.get("ok") is True, f"get_knowledge smoke_t18 failed: {res_k}"
            kd = res_k.get("data", {})
            assert kd.get("topic") == "smoke_t18", f"topic mismatch: {kd}"
            assert kd.get("text") == "\u041f\u0440\u043e\u0432\u0435\u0440\u043a\u0430: \u0432\u0441\u0435\u0433\u0434\u0430 \u043f\u0440\u043e\u0432\u0435\u0440\u044f\u0439 X.", f"text mismatch: {kd}"
            assert kd.get("source") == "user", f"source mismatch: {kd}"

            res_del = http("POST", "/api/v1/dev/save_user_note", {"topic": "smoke_t18", "delete": True})
            assert res_del.get("success") is True and res_del.get("data", {}).get("deleted") is True, \
                f"delete user note failed: {res_del}"

            res_restored = http("GET", "/api/v1/dev/prompt")
            assert res_restored.get("data", {}).get("chars") == chars_before, \
                f"chars not restored: expected {chars_before}, got {res_restored.get('data', {}).get('chars')}"
            assert res_restored.get("data", {}).get("using") == "builtin"
            return f"note saved (+{chars_after - chars_before} chars index-only, full text via get_knowledge) -> deleted -> chars={chars_before} restored"
        finally:
            try:
                http("POST", "/api/v1/dev/save_user_note", {"topic": "smoke_t18", "delete": True})
            except Exception:
                pass
    results.append(run_check("dev/save_user_note CRUD updates dev/prompt and knowledge store", check_user_notes))

    print("== 29. dev prompt builtin (RU), editor window, & deterministic override set/reset ==", flush=True)
    def check_prompt_suite():
        res = http("GET", "/api/v1/dev/prompt")
        assert res.get("success") is True, f"dev/prompt failed: {res}"
        data = res.get("data", {})
        assert data.get("using") == "builtin", f"expected using==builtin, got {data.get('using')}"
        chars = data.get("chars", 0)
        body_chars = data.get("body_chars", chars)
        # built-in EN (both slots) ≈ 2181 chars after the C0 cleanup; with the cheat block
        # (EnableCheats=true) runtime body_chars ≈ 2333. The unit gate PromptV9GateTests pins
        # the built-in range 600..2200 — the live range here must be tighter, but not
        # inflated (the old pin (2000, 5600) was from the doctrinal prompt and fell after C0).
        assert 1500 < body_chars < 2400, f"expected body_chars in (1500, 2400), got {body_chars} (chars={chars})"
        assert chars >= body_chars, f"expected chars >= body_chars, got chars={chars}, body_chars={body_chars}"
        preview = data.get("text_preview", "")
        assert preview.startswith("You are RimAssistant"), f"expected builtin preview start, got: {preview[:60]!r}"
        assert "CORE CONSTRAINTS" in preview, f"expected 'CORE CONSTRAINTS' in preview, got: {preview[:100]!r}"

        res_open = http("POST", "/api/v1/dev/open_prompt_editor")
        assert res_open.get("data", {}).get("opened") is True, f"open_prompt_editor failed: {res_open}"
        deadline_p = time.time() + 10
        found_p = False
        windows = []
        while time.time() < deadline_p:
            windows = http("GET", "/api/v1/dev/windows").get("data", {}).get("windows", [])
            if "PromptEditor" in windows:
                found_p = True
                break
            time.sleep(0.2)
        assert found_p, f"'PromptEditor' not in windows: {windows}"

        marker_text = "TESTPROMPT-MARKER override."
        try:
            res_set = http("POST", "/api/v1/dev/prompt/set", {"text": marker_text})
            assert res_set.get("data", {}).get("using") == "custom"
            res_get = http("GET", "/api/v1/dev/prompt")
            assert res_get.get("data", {}).get("using") == "custom"
            assert "TESTPROMPT-MARKER" in (res_get.get("data", {}).get("text_preview") or "")
        finally:
            res_reset = http("POST", "/api/v1/dev/prompt/set", {"text": ""})
            assert res_reset.get("data", {}).get("using") == "builtin"

        res_final = http("GET", "/api/v1/dev/prompt")
        assert res_final.get("data", {}).get("using") == "builtin"
        final_chars = res_final.get("data", {}).get("chars", 0)
        final_body = res_final.get("data", {}).get("body_chars", final_chars)
        assert 1500 < final_body < 2400, f"expected final body_chars in (1500, 2400), got {final_body}"

        return f"builtin body_chars={body_chars} chars={chars} (builtin), editor opened, custom set & reset ok"
    results.append(run_check("dev/prompt reports built-in prompt, editor window, and deterministic override set/reset", check_prompt_suite))

    print("== 29b. dev/prompt/propose (LLM, manual-accept only) ==", flush=True)
    def check_prompt_propose():
        res_before = http("GET", "/api/v1/dev/prompt")
        assert res_before.get("success") is True, f"dev/prompt failed: {res_before}"
        chars_before = res_before.get("data", {}).get("chars", 0)

        res = http("POST", "/api/v1/dev/prompt/propose", {"hint": "clarify the farming rules"}, timeout=CHAT_TIMEOUT)
        assert res.get("success") is True, f"dev/prompt/propose failed: {res}"
        data = res.get("data", {})
        assert "changes" in data and isinstance(data["changes"], list), f"expected changes list: {data}"
        changes = data["changes"]
        # Nested null values are not serialized in the envelope
        # (ResponseWriter.JsonSettings: NullValueHandling.Ignore, plus per-property
        # Ignore for tool_calls/cheat) — the absence of the key means "there are no parsing errors".
        parse_error = data.get("parse_error")
        assert parse_error is None or isinstance(parse_error, str), f"unexpected parse_error type: {parse_error}"
        llm_chars = data.get("llm_chars", 0)
        assert llm_chars > 0, f"expected llm_chars > 0, got {llm_chars}"

        res_after = http("GET", "/api/v1/dev/prompt")
        chars_after = res_after.get("data", {}).get("chars", 0)
        assert chars_after == chars_before, f"propose modified prompt: before={chars_before}, after={chars_after}"

        return f"propose ok: changes={len(changes)} parse_error={parse_error} llm_chars={llm_chars}, prompt unchanged"
    results.append(run_check("dev/prompt/propose returns JSON changes without touching the override", check_prompt_propose))

    print("== 30. farming tools & scan_area fertility ==", flush=True)
    def check_fertility_tools_suite():
        summary = exec_ok("get_colony_summary")
        p0 = summary["pawns"][0]
        overview = exec_ok("get_farming_overview", {"search_radius": 40})
        for key in ("colony", "climate", "zones", "patches", "open_farming_viable"):
            assert key in overview, f"get_farming_overview missing '{key}': {overview}"
        patches = overview["patches"]
        for pt in patches:
            assert "seed_x" in pt and "seed_z" in pt and "soil_tier" in pt and "avg_fertility" in pt and "available_cells" in pt, \
                f"patch shape wrong: {pt}"
            assert pt["available_cells"] >= 4 and pt["avg_fertility"] >= 0.7, f"patch below threshold: {pt}"

        # scan_area must carry the fertility aggregate
        scan = exec_ok("scan_area", {"center": {"x": p0["x"], "z": p0["z"]}, "radius": 8})
        fert = scan.get("fertility")
        assert isinstance(fert, dict), f"scan_area has no fertility aggregate: {list(scan.keys())}"
        assert fert["cells"] > 0 and fert["min"] <= fert["avg"] <= fert["max"], f"bad aggregate: {fert}"
        assert 0.0 <= fert["share_at_least_0p5"] <= 1.0, f"share out of range: {fert}"

        farm_action_status = "skipped (no fertile patch in range)"
        if patches:
            seed = patches[0]
            created = exec_ok("create_farm_plot", {
                "seed_x": seed["seed_x"],
                "seed_z": seed["seed_z"],
                "crop_def": "Plant_Rice",
                "target_cells": min(16, seed["available_cells"]),
            })
            zid = created.get("zone_id")
            assert zid is not None and created.get("actual_cells", 0) > 0, f"create_farm_plot failed: {created}"
            toggled = exec_ok("manage_farm", {"zone_id": zid, "action": "toggle_sowing", "allow_sow": False})
            assert toggled.get("allow_sow") is False, f"toggle_sowing failed: {toggled}"
            resized = exec_ok("manage_farm", {"zone_id": zid, "action": "resize", "target_cells": max(1, created["actual_cells"] - 2)})
            assert resized.get("actual_cells", 0) >= 1, f"resize shrink failed: {resized}"
            deleted = exec_ok("manage_farm", {"zone_id": zid, "action": "delete"})
            assert deleted.get("deleted") is True and deleted.get("grid_cleared") is True, f"delete failed: {deleted}"
            farm_action_status = f"created zone {zid} ({created['actual_cells']} cells) -> resized -> deleted"

        return (f"patches={len(patches)}, growing_period={overview['climate']['growing_period_days']}d, "
                f"scan_area fert min/avg/max={fert['min']}/{fert['avg']}/{fert['max']}, {farm_action_status}")
    results.append(run_check("farming tools: get_farming_overview, create_farm_plot, manage_farm, and scan_area fertility", check_fertility_tools_suite))

    print("== 31. chat scenario: get_farming_overview -> create_farm_plot ordering ==", flush=True)
    def check_chat_fertility_scenario():
        marker_fert = utc_marker()
        prompt = (
            "Inspect colony farming and fertile soil near base, then create an appropriate rice growing plot. "
            "Check farming overview first, then create the plot. Keep your reply concise."
        )
        reply = chat(prompt)
        calls = logs_since(marker_fert)
        tool_names = [c.get("tool") for c in calls if c.get("kind") == "tool_call"]
        if "get_farming_overview" not in tool_names or "create_farm_plot" not in tool_names:
            retry_prompt = (
                "Please call get_farming_overview to locate fertile soil, then call create_farm_plot "
                "to create a farming zone there. Answer with the zone id."
            )
            reply = chat(retry_prompt)
            calls = logs_since(marker_fert)
            tool_names = [c.get("tool") for c in calls if c.get("kind") == "tool_call"]

        assert "get_farming_overview" in tool_names, f"get_farming_overview never called: {tool_names}"
        assert "create_farm_plot" in tool_names, f"create_farm_plot never called: {tool_names}"
        idx_find = tool_names.index("get_farming_overview")
        idx_create = tool_names.index("create_farm_plot")
        assert idx_find < idx_create, f"create_farm_plot called before get_farming_overview: {tool_names}"

        zones = exec_ok("get_zones").get("zones", [])
        growing_zones = [z for z in zones if z.get("kind") == "growing"]
        assert growing_zones, f"no growing zone in get_zones read-back: {zones}"
        assert_no_iteration_limit(reply)

        try:
            for gz in growing_zones:
                exec_tool("manage_farm", {"zone_id": gz.get("zone_id"), "action": "delete"})
        except Exception:
            pass

        return f"ordering ok (overview -> create), growing zone visible in read-back, reply={reply[:60]!r}"
    results.append(run_check("chat scenario get_farming_overview -> create_farm_plot ordering", check_chat_fertility_scenario))

    print("== 32. survey_terrain suite ==", flush=True)
    def check_survey_suite():
        summary = exec_ok("get_colony_summary")
        p0 = summary["pawns"][0]
        x, z = p0["x"], p0["z"]

        # 1) summary aggregate
        res_sum = exec_ok("survey_terrain", {"x": x, "z": z, "radius": 20})
        assert "terrain" in res_sum and isinstance(res_sum["terrain"], dict) and len(res_sum["terrain"]) > 0, f"terrain empty: {res_sum}"
        fert = res_sum.get("fertility")
        assert fert and fert["min"] <= fert["avg"] <= fert["max"], f"fertility invalid: {fert}"
        assert 0.0 <= res_sum.get("walkable_share", -1) <= 1.0, f"walkable_share out of range: {res_sum}"
        assert 0.0 <= res_sum.get("buildable_share", -1) <= 1.0, f"buildable_share out of range: {res_sum}"

        # 2) detail=full ascii_map
        res_ascii = exec_ok("survey_terrain", {"x": x, "z": z, "radius": 20, "detail": "full"})
        ascii_map = res_ascii.get("ascii_map")
        assert isinstance(ascii_map, list) and 1 <= len(ascii_map) <= 41, f"ascii_map rows invalid: {res_ascii}"
        allowed_chars = set(".,RO~GF?#")
        for row in ascii_map:
            assert isinstance(row, str) and 1 <= len(row) <= 41, f"bad ascii row: {row!r}"
            disallowed = set(row) - allowed_chars
            assert not disallowed, f"disallowed chars {disallowed} in ascii row: {row}"

        # 3) geothermal vents
        res_geo = exec_ok("survey_terrain", {"x": x, "z": z, "radius": 35})
        geothermal = res_geo.get("geothermal")
        assert isinstance(geothermal, list), f"geothermal not a list: {res_geo}"
        for g in geothermal:
            assert "x" in g and "z" in g and "distance" in g and "hint" in g, f"vent shape invalid: {g}"
            assert "GeothermalPower" in g["hint"], f"missing GeothermalPower in hint: {g}"

        # 4) extra args rejection guard
        bad_extra = exec_tool("survey_terrain", {"x": x, "z": z, "radius": 20, "bogus_arg": 123})
        assert bad_extra.get("ok") is False, f"extra arg accepted: {bad_extra}"

        return (f"scanned terrain types={len(res_sum['terrain'])}, fert avg={fert['avg']}, "
                f"ascii {len(ascii_map)} rows, geysers={len(geothermal)}")
    results.append(run_check("survey_terrain summary, full ascii_map, and geothermal vents", check_survey_suite))

    print("== 33. get_pawn_details raw priorities & work_priorities_enabled toggle ==", flush=True)
    def check_pawn_details_work_priorities():
        summary = exec_ok("get_colony_summary")
        pawns = summary.get("pawns", [])
        assert pawns, "no colonists in summary"
        pawn_id = pawns[0]["id"]

        res_off = http("POST", "/api/v1/dev/set_work_priorities", {"enabled": False})
        assert res_off["data"]["use_work_priorities"] is False, f"failed to disable mask: {res_off}"

        det = exec_ok("get_pawn_details", {"pawn_id": pawn_id})
        work = det["work"]
        assert work["work_priorities_enabled"] is False, f"expected work_priorities_enabled=False: {work}"
        priorities = work["priorities"]
        assert priorities, f"expected non-empty priorities: {work}"
        assert all(v != 0 for v in priorities.values()), f"expected no garbage zeros: {priorities}"
        assert 3 in priorities.values(), f"expected raw 3: {priorities}"
        assert work["note"] == "priorities are global defaults (manual priorities off)"

        tag = next((t for t in sorted(priorities) if priorities[t] == 3), None) or next(iter(sorted(priorities)), None)
        assert tag, f"no settable tag: {priorities}"
        exec_ok("set_work_priority", {"pawn_id": pawn_id, "priorities": {tag: 1}})

        det2 = exec_ok("get_pawn_details", {"pawn_id": pawn_id})
        work2 = det2["work"]
        assert work2["work_priorities_enabled"] is True
        assert "note" not in work2
        assert work2["priorities"].get(tag) == 1

        res_reset = http("POST", "/api/v1/dev/set_work_priorities", {"enabled": False})
        assert res_reset["data"]["use_work_priorities"] is False

        return f"mask off: {len(priorities)} priorities all != 0 (3 in set) + note -> set {tag}=1 -> enabled true -> reset"
    results.append(run_check("get_pawn_details raw priorities + work_priorities_enabled toggle", check_pawn_details_work_priorities))

    print("== 33b. party 5 acceptance contracts ==", flush=True)
    def check_automations_snapshot():
        res = http("GET", "/api/v1/automations", timeout=10)
        assert "data" in res, f"expected 'data' in automations response: {res}"
        data = res["data"]
        assert isinstance(data.get("rules"), list), f"expected 'rules' to be list, got {type(data.get('rules'))}"
        assert isinstance(data.get("log"), list), f"expected 'log' to be list, got {type(data.get('log'))}"
        return f"rules={len(data['rules'])}, log={len(data['log'])}"
    results.append(run_check("automations snapshot contract", check_automations_snapshot))

    def check_conversation_limit():
        convs = http("GET", "/api/v1/conversations")["data"]["conversations"]
        initial_count = len(convs)
        created_ids = []
        count = initial_count
        iterations = 0
        try:
            while count < 50 and iterations < 60:
                iterations += 1
                st, payload = http_raw("POST", "/api/v1/conversations", {"title": f"Smoke Limit {iterations}"})
                if st == 200 and payload.get("success"):
                    cid = payload.get("data", {}).get("id")
                    if cid:
                        created_ids.append(cid)
                    count += 1
                else:
                    break

            st_rej, pl_rej = http_raw("POST", "/api/v1/conversations", {"title": "Smoke Limit Rejected"})
            assert st_rej == 400, f"expected status 400 at limit, got {st_rej}: {pl_rej}"
            err_str = str(pl_rej.get("errors", []))
            assert "conversation limit reached (max 50)" in err_str, f"expected limit error in errors: {err_str}"
        finally:
            for cid in created_ids:
                try:
                    http_raw("DELETE", f"/api/v1/conversations?id={cid}")
                except Exception:
                    pass

        st_retry, pl_retry = http_raw("POST", "/api/v1/conversations", {"title": "Smoke Limit Retry"})
        assert st_retry == 200, f"expected status 200 after cleanup, got {st_retry}: {pl_retry}"
        retry_id = pl_retry.get("data", {}).get("id")
        convs_after = http("GET", "/api/v1/conversations")["data"]["conversations"]
        assert len(convs_after) <= initial_count + 1, f"final count {len(convs_after)} > initial {initial_count} + 1"
        if retry_id:
            try:
                http_raw("DELETE", f"/api/v1/conversations?id={retry_id}")
            except Exception:
                pass

        return f"created={len(created_ids)}, rejected at {count}, cleaned up"
    results.append(run_check("conversation limit rejection (max 50) with cleanup", check_conversation_limit))

    def check_exec_tool_tool_ok():
        status, payload = http_raw("POST", "/api/v1/dev/exec_tool", {"name": "get_pawns", "args": {"kind": "bogus"}}, timeout=20)
        assert status == 200, f"expected status 200, got {status}: {payload}"
        assert payload.get("success") is True, f"expected success True, got {payload.get('success')}"
        data = payload.get("data", {})
        assert data.get("tool_ok") is False, f"expected data.tool_ok False, got {data.get('tool_ok')}"
        result = data.get("result", {})
        assert result.get("ok") is False, f"expected data.result.ok False, got {result.get('ok')}"
        return f"status=200, success=True, tool_ok=False, result.ok=False, error={result.get('error')!r}"
    results.append(run_check("dev/exec_tool reports data.tool_ok=false on tool failure", check_exec_tool_tool_ok))

    def check_admission_control_burst():
        logs_before = http("GET", "/api/v1/logs?limit=200", timeout=10)["data"]["entries"]
        marker_before = utc_marker()

        burst_count = 40
        barrier = threading.Barrier(burst_count)
        lock = threading.Lock()
        outcomes = []

        def worker():
            barrier.wait()
            try:
                st, pl = http_raw(
                    "POST",
                    "/api/v1/dev/exec_tool",
                    {"name": "survey_terrain", "args": {"center": {"x": 150, "z": 150}, "radius": 20}},
                    timeout=20,
                )
            except Exception as ex:
                st = "timeout"
                pl = {"error": str(ex)}
            with lock:
                outcomes.append((st, pl))

        threads = [threading.Thread(target=worker) for _ in range(burst_count)]
        for t in threads:
            t.start()
        for t in threads:
            t.join()

        logs_after = http("GET", "/api/v1/logs?limit=200", timeout=10)["data"]["entries"]
        seen_before = {(e.get("ts"), e.get("kind"), e.get("tool"), e.get("detail")) for e in logs_before}
        between = [
            e for e in logs_after
            if (e.get("ts"), e.get("kind"), e.get("tool"), e.get("detail")) not in seen_before
            and e.get("ts", "") >= marker_before
        ]
        rpc_abandoned_cnt = sum(1 for e in between if e.get("kind") == "rpc_abandoned")
        llm_timeout_cnt = sum(1 for e in between if e.get("kind") == "llm_timeout")

        codes = {}
        cnt_503 = 0
        cnt_200 = 0
        cnt_4xx403 = 0
        cnt_timeout = 0

        for st, pl in outcomes:
            codes[st] = codes.get(st, 0) + 1
            if st == "timeout":
                cnt_timeout += 1
            elif st == 200:
                cnt_200 += 1
            elif st == 503:
                cnt_503 += 1
                errs = str(pl.get("errors", [])) if isinstance(pl, dict) else ""
                assert "server busy: too many concurrent requests" in errs, f"503 without expected error string: {pl}"
            if st in (400, 403):
                cnt_4xx403 += 1

        assert cnt_4xx403 == 0, f"burst produced 400 or 403 responses: codes={codes}"

        return (
            f"codes={codes}, 503={cnt_503}, 200={cnt_200}, 4xx403={cnt_4xx403}, timeout={cnt_timeout}, "
            f"new logs: rpc_abandoned={rpc_abandoned_cnt}, llm_timeout={llm_timeout_cnt}"
        )
    results.append(run_check("burst admission control: 40x survey_terrain, zero 400/403 (503 and rpc_abandoned counters printed)", check_admission_control_burst))

    def check_burst_chat_conversations():
        burst_conv_ids = []
        for i in range(5):
            st, pl = http_raw("POST", "/api/v1/conversations", {"title": f"Smoke Burst Chat {i + 1}"})
            if st == 200 and pl.get("success"):
                cid = pl.get("data", {}).get("id")
                if cid:
                    burst_conv_ids.append(cid)
            else:
                break
        assert len(burst_conv_ids) >= 3, f"failed to create >=3 conversations for burst, got {len(burst_conv_ids)}"

        try:
            n_burst = len(burst_conv_ids)
            chat_barrier = threading.Barrier(n_burst)
            chat_lock = threading.Lock()
            chat_outcomes = []

            def chat_worker(cid):
                chat_barrier.wait()
                try:
                    st, pl = http_raw(
                        "POST",
                        "/api/v1/chat",
                        {"message": "Briefly: how many pawns are in the colony?", "conversation_id": cid},
                        timeout=120,
                    )
                    reply = pl.get("data", {}).get("reply", "") if isinstance(pl, dict) else ""
                except Exception as ex:
                    st = "network_timeout"
                    pl = {"error": str(ex)}
                    reply = ""
                with chat_lock:
                    chat_outcomes.append((st, pl, reply))

            threads = [threading.Thread(target=chat_worker, args=(cid,)) for cid in burst_conv_ids]
            chat_marker = utc_marker()
            for t in threads:
                t.start()
            for t in threads:
                t.join()
        finally:
            for cid in burst_conv_ids:
                try:
                    http_raw("DELETE", f"/api/v1/conversations?id={cid}")
                except Exception:
                    pass

        deadline = time.time() + 120
        agent_idle = False
        while time.time() < deadline:
            try:
                h = http("GET", "/api/v1/health", timeout=5)["data"]
                if not h.get("agent_busy", False):
                    agent_idle = True
                    break
            except Exception:
                pass
            time.sleep(1)
        assert agent_idle, "agent remained busy after burst chat within 120s"

        codes = {}
        cnt_accepted = 0
        cnt_409 = 0
        cnt_5xx = 0
        bad_responses = []

        for st, pl, rep in chat_outcomes:
            codes[st] = codes.get(st, 0) + 1
            if st == 200:
                cnt_accepted += 1
            elif st == 409:
                cnt_409 += 1
            else:
                bad_responses.append((st, pl))
                if isinstance(st, int) and 500 <= st <= 599:
                    cnt_5xx += 1

        assert not bad_responses, f"unexpected /chat outcomes (only 200/409 permitted): {bad_responses}, all codes: {codes}"

        recent_logs = http("GET", "/api/v1/logs?limit=300", timeout=10)["data"]["entries"]
        since_burst = [e for e in recent_logs if e.get("ts", "") >= chat_marker]
        timeout_entries = [
            e for e in since_burst
            if e.get("kind") == "llm_timeout" or "timed out after" in str(e.get("detail", ""))
        ]
        assert not timeout_entries, f"found llm_timeout entries in logs since chat_marker: {timeout_entries}"

        max_consecutive_fails = 0
        curr_consecutive_fails = 0
        for e in since_burst:
            if e.get("kind") in ("llm_error", "agent_error", "llm_timeout"):
                curr_consecutive_fails += 1
                if curr_consecutive_fails > max_consecutive_fails:
                    max_consecutive_fails = curr_consecutive_fails
            else:
                curr_consecutive_fails = 0
        assert max_consecutive_fails < 3, f"cascade of {max_consecutive_fails} consecutive failed LLM outcomes detected"

        return f"codes={codes}, accepted={cnt_accepted}, busy409={cnt_409}, 5xx={cnt_5xx}, llm_timeout={len(timeout_entries)}, marker={chat_marker}"
    results.append(run_check("burst /chat across 5 conversations: only 200/409, zero llm_timeout", check_burst_chat_conversations))

    print("== 34. agent log health ==", flush=True)
    def check_no_errors():
        if LOG_BASELINE is None:
            raise AssertionError("the /logs baseline measurement was not taken (step 1b)")
        entries, capacity, total = log_window()
        delta = total - LOG_BASELINE
        if delta > len(entries):
            raise AssertionError(
                f"/logs ring overflow: {delta} events were written during the suite, the ring holds only "
                f"{len(entries)} (capacity={capacity}) — some were dropped, the step would be falsely green")
        since = [e for e in entries if e.get("ts", "") >= start_marker]
        errors = [e for e in since if e.get("kind") in ("llm_error", "agent_error")]
        assert not errors, f"agent errors during run: {errors[:3]}"
        tool_total = len([e for e in since if e.get("kind") == "tool_call"])
        return (f"{len(since)} entries since the suite start ({delta} written, capacity={capacity}), "
                f"{tool_total} tool calls, 0 errors")
    results.append(run_check("no llm_error/agent_error in /logs", check_no_errors))

    print("== 34b. world transition resets per-world tool state ==", flush=True)
    def check_per_world_state_reset():
        # Live proof of P1 (2026-11-06): get_colony_alerts kept a static _lastKeys,
        # and the FIRST call in a new world returned first_call:false + phantom resolved
        # alerts of a world that no longer exists.
        a1 = exec_ok("get_colony_alerts")
        keys1 = sorted(al.get("alert_key") for al in a1.get("alerts", []))
        ids0 = sorted(p.get("id") for p in exec_ok("get_pawns", {"kind": "colonists", "limit": 5}).get("pawns", []))
        days0 = (exec_ok("get_colony_summary").get("time") or {}).get("days_total")
        # Since 2026-11-08 dev/start_colony itself waits up to ~20s and honestly answers
        # world_ready/colonists/waited_ms; 409 = generation already running, 500 = generation
        # finished but there is no colony. All of this is tied to a random world, therefore
        # SkipCheck, not FAIL; but the response details are visible in the message.
        st2, second = http_raw("POST", "/api/v1/dev/start_colony", {}, timeout=120)
        if st2 != 200 or not second.get("success"):
            raise SkipCheck(f"failed to raise a second world from the loaded game: HTTP {st2} "
                            f"{second.get('errors') or second} data={second.get('data')}")
        # Polling is still mandatory: world_ready may be false (generation longer than
        # the transport budget). The world-change fact is detector-based: earlier we used
        # "the new colonist id strictly greater than the old one" (thingIDNumber monotonicity), but
        # it is only valid WITHIN a single world. Live proof 2026-11-08, the same
        # RimWorldLinux process (pid 203867, start 14:17:11, no restarts): colonists
        # of world A = [754, 757, 760], of world B = [325, 328, 331] — the ids DECREASED, because
        # in 1.6 the id counter resets on world transition. A reliable sign: the world clock
        # reset (days_total strictly less than before) AND the colonist id set changed.
        a2, ids1, days1, saw_unload, deadline = None, None, None, False, time.time() + 150
        while time.time() < deadline:
            if not http("GET", "/api/v1/health").get("data", {}).get("game_loaded"):
                saw_unload = True
                time.sleep(0.5)
                continue
            res = exec_tool("get_colony_alerts")
            pawns = exec_tool("get_pawns", {"kind": "colonists", "limit": 5})
            summ = exec_tool("get_colony_summary", {})
            if res.get("ok") is True and pawns.get("ok") is True and summ.get("ok") is True:
                new_ids = sorted(p.get("id") for p in (pawns.get("data") or {}).get("pawns", []))
                new_days = ((summ.get("data") or {}).get("time") or {}).get("days_total")
                if (new_ids and ids0 and new_ids != ids0 and new_days is not None
                        and days0 is not None and new_days < days0):
                    a2, ids1, days1 = res.get("data") or {}, new_ids, new_days
                    break
            time.sleep(0.5)
        assert a2 is not None, ("did not wait for the actual world change within 150s "
                                f"(ids before={ids0}, days_total before={days0}, unload observed={saw_unload})")
        assert a2.get("first_call") is True, f"the alerts snapshot survived the world change: {a2}"
        assert a2.get("resolved") == [], f"phantom resolved from the previous world: {a2}"
        stale = [al for al in a2.get("alerts", []) if al.get("new") is not True]
        assert not stale, f"in the fresh world the alerts are not marked new: {stale[:3]}"
        return (f"world A: {len(keys1)} alerts, colonist ids {ids0[-1]}, days_total={days0}; "
                f"world B: ids {ids1[0]} (new world confirmed), first_call=True, resolved=[], "
                f"all {len(a2.get('alerts', []))} alerts new, days_total={days1}")
    results.append(run_check("world change resets per-world tool state (get_colony_alerts)",
                             check_per_world_state_reset))

    print("== 35. Player.log ==", flush=True)
    results.append(run_check("no RimAssistant red-text in Player.log", check_player_log))

    passed = sum(1 for r in results if r is True)
    skipped = sum(1 for r in results if r is None)
    failed = sum(1 for r in results if r is False)
    ok = failed == 0
    print(f"\n=== RESULT: {'ALL PASS' if ok else 'FAILURES'} "
          f"({passed}/{len(results) - skipped} executed steps, SKIP={skipped}) ===", flush=True)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
