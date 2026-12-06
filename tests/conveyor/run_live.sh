#!/usr/bin/env bash
# RimAssistant live conveyor — deploy + launch + smoke + cleanup.
#
# EnableCheats/AgentKnowledgeEnabled/EnableDevTools are written into Config/Mod_RimAssistant_RimAssistant_Mod.xml
# (only the mod settings file — Knowledge/Prompt configs are NOT touched) before the launch and
# reset afterwards, except enableDevTools: the author needs the dev endpoints after the run too.
# ModsConfig.xml is never touched.
#
# The mod is expected to be ENABLED IN ModsConfig.xml BY THE AUTHOR.
# This script NEVER touches ModsConfig.xml.
#
# Steps:
#   1. deploy: rsync About/ 1.6/ Libraries/ Defs/ into the game Mods dir (--no-deploy to skip);
#      1.6/Assemblies/*.dll|*.pdb replace via temp + mv (C8, mode 644) — never written in place
#   2. launch RimWorld via Steam ONLY if it is not already running
#      (an already-running author game is never touched); before launching, wait up to 120 s
#      for a clean start window: pgrep empty AND no live Steam session for the AppID (F2)
#   3. run smoke_test.py (waits for http://localhost:8766/api/v1/health up to 180s,
#      devquick start_colony, chat with real tool_calls, /logs + Player.log checks)
#   4. close the game with pkill -x RimWorldLinux ONLY if this script launched it (--quit)
#
#   Watchdog: if the smoke suite dies mid-run (or run_live.sh itself is
#   SIGKILLed), the game launched by this script is closed within ~10 s —
#   no orphaned RimWorld. A smoke run that ends normally hands cleanup back
#   to the main body (game left open unless --quit, author's game never touched).
#
# Usage:
#   ./run_live.sh              deploy + launch if needed + smoke (game left running)
#   ./run_live.sh --quit       ... and close the game afterwards (only if we launched it)
#   ./run_live.sh --no-deploy  skip the rsync deploy step
set -uo pipefail

GAME_DIR="/mnt/storag/SteamLibrary/steamapps/common/RimWorld"
MODS_DIR="${GAME_DIR}/Mods/RimAssistant"
APP_ID=294100
REPO_DIR="$(cd "$(dirname "$0")/../.." && pwd)"
SMOKE_TEST="$(dirname "$0")/smoke_test.py"

DO_DEPLOY=1
DO_QUIT=0
for arg in "$@"; do
    case "$arg" in
        --no-deploy) DO_DEPLOY=0 ;;
        --quit)      DO_QUIT=1 ;;
        *) echo "[conveyor] unknown arg: $arg" >&2; exit 2 ;;
    esac
done

t0=$(date +%s)
ts() { echo "[conveyor] t+$(($(date +%s) - t0))s $*"; }

# --- C8/F2 gates: deploy only with the game closed, launch — in a clear window -----
# C8 (external fact, AGENTS.md §"Rules: build, deploy, live run"): Mono memory-maps
# the image of every loaded assembly. Writing to 1.6/Assemblies/RimAssistant.dll while the game
# is running (cp/rsync on a live file) breaks the image metadata:
#     Assertion at metadata.c:1253
#     Caught fatal signal - signo:6
# i.e. the game simply vanishes. Rules: any write into Assemblies — only with an empty
# pgrep -x RimWorldLinux, and only via a temp file + mv (never a write into the live file).
#
# F2: right after pkill Steam still holds the game session (~2 min, in the Steam logs this
# is the session close), and launching the game ~10 s after the kill hangs on the boot.
# Therefore before the launch we wait: pgrep empty AND no signs of a live AppID session in the Steam logs.
GAME_PROCESS="RimWorldLinux"
DEPLOY_RULE="C8: Mono maps the assembly image — writing to 1.6/Assemblies/*.dll while the game is running gives 'Assertion at metadata.c:1253' + 'Caught fatal signal - signo:6' (the game crashes). Deploy only with an empty pgrep -x ${GAME_PROCESS}; replacement — temp + mv, mode 644."
SESSION_RULE="F2: after pkill Steam holds the game session ~2 min (in the Steam logs — the session close 'game stopped'); launching the game right after the kill hangs on the boot."
GAME_START_TIMEOUT=120
STEAM_LOG_DIRS=("${HOME}/.local/share/Steam/logs" "${HOME}/.steam/steam/logs" "${HOME}/.steam/logs")

