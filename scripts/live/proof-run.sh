#!/usr/bin/env bash
# proof-run.sh <check>: one of draw3d's live proof checks (docs/proof.md) on a tmc FFX instance.
#
#   esc      the PC Esc pause menu over 3D, field then battle (readout on: the NoInputs regression)
#   menu     the field menu: late and after post counts through the menu's capture frames
#   resize   Widerscreen live resize in battle: 1920x1080 -> 5120x1440 -> 1080x1440 -> 1920x1080
#   stress   dev.stress timing: the stats line's p50/p99/mean/max per stress phase, field then battle
#   cost     the delegation callback's own cost with the demo + sample, then with nothing to draw
#
# Use an assigned scratch slot and a private Fahrenheit home with ff33.control and ff33.devtools in mods/loadorder.
# checkpoint.load is in devtools. Checkpoints live under FF33_CHECKPOINT_ROOT (the game's environment), default
# /data/ff33-scratch/ffx-saves/checkpoints. This runner never uses or writes save slot 0; the game can still autosave
# in its scratch prefix. The runner only stops an instance it launched. Do not hand off the slot during the run.
# Environment (defaults: the maintainer's machine):
#   D3_FH_HOME   private Fahrenheit tree with the deployed mods (draw3d, its sample, Widerscreen, fps-unlock, above)
#   D3_INSTANCE  scratch tmc slot (default 27); D3_ALLOW_INSTANCE must equal it for 20, 22-26, 28-29 (never 21)
#   D3_PREPARE   ff33's scripts/tmc-prepare-fahrenheit.sh (tmc's --prepare hook for a Fahrenheit tree)
#   D3_CP        control checkpoint to load (default: Luca bridge, room 123; loads from a scratch slot >= 200)
#   D3_CTL       path to ctl.py (override for tests)
#   OUT          where shots and raw logs go (default /tmp/draw3d-proof-<check>)
# Game-free regression tests: bash scripts/live/test-proof-run.sh
set -euo pipefail

say_error() { printf 'proof-run: %s\n' "$*" >&2; }
die() { say_error "$@"; exit 1; }

(( $# == 1 )) || die 'usage: proof-run.sh esc|menu|resize|stress|cost'
check=$1
case $check in
    esc|menu|resize|stress|cost) ;;
    *) die "unknown check: $check" ;;
esac
N=${D3_INSTANCE-27}
case $N in
    27) ;;
    20|2[2-689]) [[ ${D3_ALLOW_INSTANCE-} == "$N" ]] || die "instance $N requires D3_ALLOW_INSTANCE=$N" ;;
    *) die "instance $N is not an allowed scratch slot" ;;
esac
H=${D3_FH_HOME:-/data/ff33-wt/fh-draw3d}
[[ -d $H/mods/xertrov.draw3d ]] || die "missing draw3d deployment at $H/mods/xertrov.draw3d"
H=$(cd -- "$H" && pwd -P)
CFG=$H/config/global/xertrov.draw3d/Xertrov.Draw3D.Draw3DModule.json
ORDER=$H/mods/loadorder
for file in "$CFG" "$ORDER"; do
    [[ -f $file && ! -L $file && -r $file ]] || die "missing or unsafe settings file: $file"
done
for mod in ff33.control ff33.devtools; do
    grep -Fxq -- "$mod" "$ORDER" || die "$mod must be in $ORDER"
done
PORT=$((27310 + N))
DISP=:$((100 + N))
PREPARE=${D3_PREPARE:-/data/projects/ff33/scripts/tmc-prepare-fahrenheit.sh}
CP=${D3_CP:-CP-draw3d-luca-123}
CTL=${D3_CTL:-$(dirname -- "$0")/ctl.py}
[[ -f $CTL && -r $CTL ]] || die "control client not readable: $CTL"
O=${OUT:-/tmp/draw3d-proof-$check}

