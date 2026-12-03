#!/usr/bin/env bash
# Run from anywhere: bash scripts/live/test-proof-run.sh (no game or X server).
set -euo pipefail
runner=$(cd -- "$(dirname -- "$0")" && pwd)/proof-run.sh
scratch=$(mktemp -d "${TMPDIR:-/tmp}/draw3d-proofrun-test.XXXXXXXX")
trap 'rm -rf -- "$scratch"' EXIT
mkdir "$scratch/bin"
export FAKE_ROOT=$scratch

cat > "$scratch/bin/tmc" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
printf '%s\n' "$1" >> "$FAKE_ROOT/calls"
case $1 in
    list)
        phase=cold pids='[]' ready=false slug=null
        if [[ $FAKE_CASE == occupied ]]; then
            phase=launching pids='[1234]'
        elif [[ -f $FAKE_ROOT/slug ]]; then
            phase=ready pids='[4321]' ready=true
            slug=$(<"$FAKE_ROOT/slug")
        fi
        printf '{"game":"ffx","instances":[{"instance":%s,"game":"ffx","phase":"%s","game_pids":%s,"ready":%s,"slug":%s}]}\n' \
            "$D3_INSTANCE" "$phase" "$pids" "$ready" "$slug"
        ;;
    launch)
        [[ $FAKE_CASE != launch-fail ]]
        if [[ $FAKE_CASE == second-launch-fail && -f $FAKE_ROOT/once ]]; then exit 44; fi
        while [[ $1 != --slug ]]; do shift; done
        printf '"%s"\n' "$2" > "$FAKE_ROOT/slug"
        # tmc failed after it spawned the game: the slot carries the slug, so the run owns it and must stop it.
        if [[ $FAKE_CASE == partial-launch ]]; then exit 45; fi
        # The stress gate runs without the sample: record the load order the game started with.
        cp -- "$D3_FH_HOME/mods/loadorder" "$FAKE_ROOT/launch-loadorder"
        touch "$FAKE_ROOT/once"
        printf 'save_menu\n' > "$FAKE_ROOT/mode"
        if [[ $FAKE_CASE != missing-log ]]; then
            dir=$D3_FH_HOME/logs/20260101_00000$(grep -c '^launch$' "$FAKE_ROOT/calls")
            mkdir "$dir"
            printf '%s\n' '2026-01-01 00:00:03Z | [Info] version 0.1.0+abcdef0' > "$dir/Xertrov.Draw3D.Draw3DModule.log"
            case $FAKE_CASE in
                missing-stats) ;;
                old-stats)
                    printf '%s\n' '2026-01-01 00:00:13Z | [Info] stats: frames 100, faults 0/0, build us p50/mean/max 5/6/7 (100), delegation us p50/mean/max (the callback less the build) 1/2/3 (100)' >> "$dir/Xertrov.Draw3D.Draw3DModule.log"
                    ;;
                stress)
                    printf '%s\n' \
                        '2026-01-01 00:00:13Z | [Info] stats: frames 100, faults 0/0, vertices 120000, gpu us world 0.2 (read 100), stress Line phase: build us p50/p99/mean/max 900/1400/930/1500 over 1000: 10 (100)' \
                        '2026-01-01 00:00:23Z | [Info] stats: frames 200, faults 0/0, vertices 120000, gpu us world 0.2 (read 200), stress Lines(span) phase: build us p50/p99/mean/max 700/800/730/950 over 1000: 0 (100), delegation us (exclusive: the callback less the build) p50/p99/mean/max 15/40/17/60 over 50: 1 (200), delegation us (inclusive: the whole callback) p50/p99/mean/max 800/1500/850/1600 (200)' >> "$dir/Xertrov.Draw3D.Draw3DModule.log"
                    ;;
                stress-no-callback)
                    printf '%s\n' \
                        '2026-01-01 00:00:13Z | [Info] stats: frames 100, faults 0/0, vertices 120000, gpu us world 0.2 (read 100), stress Line phase: build us p50/p99/mean/max 900/1400/930/1500 over 1000: 10 (100)' \
                        '2026-01-01 00:00:23Z | [Info] stats: frames 200, faults 0/0, vertices 120000, gpu us world 0.2 (read 200), stress Lines(span) phase: build us p50/p99/mean/max 700/800/730/950 over 1000: 0 (100)' >> "$dir/Xertrov.Draw3D.Draw3DModule.log"
                    ;;
                *)
                    printf '%s\n' '2026-01-01 00:00:13Z | [Info] stats: frames 100, empty 0, faults 0/0, packets 2 (reclaimed 0, strays 0), late 90/89/1, after post 80/78/2, build us p50/p99/mean/max 5/6/6/7 over 1000: 0 (100), delegation us (exclusive: the callback less the build) p50/p99/mean/max 1/2/2/3 over 50: 0 (100), delegation us (inclusive: the whole callback) p50/p99/mean/max 6/8/8/10 (100)' >> "$dir/Xertrov.Draw3D.Draw3DModule.log"
                    ;;
            esac
            ws=$dir/Xertrov.Widerscreen.WiderscreenModule.log
            commit() { printf '2026-01-01 00:00:%s | [Info] WiderscreenModule.Resize.cs:350 (commit_window_size): resize frame %s: client %s, back buffer %s, scene 1x1, thread 1, resize 9.00 ms, interval 16.00 ms\n' "$@" >> "$ws"; }
            case $FAKE_CASE in
                resize)
                    commit 20Z 2 1912x1046 1912x1046
                    commit 21Z 3 5120x1440 5120x1440; commit 22Z 4 1080x1440 1080x1440; commit 23Z 5 1920x1080 1920x1080 ;;
                resize-partial)
                    commit 21Z 3 5120x1440 5120x1440; commit 22Z 4 1080x1440 1080x1440 ;;
                resize-error)
                    commit 21Z 3 5120x1440 5120x1440; commit 22Z 4 1080x1440 1080x1440; commit 23Z 5 1920x1080 1920x1080
                    printf '%s\n' '2026-01-01 00:00:22Z | [Error] WiderscreenModule.Resize.cs:326 (commit_window_size): resize: asked for 1080x1440 but back buffer is 5120x1440 (FFX resize result 0)' >> "$ws" ;;
                resize-mismatch)
                    commit 21Z 3 5120x1440 5120x1440; commit 22Z 4 1080x1440 1088x1440; commit 23Z 5 1920x1080 1920x1080 ;;
                *) : > "$ws" ;;
            esac
        fi
        ;;
    stop)
        [[ -f $FAKE_ROOT/slug ]]
        rm -- "$FAKE_ROOT/slug"
        # Simulate Fahrenheit flushing settings at shutdown. A prior restore is lost.
        printf '{"shutdown": true}\n' > "$D3_FH_HOME/config/global/xertrov.draw3d/Xertrov.Draw3D.Draw3DModule.json"
        printf 'shutdown.wrote.loadorder\n' >> "$D3_FH_HOME/mods/loadorder"
        ;;
    *) exit 99 ;;