game_pids() { pgrep -x "${GAME_PROCESS}" 2>/dev/null || true; }

# Deploy gate: writing into Assemblies while the game is live is forbidden — nonzero exit + the rule text.
assert_game_closed_for_deploy() {
    local pids
    pids="$(game_pids)"
    if [ -n "$pids" ]; then
        ts "DEPLOY REFUSED: ${GAME_PROCESS} is running (pids: $(echo "$pids" | tr '\n' ' '))" >&2
        ts "${DEPLOY_RULE}" >&2
        return 1
    fi
    return 0
}

# Atomic replacement of one assembly: temp file in the same directory + mv, mode 644.
deploy_assembly_atomic() {
    local src="$1" dst="$2" tmp
    assert_game_closed_for_deploy || return 1
    [ -f "$src" ] || return 1
    mkdir -p "$(dirname "$dst")" || return 1
    tmp="${dst}.tmp.$$"
    rm -f "$tmp"
    if ! cp "$src" "$tmp" || ! chmod 644 "$tmp" || ! mv -f "$tmp" "$dst"; then
        rm -f "$tmp" 2>/dev/null || true
        ts "atomic replace failed: ${src} -> ${dst}" >&2
        return 1
    fi
    return 0
}

# All assemblies of the Assemblies subtree — through the gate and temp+mv; the --delete semantics is kept
# (assemblies removed from the repository do not survive the deploy).
deploy_dir_assemblies_atomic() {
    local src_dir="$1" dst_dir="$2" f base failed=0
    assert_game_closed_for_deploy || return 1
    [ -d "$src_dir" ] || return 0
    mkdir -p "$dst_dir" || return 1

    for f in "${src_dir}"/*.dll "${src_dir}"/*.pdb; do
        [ -e "$f" ] || continue
        deploy_assembly_atomic "$f" "${dst_dir}/$(basename "$f")" || failed=1
    done

    if [ -d "$dst_dir" ]; then
        for f in "${dst_dir}"/*.dll "${dst_dir}"/*.pdb; do
            [ -e "$f" ] || continue
            base="$(basename "$f")"
            if [ ! -e "${src_dir}/${base}" ]; then
                assert_game_closed_for_deploy || return 1
                rm -f "$f" || failed=1
                ts "removed stale assembly: ${f}"
            fi
        done
    fi

    return "$failed"
}

steam_logs_dir() {
    local d
    for d in "${STEAM_LOG_DIRS[@]}"; do
        if [ -d "$d" ] && [ -r "$d" ]; then
            echo "$d"
            return 0
        fi
    done
    return 1
}

# The reason why the AppID session is still alive (an empty string — there is no live session or
# the Steam logs are unavailable: then the decision is left to pgrep).
steam_session_open_reason() {
    local dir gp cl last
    dir="$(steam_logs_dir)" || { echo ""; return 0; }

    gp="${dir}/gameprocess_log.txt"
    if [ -r "$gp" ]; then
        last="$(grep -E "AppID ${APP_ID} adding PID [0-9]+ as a tracked process|Remove ${APP_ID} from running list" "$gp" 2>/dev/null | tail -1)"
        case "$last" in
            *"adding PID"*) echo "Steam holds the AppID ${APP_ID} session: ${last}"; return 0 ;;
        esac
    fi

    cl="${dir}/console_log.txt"
    if [ -r "$cl" ]; then
        last="$(grep -E "Game process (added|removed)[^A-Za-z]*AppID ${APP_ID}\b" "$cl" 2>/dev/null | tail -1)"
        case "$last" in
            *"Game process added"*) echo "Steam holds the AppID ${APP_ID} session: ${last}"; return 0 ;;
        esac
    fi

    echo ""
    return 0
}

# The last confirmed AppID session close — for a readable output.
steam_last_session_close() {
    local dir sl
    dir="$(steam_logs_dir)" || return 0
    sl="${dir}/streaming_log.txt"
    [ -r "$sl" ] || return 0
    grep -E "game stopped \[gameid=${APP_ID}\]" "$sl" 2>/dev/null | tail -1
}

# Waiting for a clear launch window: pgrep empty AND no live Steam session. The timeout is explicit.
wait_for_game_start_window() {
    local waited_start deadline now reason pids closed
    waited_start=$(date +%s)
    deadline=$(( waited_start + GAME_START_TIMEOUT ))

    while :; do
        reason=""
        pids="$(game_pids)"
        if [ -n "$pids" ]; then
            reason="${GAME_PROCESS} is still running (pids: $(echo "$pids" | tr '\n' ' '))"
        else
            reason="$(steam_session_open_reason)"
        fi

        if [ -z "$reason" ]; then
            if ! steam_logs_dir >/dev/null 2>&1; then
                ts "WARN: the Steam logs are unreadable (${STEAM_LOG_DIRS[*]}) — the F2 check is reduced to pgrep"
            fi
            ts "game start window is clear: no ${GAME_PROCESS} process and no live Steam session of AppID ${APP_ID} (waited $(($(date +%s) - waited_start))s)"
            closed="$(steam_last_session_close)"
            [ -n "$closed" ] && ts "Steam: ${closed}"
            return 0
        fi

        now=$(date +%s)
        if [ "$now" -ge "$deadline" ]; then
            ts "TIMEOUT ${GAME_START_TIMEOUT}s: the game start window did not open — ${reason}" >&2
            ts "${SESSION_RULE}" >&2
            ts "NOT launching the game: a launch into a live session hangs on the boot. Repeat the run later." >&2
            return 1
        fi

        ts "waiting for the game start window: ${reason} ($(( deadline - now ))s left)"
        sleep 5
    done
}

# Gates testability: RUN_LIVE_SOURCE_ONLY=1 bash tests/conveyor/run_live.sh declares
# the functions and stops here — no rsync, no Steam, no game. Both gates are run
# in isolation with a stub pgrep in PATH; the live run is untouched.
if [ "${RUN_LIVE_SOURCE_ONLY:-0}" = "1" ]; then
    return 0 2>/dev/null || exit 0
fi

enable_cheats_config() {
    ts "enabling EnableCheats=true + AgentKnowledgeEnabled=true + EnableDevTools=true in mod config"
    python3 -c "
import os, re
cfg_dir = os.path.expanduser('~/.config/unity3d/Ludeon Studios/RimWorld by Ludeon Studios/Config')
os.makedirs(cfg_dir, exist_ok=True)
# Only the mod settings file — never Mod_RimAssistant_Knowledge.xml / _Prompt.xml.
fpath = os.path.join(cfg_dir, 'Mod_RimAssistant_RimAssistant_Mod.xml')
if not os.path.exists(fpath):
    with open(fpath, 'w', encoding='utf-8') as f:
        f.write('<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<SettingsBlock>\n\t<ModSettings Class=\"RimAssistant.RimAssistantSettings\">\n\t\t<enableCheats>true</enableCheats>\n\t\t<agentKnowledgeEnabled>true</agentKnowledgeEnabled>\n\t\t<enableDevTools>true</enableDevTools>\n\t</ModSettings>\n</SettingsBlock>\n')
else:
    with open(fpath, 'r', encoding='utf-8') as f:
        content = f.read()
    if '<enableCheats>' in content:
        new_content = re.sub(r'<enableCheats>.*?</enableCheats>', '<enableCheats>true</enableCheats>', content)
    elif re.search(r'<ModSettings Class=\"RimAssistant\.RimAssistantSettings\"\s*/>', content):
        new_content = re.sub(r'<ModSettings Class=\"RimAssistant\.RimAssistantSettings\"\s*/>',
                             '<ModSettings Class=\"RimAssistant.RimAssistantSettings\">\n\t\t<enableCheats>true</enableCheats>\n\t</ModSettings>', content)
    elif '<ModSettings Class=\"RimAssistant.RimAssistantSettings\">' in content:
        new_content = content.replace('<ModSettings Class=\"RimAssistant.RimAssistantSettings\">',
                                      '<ModSettings Class=\"RimAssistant.RimAssistantSettings\">\n\t\t<enableCheats>true</enableCheats>')
    else:
        new_content = content
    if '<agentKnowledgeEnabled>' in new_content:
        new_content = re.sub(r'<agentKnowledgeEnabled>.*?</agentKnowledgeEnabled>', '<agentKnowledgeEnabled>true</agentKnowledgeEnabled>', new_content)
    elif '</ModSettings>' in new_content:
        new_content = new_content.replace('</ModSettings>', '\t\t<agentKnowledgeEnabled>true</agentKnowledgeEnabled>\n\t</ModSettings>')
    if '<enableDevTools>' in new_content:
        new_content = re.sub(r'<enableDevTools>.*?</enableDevTools>', '<enableDevTools>true</enableDevTools>', new_content)
    elif '</ModSettings>' in new_content:
        new_content = new_content.replace('</ModSettings>', '\t\t<enableDevTools>true</enableDevTools>\n\t</ModSettings>')
    with open(fpath, 'w', encoding='utf-8') as f:
        f.write(new_content)
"
}