slot_status() {  # tmc's non-TM status is an array; -i asks for a row even if cold.
    local rows
    rows=$(timeout 15s tmc list --game ffx -i "$N" --json) || return 1
    python3 -I -c '
import json, sys
report = json.load(sys.stdin)
assert report["game"] == "ffx"
row, = report["instances"]
assert row["instance"] == int(sys.argv[1]) and row["game"] == "ffx"
assert isinstance(row["phase"], str) and isinstance(row["ready"], bool) and isinstance(row["game_pids"], list)
if sys.argv[2] == "cold":
    good = row["phase"] == "cold" and not row["ready"] and not row["game_pids"]
else:
    good = row.get("slug") == sys.argv[2]
sys.exit(0 if good else 1)
' "$N" "$1" <<< "$rows"
}
require_cold() {
    slot_status cold || die "FFX instance $N is not cold or its tmc status could not be verified"
    python3 -I - "$PORT" <<'PY' || die "control port $PORT is occupied or its status could not be verified"
import socket, sys
try:
    with socket.create_connection(("127.0.0.1", int(sys.argv[1])), timeout=1):
        sys.exit(1)
except ConnectionRefusedError:
    pass
PY
}

# Serialize proof runs using either the same home or the same slot. tmc has its own lifecycle lock,
# but no compare-and-stop CLI: the operator must still keep the slot reserved until this run ends.
exec {home_lock}<"$H"
flock -n "$home_lock" || die "another proof is using $H"
require_cold
exec {slot_lock}>>"${XDG_RUNTIME_DIR:-$HOME}/.draw3d-proof-ffx-$N.lock"
flock -n "$slot_lock" || die "another proof is using FFX instance $N"

owned=0
verified_backup=0
backup=
stop_owned() {
    if (( ! owned )); then return 0; fi
    slot_status "$slug" || { say_error "FFX instance $N no longer matches $slug; refusing to stop it"; return 1; }
    tmc stop --game ffx -i "$N" || { say_error "could not stop owned FFX instance $N ($slug)"; return 1; }
    owned=0
}
restore() { # Replace each file atomically, then check the installed bytes.
    local saved=$1 destination=$2 tmp
    tmp=$(mktemp -- "$destination.proof-XXXXXXXX") || return 1
    if cp -p -- "$saved" "$tmp" && mv -fT -- "$tmp" "$destination" && cmp -s -- "$saved" "$destination"; then
        return 0
    fi
    rm -f -- "$tmp"
    return 1
}
cleanup() {
    local status=$? failed=0
    trap - EXIT
    trap '' INT TERM
    if ! stop_owned; then
        # A game may still be writing. Leave verified recovery copies rather than racing it.
        failed=1
    elif (( verified_backup )); then
        restore "$backup/draw3d.json" "$CFG" || { say_error "RESTORE FAILED: $CFG"; failed=1; }
        restore "$backup/loadorder" "$ORDER" || { say_error "RESTORE FAILED: $ORDER"; failed=1; }
    fi
    if (( failed )); then
        say_error "CLEANUP FAILED: backups kept at $backup; restore after the instance is stopped"
        exit 1
    fi
    if [[ -n $backup ]]; then rm -rf -- "$backup" || exit 1; fi
    if (( status == 0 )); then printf 'shots and logs: %s\n' "$O"; fi
    exit "$status"
}
arm_signals() {
    trap 'exit 130' INT
    trap 'exit 143' TERM
}
trap cleanup EXIT
arm_signals
backup=$(mktemp -d "${TMPDIR:-/tmp}/draw3d-proofrun.XXXXXXXX")
for pair in draw3d.json loadorder; do
    file=$CFG; [[ $pair != loadorder ]] || file=$ORDER
    cp -p -- "$file" "$backup/$pair"
    cmp -s -- "$file" "$backup/$pair" || die "backup verification failed: $file"
done
verified_backup=1
mkdir -p -- "$O"

