#!/usr/bin/env bash
# proof-run.sh <check>: one of draw3d's live proof checks (docs/proof.md) on a tmc FFX instance.
#
#   esc      the PC Esc pause menu over 3D, field then battle (readout on: the NoInputs regression)
#   menu     the field menu: late / after post / overlay counts through the menu's capture frames
#   resize   Widerscreen live resize in battle: 1920x1080 -> 5120x1440 -> 1080x1440 -> 1920x1080, a shot 0.6 s after each
#   stress   dev.stress timing: the stats line's p50/mean/max per stress phase, field then battle
#   cost     the delegation callback's own cost with the demo + sample, then with nothing to draw
#
# Reaches its spot by a control checkpoint (never by playing, never save slot 0). Writes shots and a log to $OUT and
# restores draw3d's settings and the load order it changed. Environment (defaults: the maintainer's machine):
#   D3_FH_HOME   the Fahrenheit tree with the mods deployed (draw3d, its sample, Widerscreen, ff33.control, fps-unlock)
#   D3_INSTANCE  the tmc instance number (ff33.control listens on 27310 + N, tmc's ffx profile; display :100+N)
#   D3_PREPARE   ff33's scripts/tmc-prepare-fahrenheit.sh (tmc's --prepare hook for a Fahrenheit tree)
#   D3_CP        the control checkpoint to load (a Luca room 123 save copied into a free slot >= 200)
#   OUT          where shots and logs go (default /tmp/draw3d-proof-<check>)
set -u
check=${1:?usage: proof-run.sh esc|menu|resize|stress|cost}
root=$(cd "$(dirname "$0")/../.." && pwd)
H=${D3_FH_HOME:-/data/ff33-wt/fh-draw3d}
N=${D3_INSTANCE:-27}
PORT=$((27310 + N))
PREPARE=${D3_PREPARE:-/data/projects/ff33/scripts/tmc-prepare-fahrenheit.sh}
CP=${D3_CP:-CP-draw3d-luca-123}
DISP=:$((100 + N))
O=${OUT:-/tmp/draw3d-proof-$check}
mkdir -p "$O"
c() { python3 -I "$root/scripts/live/ctl.py" "$PORT" "$@"; }
X() { env -i PATH=/usr/bin:/bin DISPLAY=$DISP "$@"; }
CFG=$H/config/global/xertrov.draw3d/Xertrov.Draw3D.Draw3DModule.json
cp "$CFG" "$O/draw3d.json.orig"; cp "$H/mods/loadorder" "$O/loadorder.orig"
trap 'cp "$O/draw3d.json.orig" "$CFG"; cp "$O/loadorder.orig" "$H/mods/loadorder"; tmc stop --game ffx -i '"$N"' >/dev/null 2>&1' EXIT