reset_cheats_config() {
    ts "resetting EnableCheats=false + AgentKnowledgeEnabled=false in mod config"
    # enableDevTools is intentionally NOT reset: the author keeps dev endpoints on
    # after runs; fresh installs default to false (RimAssistantSettings).
    python3 -c "
import os, re
cfg_dir = os.path.expanduser('~/.config/unity3d/Ludeon Studios/RimWorld by Ludeon Studios/Config')
fpath = os.path.join(cfg_dir, 'Mod_RimAssistant_RimAssistant_Mod.xml')
if not os.path.exists(fpath):
    raise SystemExit(0)
with open(fpath, 'r', encoding='utf-8') as f:
    content = f.read()
content = re.sub(r'<ModSettings Class=\"RimAssistant\.RimAssistantSettings\">\s*<enableCheats>.*?</enableCheats>\s*</ModSettings>',
                 '<ModSettings Class=\"RimAssistant.RimAssistantSettings\" />', content)
content = re.sub(r'\s*<enableCheats>.*?</enableCheats>', '', content)
content = re.sub(r'\s*<agentKnowledgeEnabled>.*?</agentKnowledgeEnabled>', '', content)
with open(fpath, 'w', encoding='utf-8') as f:
    f.write(content)
" 2>/dev/null || true
}