checked_response() { # Never accept a truthy value in place of the JSON boolean true.
    python3 -I -c 'import json, sys; sys.exit(json.load(sys.stdin).get("ok") is not True)' <<< "$1"
}
# Never carry a caller's live-port override into the guarded control client.
request() { env -u D3_ALLOW_PORT timeout --foreground "$(( $3 + 2 ))s" python3 -I "$CTL" "$PORT" "$@"; }
rpc() {
    local answer
    if ! answer=$(request "$@") || ! checked_response "$answer"; then
        die "RPC $1 failed: ${answer:-no response}"
    fi
    printf '%s\n' "$answer"
}
X() { env -i PATH="$PATH" DISPLAY=$DISP timeout --foreground 10s "$@"; }
shot() {
    local path=$O/$1.png
    rm -f -- "$path"
    X import -silent -window "$WIN" "$path" && [[ -s $path ]] || die "screenshot failed: $path"
}

result_matches() {
    python3 -I -c '
import json, sys
result = json.load(sys.stdin)["result"]
want = json.loads(sys.argv[1])
sys.exit(not isinstance(result, dict) or any(result.get(k) != v for k, v in want.items()))
' "$1"
}
wait_state() { # Poll a bounded number of times; an RPC rejection is not a state mismatch.
    local label=$1 attempts=$2 want=$3 answer i
    for (( i=0; i<attempts; i++ )); do
        answer=$(rpc state '{}' 3) || exit 1
        if result_matches "$want" <<< "$answer"; then return 0; fi
        sleep 0.5
    done
    die "timed out waiting for $label; last state: $answer"
}
initial_state() { # Only connection errors are expected before the control socket comes up.
    local answer rc i
    for (( i=0; i<60; i++ )); do
        rc=0
        answer=$(request state '{}' 3) || rc=$?
        if (( rc == 0 )) && checked_response "$answer"; then printf '%s\n' "$answer"; return 0; fi
        if (( rc != 2 )) || ! python3 -I -c '
import json, sys
r = json.load(sys.stdin)
sys.exit(r.get("ok") is not False or r.get("error", {}).get("code") != "connect")
' <<< "$answer"; then
            die "RPC state failed during boot: ${answer:-no response}"
        fi
        sleep 1
    done
    die "timed out waiting for control on port $PORT"
}

settings() { # settings <stress 0|1> <demo 0|1> <hud 0|1>
    python3 -I - "$CFG" "$@" <<'PY'
import json, sys
p, stress, demo, hud = sys.argv[1], *(a == "1" for a in sys.argv[2:])
with open(p) as f:
    d = json.load(f)
k = "Xertrov.Draw3D.Draw3DModule."
d[k + "dev.stress"], d[k + "dev.demo"], d[k + "debug.hud"] = stress, demo, hud
with open(p, "w") as f:
    json.dump(d, f, indent=4)
PY
}

log_dirs() {
    local dir
    for dir in "$H"/logs/[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]_[0-9][0-9][0-9][0-9][0-9][0-9]; do
        if [[ -d $dir ]]; then printf '%s\n' "$dir"; fi
    done
}
new_log_dir() {
    local before=$1 listing dir found i
    for (( i=0; i<30; i++ )); do
        listing=$(log_dirs)
        found=
        while IFS= read -r dir; do
            if [[ -z $dir ]] || grep -Fxq -- "$dir" <<< "$before"; then continue; fi
            [[ -z $found ]] || die 'multiple new Fahrenheit log directories; refusing ambiguous evidence'
            found=$dir
        done <<< "$listing"
        if [[ -n $found ]]; then printf '%s\n' "$found"; return 0; fi
        sleep 1
    done
    die 'timed out waiting for a new Fahrenheit log directory'
}