esac
SH

cat > "$scratch/bin/ctl.py" <<'PY'
import json
import os
from pathlib import Path
import signal
import sys

root = Path(os.environ["FAKE_ROOT"])
case = os.environ["FAKE_CASE"]
mode = root / "mode"
cmd, args = sys.argv[2], json.loads(sys.argv[3])
with (root / "rpc").open("a") as calls:
    print(sys.argv[1], cmd, file=calls)
assert "D3_ALLOW_PORT" not in os.environ, "runner passed through live port override"
result = {}
if cmd == "state":
    current = mode.read_text().strip()
    result = dict(mode=current, load_menu_open=current == "save_menu", room_id=123,
                  field_control=current == "field", can_act=current == "battle")
elif cmd == "checkpoint.load":
    if case == "rpc-fail":
        # A client that exits 0 must not make a rejected RPC look successful.
        print('{"ok":false,"error":{"code":"test"}}')
        sys.exit(0)
    if case == "term":
        os.kill(int(os.environ["FAKE_RUNNER_PID"]), signal.SIGTERM)
    mode.write_text("field")
    result = {"compare": {"room": {"want": 123, "got": 124 if case == "wrong-room" else 123}}}
elif cmd == "battle.start":
    mode.write_text("battle")
elif cmd == "key" and args["key"] == "escape" and case != "wrong-mode":
    if args.get("allow_paused"):
        mode.write_text((root / "resume").read_text())
    else:
        (root / "resume").write_text(mode.read_text())
        mode.write_text("paused")