CHEATS_ENABLED_BY_US=0
ICONIFIER_PID=""
WATCHDOG_PID=""
DONE_FLAG=""
WD_LOG=""
SMOKE_ENDED=0
cleanup_on_exit() {
    [ -n "${WATCHDOG_PID:-}" ] && kill "$WATCHDOG_PID" 2>/dev/null || true
    [ -n "${DONE_FLAG:-}" ] && touch "$DONE_FLAG" 2>/dev/null || true
    rm -f "${WD_LOG:-}" 2>/dev/null || true
    if [ -n "$ICONIFIER_PID" ]; then
        kill "$ICONIFIER_PID" 2>/dev/null || true
    fi
    if [ "$CHEATS_ENABLED_BY_US" = 1 ]; then
        reset_cheats_config
    fi
    if [ "${SMOKE_ENDED:-0}" = 0 ] && [ "${GAME_WAS_RUNNING:-0}" = 0 ] && pgrep -x RimWorldLinux >/dev/null 2>&1; then
        pkill -x RimWorldLinux 2>/dev/null || true
        ts "cleanup: run_live.sh exiting before smoke finished — closed the game we launched"
    fi
}
trap cleanup_on_exit EXIT

# --- watchdog: never leave an orphaned game behind --------------------------
# Detached via setsid so it survives SIGKILL of run_live.sh (trap EXIT cannot
# run then). Polls every 5 s. Disarmed by DONE_FLAG (written by the main body
# once the smoke run has ended and the main body takes over cleanup).
# NOTE: sets the global WATCHDOG_PID; do NOT call it inside $(...) — the
# background job would inherit the command-substitution pipe and hang it.
start_smoke_watchdog() {
    local smoke_pid="$1" parent_pid="$2" done_flag="$3" wd_log="$4"
    setsid bash -c '
        smoke=$1; parent=$2; flag=$3; app=$4
        while true; do
            sleep 5
            [ -f "$flag" ] && exit 0
            if ! kill -0 "$smoke" 2>/dev/null; then
                if kill -0 "$parent" 2>/dev/null; then
                    sleep 2
                    [ -f "$flag" ] && exit 0
                    pkill -x RimWorldLinux 2>/dev/null
                    pkill -f "steam://rungameid/$app" 2>/dev/null
                    echo "[conveyor] WATCHDOG: smoke process $smoke died — closing the game"
                fi
                exit 0
            fi
            if ! kill -0 "$parent" 2>/dev/null; then
                # run_live.sh was SIGKILLed: let smoke finish or die, then close the game
                while kill -0 "$smoke" 2>/dev/null && [ ! -f "$flag" ]; do sleep 5; done
                if [ ! -f "$flag" ]; then
                    pkill -x RimWorldLinux 2>/dev/null
                    pkill -f "steam://rungameid/$app" 2>/dev/null
                    echo "[conveyor] WATCHDOG: conveyor parent died — closing the game"
                fi
                exit 0
            fi
        done
    ' _ "$smoke_pid" "$parent_pid" "$done_flag" "$APP_ID" >>"$wd_log" 2>&1 &
    WATCHDOG_PID=$!
}