boot() { # boot <note> [display size]
    local before state windows cp_args loaded checkpoint_room signal_status=0
    (( ! owned )) || die 'previous proof leg is still running'
    require_cold
    before=$(log_dirs) # Snapshot all old names, not just the newest; reusing one is never evidence.
    slug=$(python3 -I -c 'import uuid; print("draw3d-proof-" + uuid.uuid4().hex)')
    # tmc's wait-for-window can fail after spawning. Ask it only to spawn, then own and poll that run ourselves.
    # Defer signal exits until the launch result has been recorded.
    trap 'signal_status=130' INT
    trap 'signal_status=143' TERM
    if FF33_FH_HOME=$H FF33_MAX_FPS=120 tmc launch --game ffx -i "$N" --wait 0 \
        --holder ffx-draw3d --slug "$slug" --note "draw3d proof: $1" \
        --prepare "$PREPARE" --exe "$H/bin/fhstage0.exe" --exe-arg '{game_exe}' \
        --max-fps 120 --resolution 1920x1080 --display-size "${2:-1920x1080}"; then
        owned=1
    fi
    arm_signals
    (( signal_status == 0 )) || exit "$signal_status"
    (( owned )) || die "launch failed for FFX instance $N"
    slot_status "$slug" || die "could not verify new FFX instance $N ($slug)"

    state=$(initial_state) || exit 1
    if ! result_matches '{"load_menu_open":true}' <<< "$state"; then
        if ! result_matches '{"mode":"title"}' <<< "$state"; then
            rpc key '{"key":"b"}' 5 >/dev/null
            wait_state title 120 '{"mode":"title"}'
        fi
        sleep 2
        menu_rpc menu.go '{"row":1}'
        rpc press '{"button":"confirm"}' 5 >/dev/null
        wait_state 'the load menu' 30 '{"load_menu_open":true}'
    fi
    LOG_DIR=$(new_log_dir "$before") || exit 1
    cp_args=$(python3 -I -c 'import json, sys; print(json.dumps({"cp": sys.argv[1]}))' "$CP")
    loaded=$(rpc checkpoint.load "$cp_args" 90) || exit 1
    checkpoint_room=$(python3 -I -c '
import json, sys
r = json.load(sys.stdin)["result"]["compare"]["room"]
if r["want"] != r["got"] or int(r["want"]) != r["want"]:
    sys.exit(1)
print(int(r["want"]))
' <<< "$loaded") || die "checkpoint $CP did not land in its expected room: $loaded"
    wait_state "field control in checkpoint room $checkpoint_room" 80 \
        "{\"mode\":\"field\",\"field_control\":true,\"room_id\":$checkpoint_room}"
    windows=$(X xdotool search --onlyvisible --name 'FINAL FANTASY') || die 'xdotool could not find the game window'
    WIN=${windows%%$'\n'*}
    [[ $WIN =~ ^[0-9]+$ ]] || die 'xdotool returned no game window ID'
}

menu_rpc() {
    local result
    result=$(rpc "$1" "$2" 25) || exit 1
    result_matches '{"done":true}' <<< "$result" || die "RPC $1 did not complete: $result"
}
battle() {
    rpc battle.start '{"field":8,"encounter":0}' 10 >/dev/null
    wait_state 'a battle command window' 60 '{"mode":"battle","can_act":true}'
}

stats() { # Each requested field must appear in a stats line (not necessarily all on the same line).
    local label=$1 log=$O/$1-draw3d.log
    shift
    cp -- "$LOG_DIR/Xertrov.Draw3D.Draw3DModule.log" "$log" || die "missing draw3d log in $LOG_DIR"
    python3 -I - "$log" "$label" "$@" <<'PY'
import re, sys
from pathlib import Path

log, label, *patterns = sys.argv[1:]
lines = Path(log).read_text(errors="replace").splitlines()
fields = [re.compile(p) for p in patterns]
combined = re.compile("|".join(patterns))
metrics = [(line, line.split("stats: ", 1)[1]) for line in lines if "stats: " in line]
missing = [field.pattern for field in fields if not any(field.search(text) for _, text in metrics)]
if missing:
    sys.exit(f"proof-run: no matching stats in {log} for: {', '.join(missing)}")
version = next((m[0] for line in lines if (m := re.search(r"0\.1\.0\+[0-9a-f]{7}", line))), "unknown version")
load = " ".join(Path("/proc/loadavg").read_text().split()[:3])
print(f"== {label}: {version}  load {load}")
for line in [line for line in lines if "Error" in line or "Warning" in line][:3]:
    print(line[:160])
for line, text in metrics:
    matches = combined.findall(text)
    if matches:
        print(line.split("Z", 1)[0], *matches)
PY
}

esc_try() { # One Escape, observe the pause mode, capture, then prove it resumed the starting mode.
    rpc key '{"key":"escape","hold_ms":120}' 5 >/dev/null
    wait_state 'mode paused after Escape' 10 '{"mode":"paused"}'
    printf '%s: after Escape the mode is paused\n' "$1"
    shot "$1-open"
    rpc key '{"key":"escape","allow_paused":true}' 5 >/dev/null
    wait_state "mode $1 after closing Escape" 10 "{\"mode\":\"$1\"}"
    printf '%s: after closing the mode is %s\n' "$1" "$1"
}

frames='frames [0-9]+'
faults='faults [0-9]+/[0-9]+'
after_post='after post [0-9]+/[0-9]+/[0-9]+'
timing=' p50/p99/mean/max -?[0-9]+/-?[0-9]+/-?[0-9]+/-?[0-9]+'
samples=' \([0-9]+\)'
build_values="$timing over 1000: [0-9]+$samples"
exclusive="delegation us \(exclusive: the callback less the build\)$timing over 50: [0-9]+$samples"
inclusive="delegation us \(inclusive: the whole callback\)$timing$samples"
case $check in
esc)
    settings 0 1 1; boot 'Esc pause menu over 3D'
    sleep 5; esc_try field
    battle; sleep 2; esc_try battle
    stats esc "$frames" "$faults" ;;