settings() {   # settings <stress 0|1> <demo 0|1> <hud 0|1>
    python3 -I - "$CFG" "$@" <<'PY'
import json, sys
p, stress, demo, hud = sys.argv[1], *(a == "1" for a in sys.argv[2:])
d = json.load(open(p))
k = "Xertrov.Draw3D.Draw3DModule."
d[k + "dev.stress"], d[k + "dev.demo"], d[k + "debug.hud"] = stress, demo, hud
json.dump(d, open(p, "w"), indent=4)
PY
}
boot() {   # boot <note> [display size]
    tmc stop --game ffx -i "$N" 2>&1 | tail -1
    FF33_FH_HOME=$H FF33_MAX_FPS=120 tmc launch --game ffx -i "$N" --holder ffx-draw3d --note "draw3d proof: $1" \
        --prepare "$PREPARE" --exe "$H/bin/fhstage0.exe" --exe-arg '{game_exe}' \
        --max-fps 120 --resolution 1920x1080 --display-size "${2:-1920x1080}" 2>&1 | tail -1
    for _ in $(seq 1 60); do c state '{}' 3 2>/dev/null | grep -q '"mode":"title"' && break; sleep 1; done
    sleep 2
    for _ in 1 2 3 4 5; do
        c press '{"button":"confirm"}' 5 >/dev/null
        for _ in $(seq 1 10); do c state '{}' 3 | grep -q '"load_menu_open":true' && break 2; sleep 0.5; done
    done
    c checkpoint.load "{\"cp\":\"$CP\"}" 90 >/dev/null
    for _ in $(seq 1 40); do c state '{}' 3 2>/dev/null | grep -q '"field_control":true' && break; sleep 1; done
    WIN=$(X xdotool search --name "FINAL FANTASY" | head -1)
}
shot() { X import -silent -window "$WIN" "$O/$1.png"; }
mode() { c state '{}' 3 | python3 -I -c 'import json,sys; print(json.load(sys.stdin)["result"].get("mode"))'; }
battle() {
    c battle.start '{"field":8,"encounter":0}' 10 >/dev/null
    for _ in $(seq 1 30); do c state '{}' 3 2>/dev/null | grep -q '"can_act":true' && break; sleep 1; done
}
stats() {   # the draw3d log's stats lines, trimmed to the given fields
    local log; log=$(ls -td "$H"/logs/2026* | head -1)/Xertrov.Draw3D.Draw3DModule.log
    echo "== $(grep -ho '0\.1\.0+[0-9a-f]\{7\}' "$log" | head -1)  load $(cut -d' ' -f1-3 /proc/loadavg)"
    grep -h "Error\|Warning" "$log" | cut -c1-160 | head -3
    grep -h "stats:" "$log" | sed -E 's/^([0-9-]+ [0-9:]+)Z.*stats: /\1 /' | grep -oE "^[0-9-]+ [0-9:]+|$1" \
        | paste -sd' ' | sed -E 's/ ([0-9]{4}-[0-9]{2}-[0-9]{2} )/\n\1/g'
}
esc_try() {   # esc_try <label>: one Escape, expect mode paused, shots, close
    c key '{"key":"escape","hold_ms":120}' 5 >/dev/null; sleep 2
    echo "$1: after Escape the mode is $(mode)"; shot "$1-open"
    c key '{"key":"escape","allow_paused":true}' 5 >/dev/null; sleep 2
    echo "$1: after closing the mode is $(mode)"
}

case $check in
esc)
    settings 0 1 1; boot "Esc pause menu over 3D"
    sleep 5; esc_try field
    battle; sleep 2; esc_try battle
    stats "frames [0-9]+|faults [0-9/]+" ;;
menu)
    settings 0 1 1; boot "field menu capture frames"
    sleep 12; shot menu-field
    c menu.open '{}' 25 >/dev/null; sleep 14; shot menu-open
    c menu.close '{}' 25 >/dev/null; sleep 12
    stats "frames [0-9]+|faults [0-9/]+|late [0-9/]+|after post [0-9/]+|overlay [0-9]+ drawn, [0-9]+ superseded" ;;
resize)
    settings 0 1 1; boot "live resize" 5200x1500
    battle; sleep 3; shot resize-start
    for sz in "5120 1440" "1080 1440" "1920 1080"; do
        set -- $sz
        X xdotool windowsize "$WIN" "$1" "$2"
        sleep 0.6; shot "resize-$1-first"; sleep 4; shot "resize-$1-settled"
    done
    grep -h "commit_window_size" "$(ls -td "$H"/logs/2026* | head -1)/Xertrov.Widerscreen.WiderscreenModule.log" | sed -E 's/.*\): //'
    stats "frames [0-9]+|faults [0-9/]+|reclaimed [0-9]+|after post [0-9/]+" ;;
stress)
    settings 1 0 1; boot "stress timing"
    sleep 42; shot stress-field
    battle; sleep 44; shot stress-battle
    stats "frames [0-9]+|faults [0-9/]+|vertices [0-9]+|gpu us [^(]*|stress Line phase: build us p50/mean/max [0-9/]+ \([0-9]+\)|stress Lines\(span\) phase: build us p50/mean/max [0-9/]+ \([0-9]+\)" ;;
cost)
    settings 0 1 1; boot "delegation cost (demo + sample)"
    sleep 30; battle; sleep 35
    stats "frames [0-9]+|faults [0-9/]+|build us p50/mean/max [0-9/]+ \([0-9]+\)|delegation us p50/mean/max \(the callback less the build\) [0-9/-]+ \([0-9]+\)"
    settings 0 0 1; grep -v '^xertrov.draw3d-sample$' "$O/loadorder.orig" > "$H/mods/loadorder"
    boot "delegation cost (nothing to draw)"
    sleep 35
    stats "frames [0-9]+|empty [0-9]+|faults [0-9/]+|delegation us p50/mean/max \(the callback less the build\) [0-9/-]+ \([0-9]+\)" ;;
*) echo "unknown check $check" >&2; exit 2 ;;
esac
echo "shots and logs: $O"