# --- 0. never touch an author's running game -------------------------------
GAME_WAS_RUNNING=0
if pgrep -x RimWorldLinux >/dev/null; then
    GAME_WAS_RUNNING=1
    ts "RimWorld already running (author's session) — will NOT launch or kill it"
    if [ "$DO_DEPLOY" = 1 ]; then
        ts "game is running: skipping deploy (DLLs are loaded at startup anyway)"
        DO_DEPLOY=0
    fi
fi

# --- 1. deploy build into the game Mods dir --------------------------------
# Any write into 1.6/Assemblies/ goes through assert_game_closed_for_deploy + temp+mv (C8).
if [ "$DO_DEPLOY" = 1 ]; then
    ts "deploying ${REPO_DIR} -> ${MODS_DIR}"
    assert_game_closed_for_deploy || exit 1
    mkdir -p "${MODS_DIR}"
    for d in About 1.6 Libraries Defs; do
        [ -d "${REPO_DIR}/${d}" ] || continue
        assert_game_closed_for_deploy || exit 1
        if [ "$d" = "1.6" ]; then
            # the assemblies are not written by rsync into the live file: rsync copies everything except
            # Assemblies/*.dll|*.pdb, and deploy_dir_assemblies_atomic replaces them
            rsync -a --delete --exclude 'Assemblies/*.dll' --exclude 'Assemblies/*.pdb' \
                "${REPO_DIR}/${d}/" "${MODS_DIR}/${d}/" || {
                ts "deploy failed for ${d}" >&2; exit 1; }
            deploy_dir_assemblies_atomic "${REPO_DIR}/1.6/Assemblies" "${MODS_DIR}/1.6/Assemblies" || {
                ts "deploy failed for 1.6/Assemblies (C8)" >&2; exit 1; }
            continue
        fi
        rsync -a --delete "${REPO_DIR}/${d}/" "${MODS_DIR}/${d}/" || {
            ts "deploy failed for ${d}" >&2; exit 1; }
    done
    ts "deploy done"
fi

# --- 1b. enable cheats in mod config before launch -------------------------
if [ "$GAME_WAS_RUNNING" = 0 ]; then
    enable_cheats_config
    CHEATS_ENABLED_BY_US=1
fi

# --- 2. launch via Steam if not running ------------------------------------
if [ "$GAME_WAS_RUNNING" = 0 ]; then
    # F2: the game may be launched only in a clear window — empty pgrep and a closed Steam session
    wait_for_game_start_window || {
        ts "NOT launching the game (F2): the start window did not open within ${GAME_START_TIMEOUT}s" >&2
        # we did not launch anything — cleanup has no right to close someone else's game
        SMOKE_ENDED=1
        exit 1
    }
    ts "launching RimWorld via steam steam://rungameid/${APP_ID}"
    setsid steam "steam://rungameid/${APP_ID}" >/dev/null 2>&1 &
fi