menu)
    settings 0 1 1; boot 'field menu capture frames'
    sleep 12; shot menu-field
    menu_rpc menu.open '{}'
    wait_state 'the field menu' 10 '{"mode":"menu"}'
    sleep 14; shot menu-open
    menu_rpc menu.close '{}'
    wait_state 'field mode after closing the menu' 10 '{"mode":"field"}'
    sleep 12
    stats menu "$frames" "$faults" 'late [0-9]+/[0-9]+/[0-9]+' "$after_post" ;;
resize)
    settings 0 1 1; boot 'live resize' 5200x1500
    battle; sleep 3; shot resize-start
    for sz in '5120 1440' '1080 1440' '1920 1080'; do
        read -r width height <<< "$sz"
        X xdotool windowsize --sync "$WIN" "$width" "$height" || die "resize failed: $sz"
        sleep 0.6; shot "resize-$width-first"; sleep 4; shot "resize-$width-settled"
    done
    cp -- "$LOG_DIR/Xertrov.Widerscreen.WiderscreenModule.log" "$O/resize-widerscreen.log"
    grep -h 'commit_window_size' "$O/resize-widerscreen.log" | sed -E 's/.*\): //' || die 'no Widerscreen resize commits in the pinned log'
    stats resize "$frames" "$faults" 'reclaimed [0-9]+' "$after_post" ;;
stress)
    settings 1 0 1; boot 'stress timing'
    sleep 42; shot stress-field
    battle; sleep 44; shot stress-battle
    stats stress "$frames" "$faults" 'vertices [0-9]+' 'gpu us [^(]*' \
        "stress Line phase: build us$build_values" \
        "stress Lines\(span\) phase: build us$build_values" ;;
cost)
    settings 0 1 1; boot 'delegation cost (demo + sample)'
    sleep 30; battle; sleep 35
    stats cost-demo "$frames" "$faults" "build us$build_values" "$exclusive" "$inclusive"
    stop_owned || die 'cannot start the second cost leg'
    settings 0 0 1
    sed '/^xertrov\.draw3d-sample$/d' "$backup/loadorder" > "$ORDER"
    boot 'delegation cost (nothing to draw)'
    sleep 35
    stats cost-empty "$frames" 'empty [0-9]+' "$faults" "$exclusive" "$inclusive" ;;
esac
