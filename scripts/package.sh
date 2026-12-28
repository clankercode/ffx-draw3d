#!/usr/bin/env bash
# Zips a Release publish folder as a player installs it: the zip holds one folder to drop into Fahrenheit's mods/
# (then add its id to mods/loadorder). Two zips: the mod, and the sample mod for mod authors.
#   scripts/package.sh <version>    (run after `dotnet build Xertrov.Draw3D.slnx -c Release`)
# Output: artifacts/package/xertrov.draw3d.zip and xertrov.draw3d-sample.zip. Refuses a publish
# folder without its dll or manifest, or with a manifest of the wrong id.
# The zip name and layout follow Fahrenheit's distribution guide ({MOD_ID}.zip holding {MOD_ID}/).
set -euo pipefail
version=${1:?usage: scripts/package.sh <version>}
root=$(cd "$(dirname "$0")/.." && pwd)
out="$root/artifacts/package"
mkdir -p "$out"
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT

pack() {
    local mod=$1 src="$root/artifacts/deploy/rel/mods/$1"
    for f in "$mod.dll" "$mod.manifest.json" "$mod.deps.json" "$mod.runtimeconfig.json" "$mod.pdb"; do
        [ -f "$src/$f" ] || { echo "package: $src/$f is missing (build -c Release first)" >&2; exit 1; }
    done
    # the SDK writes the manifest with WriteLinesToFile, which splits on ';': a semicolon in a csproj property breaks it
    python3 -I -c 'import json, sys; m = json.load(open(sys.argv[1])); assert m["Id"] == sys.argv[2], m["Id"]' \
        "$src/$mod.manifest.json" "$mod" || { echo "package: $mod.manifest.json is not valid JSON or has the wrong Id" >&2; exit 1; }
    local zip="$out/$mod.zip"
    rm -f "$zip"
    cp -a "$src" "$stage/$mod"
    # a player needs no NuGet package; the pdb stays for readable crash logs
    find "$stage/$mod" -name '*.nupkg' -delete
    cp "$root/LICENSE" "$stage/$mod/LICENSE.txt"
    cp "$root/THIRD-PARTY-NOTICES.md" "$stage/$mod/THIRD-PARTY-NOTICES.md"
    (cd "$stage" && zip -qr "$zip" "$mod")
    echo "package: $zip"
    unzip -l "$zip"
}

pack xertrov.draw3d
pack xertrov.draw3d-sample