# --- 3. smoke suite (health wait is built in, up to 180s) ------------------
# NO window keeper here on purpose. The Unity player is configured by the author
# to run in a background window (main thread keeps pumping unfocused — rimorcllm
# AGENTS.md), so the game must never be ACTIVATED during a run. The old keeper
# loop (xdotool windowactivate every 5s, commit 3180df0) stole focus constantly
# and was removed. Steam/game still grabs focus once when its window appears,
# so we iconify the window ONCE (minimize, never activate) right after launch.
if [ "$GAME_WAS_RUNNING" = 0 ]; then
    (
        for _ in $(seq 1 90); do
            wid=$(xdotool search --name "RimWorld" 2>/dev/null | tail -1)
            if [ -n "$wid" ]; then
                sleep 2   # let Unity finish window creation, then hide it once
                xdotool windowminimize "$wid" >/dev/null 2>&1 && \
                    ts "game window iconified once (no activation)" || \
                    ts "WARN: could not iconify game window ${wid}"
                break
            fi
            sleep 1
        done
    ) &
    ICONIFIER_PID=$!
fi

ts "running smoke suite"
DONE_FLAG="$(mktemp -t rimassistant_smoke_done.XXXXXX)"
rm -f "$DONE_FLAG"
WD_LOG="$(mktemp -t rimassistant_watchdog.XXXXXX)"
python3 "$SMOKE_TEST" &
SMOKE_PID=$!
WATCHDOG_PID=""
if [ "$GAME_WAS_RUNNING" = 0 ]; then
    start_smoke_watchdog "$SMOKE_PID" "$$" "$DONE_FLAG" "$WD_LOG"
fi
wait "$SMOKE_PID"
status=$?
ts "smoke suite exit=${status}"
# smoke has ended (pass or fail) — disarm the watchdog, cleanup is ours now
touch "$DONE_FLAG"
SMOKE_ENDED=1
if [ -n "$WATCHDOG_PID" ]; then
    kill "$WATCHDOG_PID" 2>/dev/null || true
fi
cat "$WD_LOG" 2>/dev/null || true

# smoke died or failed — never leave the game we launched hanging (regardless of --quit)
if [ "$status" -ne 0 ] && [ "$GAME_WAS_RUNNING" = 0 ]; then
    ts "smoke failed/died (exit=${status}) — closing the game we launched"
    pkill -x RimWorldLinux 2>/dev/null || true
    pkill -f "steam://rungameid/${APP_ID}" 2>/dev/null || true
    sleep 2
fi

# --- 3a. reset cheats config after smoke -----------------------------------
if [ "$CHEATS_ENABLED_BY_US" = 1 ]; then
    reset_cheats_config
    CHEATS_ENABLED_BY_US=0
fi

# --- 3b. screenshot of the in-game chat window (opened by smoke step 11) ----
# Window rules: NEVER activate the game window (author's AGENTS.md rule).
# For the screenshot we only need it mapped+visible: deiconify is a compositor
# state change, not a focus grab; if the WM still refuses, fall back to a
# full-screen capture. Saved into runs/ (gitignored).
RUNS_DIR="${REPO_DIR}/runs"
mkdir -p "$RUNS_DIR"
SHOT="${RUNS_DIR}/chat_window_$(date +%Y%m%d_%H%M%S).png"
if [ "$GAME_WAS_RUNNING" = 0 ]; then
    wid=$(xdotool search --name "RimWorld" 2>/dev/null | tail -1)
    if [ -n "$wid" ]; then
        xdotool windowmap "$wid" >/dev/null 2>&1 || true
        sleep 1
        if maim -i "$wid" "$SHOT" 2>/dev/null; then
            ts "chat window screenshot: ${SHOT}"
        else
            ts "WARN: window capture failed, falling back to full screen"
            maim "$SHOT" 2>/dev/null && ts "fullscreen screenshot: ${SHOT}" || ts "WARN: screenshot failed entirely"
        fi
    else
        ts "WARN: RimWorld window not found for screenshot"
    fi
fi

# --- 4. cleanup: only close a game we launched ourselves -------------------
if [ "$DO_QUIT" = 1 ] && [ "$GAME_WAS_RUNNING" = 0 ]; then
    ts "closing RimWorld (we launched it)"
    pkill -x RimWorldLinux || true
    sleep 3
    pgrep -x RimWorldLinux >/dev/null && ts "WARN: RimWorld still running" || ts "RimWorld closed"
elif [ "$DO_QUIT" = 1 ]; then
    ts "author's game was already running — leaving it open"
fi

exit "$status"