elif cmd in ("menu.open", "menu.close"):
    mode.write_text("menu" if cmd == "menu.open" else "field")
    result = {"done": True}
print(json.dumps(dict(ok=True, result=result)))
PY

# Even a regression that ignores D3_CTL must not connect to a real game. Stub the bare
# TCP preflight too, so these cases don't depend on ports on the test host.
export REAL_PYTHON=/usr/bin/python3
cat > "$scratch/bin/python3" <<'SH'
#!/usr/bin/env bash
if [[ $1 == -I && $2 == */ctl.py ]]; then
    exec "$REAL_PYTHON" -I "$FAKE_ROOT/bin/ctl.py" "${@:3}"
elif [[ $1 == -I && $2 == - && $# == 3 ]]; then
    printf '%s preflight\n' "$3" >> "$FAKE_ROOT/rpc"
    [[ $FAKE_CASE != occupied-port ]]
else
    exec "$REAL_PYTHON" "$@"
fi
SH
printf '#!/bin/sh\nexit 0\n' > "$scratch/bin/sleep"
printf '#!/bin/sh\n[ ! -e "%s/flag-window-fail" ] || exit 1\nprintf "123\\n456\\n"\n' "$scratch" > "$scratch/bin/xdotool"
printf '#!/bin/bash\n[[ ! -e "%s/flag-shot-fail" ]] || exit 1\nprintf "fake image\\n" > "${@: -1}"\n' "$scratch" > "$scratch/bin/import"
chmod +x "$scratch/bin/"{tmc,python3,sleep,xdotool,import}
export PATH="$scratch/bin:/usr/bin:/bin" D3_CTL="$scratch/bin/ctl.py" TMPDIR="$scratch" XDG_RUNTIME_DIR="$scratch"
[[ $(command -v tmc) == "$scratch/bin/tmc" ]]
run_case() {
    local scenario=$1 check=$2 slot=$3 allow=$4 expected_status=$5 expected_calls=$6 diagnostic=${7:-}
    local base=$scratch/$scenario status=0 cfg
    export FAKE_CASE=$scenario D3_INSTANCE=$slot D3_ALLOW_INSTANCE=$allow D3_ALLOW_PORT=27331
    export D3_FH_HOME=$base/fh OUT=$base/out
    cfg=$D3_FH_HOME/config/global/xertrov.draw3d/Xertrov.Draw3D.Draw3DModule.json
    mkdir -p "$(dirname -- "$cfg")" "$D3_FH_HOME/mods/xertrov.draw3d" "$D3_FH_HOME/logs/20260101_000000"
    [[ $scenario == rejected-unmarked ]] || : > "$D3_FH_HOME/.draw3d-proof-scratch"
    if [[ $scenario == rejected-symlinked ]]; then   # config points into another (shared) tree
        mkdir -p "$base/shared"
        mv -- "$D3_FH_HOME/config" "$base/shared/config"
        ln -s -- "$base/shared/config" "$D3_FH_HOME/config"
    fi
    printf '{"keep":17}\n\n' > "$base/cfg.orig"
    printf 'ff33.control\nff33.devtools\nxertrov.draw3d\nxertrov.draw3d-sample\n' > "$base/order.orig"
    cp "$base/cfg.orig" "$cfg"
    cp "$base/order.orig" "$D3_FH_HOME/mods/loadorder"
    printf '%s\n' '2026-01-01 00:00:13Z | [Info] stats: frames 999, faults 9/9, late 90/89/1, after post 80/78/2' \
        > "$D3_FH_HOME/logs/20260101_000000/Xertrov.Draw3D.Draw3DModule.log"
    rm -f -- "$scratch/slug" "$scratch/once" "$scratch/rpc" "$scratch/flag-window-fail" "$scratch/flag-shot-fail" \
        "$scratch/launch-loadorder"
    : > "$scratch/calls"
    if [[ $scenario == window-fail || $scenario == shot-fail ]]; then touch "$scratch/flag-$scenario"; fi
    bash -c 'export FAKE_RUNNER_PID=$$; exec bash "$@"' bash "$runner" "$check" > "$base/output" 2>&1 || status=$?
    if [[ $expected_status == fail && $status == 0 ]] || [[ $expected_status != fail && $status != "$expected_status" ]] ||
       [[ $(grep -E '^(launch|stop)$' "$scratch/calls" | paste -sd, || :) != "$expected_calls" ]] ||
       { [[ -f $scratch/rpc ]] && grep -q '^27331 ' "$scratch/rpc"; } ||
       { [[ $scenario == rejected-* ]] && [[ -s $scratch/calls || -s $scratch/rpc || -e $OUT ]]; } ||
       { [[ -n $diagnostic ]] && ! grep -Fq -- "$diagnostic" "$base/output"; } ||
       { [[ $scenario == stress ]] && grep -Fxq xertrov.draw3d-sample "$scratch/launch-loadorder"; } ||
       ! cmp -s "$cfg" "$base/cfg.orig" || ! cmp -s "$D3_FH_HOME/mods/loadorder" "$base/order.orig"; then
        printf 'FAIL %s (expected status %s and lifecycle %s, got status %s):\n' "$scenario" "$expected_status" "$expected_calls" "$status" >&2
        grep '^' "$scratch/calls" "$base/output" >&2 || :
        return 1
    fi
    printf 'PASS %s\n' "$scenario"
}

run_case rejected-playthrough esc 21 21 fail ''
run_case rejected-check unknown 27 '' fail ''
run_case rejected-unassigned menu 28 '' fail ''
run_case rejected-unmarked menu 27 '' fail '' 'no .draw3d-proof-scratch marker'
run_case rejected-symlinked menu 27 '' fail '' 'must be a real directory'
run_case occupied menu 27 '' fail '' 'not cold'
run_case occupied-port menu 27 '' fail '' 'control port'
run_case window-fail menu 27 '' fail launch,stop 'xdotool could not find'
run_case shot-fail menu 27 '' fail launch,stop 'screenshot failed'
run_case launch-fail menu 27 '' fail launch 'nothing of this run'"'"'s is running'
run_case partial-launch menu 27 '' fail launch,stop 'failed after it started'
run_case rpc-fail menu 27 '' fail launch,stop 'RPC checkpoint.load failed'
run_case wrong-room menu 27 '' fail launch,stop 'did not land in its expected room'
run_case missing-log menu 27 '' fail launch,stop 'new Fahrenheit log directory'
run_case missing-stats menu 27 '' fail launch,stop 'matching stats'
run_case wrong-mode esc 27 '' fail launch,stop 'mode paused'
run_case term menu 27 '' 143 launch,stop
run_case menu menu 28 28 0 launch,stop 'after post 80/78/2'
run_case esc esc 27 '' 0 launch,stop 'battle: after closing the mode is battle'
run_case stress stress 27 '' 0 launch,stop 'delegation us (inclusive: the whole callback)'
run_case stress-no-callback stress 27 '' fail launch,stop 'no matching stats'
run_case resize resize 27 '' 0 launch,stop 'committed client 1920x1080, back buffer 1920x1080'
run_case resize-partial resize 27 '' fail launch,stop 'never committed 1920x1080'
run_case resize-error resize 27 '' fail launch,stop 'could not commit a size'
run_case resize-mismatch resize 27 '' fail launch,stop 'with back buffer 1088x1440'
run_case cost cost 27 '' 0 launch,stop,launch,stop 'delegation us (inclusive: the whole callback)'
run_case old-stats cost 27 '' fail launch,stop 'no matching stats'
run_case second-launch-fail cost 27 '' fail launch,stop,launch 'launch failed'
