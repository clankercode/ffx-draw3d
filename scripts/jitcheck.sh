#!/usr/bin/env bash
# jitcheck.sh <mod.dll> [fahrenheit bin dir]: fails when the x86 JIT cannot optimise a method of the DLL.
# The DLL's dependencies resolve from its folder, the Fahrenheit bin and the sibling mod folders (so a consumer's
# DLL next to xertrov.draw3d/ in a mods/ tree checks too, e.g. the sample under artifacts/deploy/rel/mods/).
#
# Why: Fahrenheit alpha12's Stage 0 debugger continues clrjit's internal "implementation limit" exception, so a
# method the JIT would silently compile with MinOpts instead crashes the game with a stack overflow inside clrjit
# (ff33 research/ffx/2026-12-03-draw3d-injection.md section 7; fixed upstream after alpha12). This JIT-compiles every
# method with the game's own x86 .NET runtime under Proton's wine and reads the JIT's summary.
#
# Inputs (environment; the defaults are the maintainer's machine):
#   D3_DOTNET_X86  the x86 dotnet folder to copy (the game prefix's "Program Files (x86)/dotnet")
#   D3_WINE        Proton's wine binary
#   D3_FH_BIN      a Fahrenheit bin/ folder (fh.dll and its dependencies) for type loading. When unset and the
#                  default is missing, the package assemblies of the last restore are used (as CI does): build the
#                  mod first.
set -euo pipefail
dll=$(realpath "${1:?usage: jitcheck.sh <mod.dll> [fahrenheit bin dir]}")
root=$(cd "$(dirname "$0")/.." && pwd)
fh_bin=${2:-${D3_FH_BIN:-/data/ff33-wt/fh-draw3d/bin}}
fh_tmp= work=
trap '[ -z "$work" ] || [ -n "${D3_KEEP:-}" ] || rm -rf "$work"; [ -z "$fh_tmp" ] || rm -rf "$fh_tmp"' EXIT
dotnet_x86=${D3_DOTNET_X86:-/data/ff33-scratch/compatdata-fh/pfx/drive_c/Program Files (x86)/dotnet}
proton_files=${D3_PROTON_FILES:-$HOME/.steam/debian-installation/steamapps/common/Proton - Experimental/files}
wine=${D3_WINE:-$proton_files/bin/wine}
dotnet=${DOTNET:-$HOME/tools/dotnet-sdk-10/dotnet}
cache=${XDG_CACHE_HOME:-$HOME/.cache}/draw3d-jitcheck
pfx=$cache/pfx

if [ ! -e "$fh_bin/fh.dll" ] && [ -z "${2:-}" ] && [ -z "${D3_FH_BIN:-}" ]; then
    # Fahrenheit and its own dependencies straight from the NuGet cache, listed by the mod's restore
    assets=$root/artifacts/obj/Xertrov.Draw3D/project.assets.json
    [ -e "$assets" ] || { echo "jitcheck: no Fahrenheit bin and no $assets (build the mod first)" >&2; exit 2; }
    fh_bin=$(mktemp -d "${TMPDIR:-/tmp}/draw3d-fhbin.XXXXXX")
    fh_tmp=$fh_bin
    python3 -I - "$assets" "$fh_bin" <<'PY'
import json, os, shutil, sys
d = json.load(open(sys.argv[1]))
root = d["project"]["restore"]["packagesPath"]
for name, lib in d["targets"]["net10.0"].items():
    for f in lib.get("compile") or {}:
        if f.endswith(".dll"):
            shutil.copy(os.path.join(root, name.lower(), f), sys.argv[2])
PY
fi

for p in "$dll" "$fh_bin/fh.dll" "$dotnet_x86/dotnet.exe" "$wine"; do
    [ -e "$p" ] || { echo "jitcheck: missing $p" >&2; exit 2; }
done

"$dotnet" build "$root/tests/jitcheck/JitCheck.csproj" -c Release -v q -nologo >/dev/null
harness=$(ls "$root"/artifacts/build/JitCheck/Release/net10.0/jitcheck.dll)

export WINEPREFIX=$pfx WINEDEBUG=-all WINEDLLPATH="$proton_files/lib/vkd3d:$proton_files/lib/wine"
# One run at a time per prefix: concurrent runs share its wineserver and registry, and a run that caught another's
# prefix update once got an empty winepath, so the JIT summary went nowhere (review r1 N6).
mkdir -p "$cache"
exec 9>"$cache/pfx.lock"
flock -w 600 9 || { echo "jitcheck: another jitcheck held $cache/pfx.lock for 10 minutes" >&2; exit 2; }
if [ ! -d "$pfx/drive_c/Program Files (x86)/dotnet" ]; then
    mkdir -p "$pfx"
    "$wine" wineboot -i >/dev/null 2>&1 || true
    mkdir -p "$pfx/drive_c/Program Files (x86)"
    cp -a "$dotnet_x86" "$pfx/drive_c/Program Files (x86)/"
fi

work=$(mktemp -d "$cache/run.XXXXXX")
summary=$work/summary.txt
wpath() { "$wine" winepath -w "$1" 2>/dev/null || true; }
w_summary=$(wpath "$summary"); w_harness=$(wpath "$harness"); w_dll=$(wpath "$dll"); w_fh=$(wpath "$fh_bin")
for w in "$w_summary" "$w_harness" "$w_dll" "$w_fh"; do
    [ -n "$w" ] || { echo "jitcheck: winepath gave no Windows path (a busy or broken prefix: $pfx)" >&2; exit 2; }
done
set +e
DOTNET_TieredCompilation=0 DOTNET_JitDisasmSummary=1 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
DOTNET_JitStdOutFile="$w_summary" \
    "$wine" 'C:\Program Files (x86)\dotnet\dotnet.exe' "$w_harness" "$w_dll" "$w_fh" > "$work/out.txt" 2>&1
rc=$?
set -e
sed -i 's/\r$//' "$work/out.txt" "$summary" 2>/dev/null || true   # wine writes CRLF
grep -v '^wineserver' "$work/out.txt" | grep -E '^(FAIL|compiled)' || true
[ $rc -eq 0 ] || { echo "jitcheck: the harness failed (exit $rc)" >&2; cat "$work/out.txt" >&2; exit 1; }
[ -s "$summary" ] || { echo "jitcheck: no JIT summary written" >&2; exit 1; }

# allowed MinOpts: methods marked NoOptimization (the harness lists them as "NOOPT Type:method")
allowed=$(grep '^NOOPT ' "$work/out.txt" | sed 's/^NOOPT //' || true)
bad=0
while IFS= read -r line; do
    sig=$(sed -E 's/^ *[0-9]+: JIT compiled ([^(]+)\(.*/\1/' <<<"$line")
    if grep -qxF "$sig" <<<"$allowed"; then continue; fi
    echo "MinOpts: $line"
    bad=1
done < <(grep '\[MinOpts' "$summary" | grep -F -f <(grep '^NS ' "$work/out.txt" | sed 's/^NS \(.*\)/JIT compiled \1./') || true)
mods=$(grep -c 'JIT compiled' "$summary" || true)
if [ $bad -ne 0 ]; then echo "jitcheck: FAIL (methods above would crash the game under Fahrenheit alpha12)" >&2; exit 1; fi
echo "jitcheck: ok ($mods methods in the summary, no MinOpts fallback)"
