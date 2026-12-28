#!/usr/bin/env bash
# Prints the GitHub Release text of one version: who posted it, which Fahrenheit it is for, then its CHANGELOG.md section.
#   scripts/release-notes.sh <version>        the notes
#   scripts/release-notes.sh --fahrenheit     only the Fahrenheit version (read from the csproj's Fahrenheit.Sdk)
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
fh=$(sed -n 's:.*<Project Sdk="Fahrenheit\.Sdk/\([^"]*\)".*:\1:p' "$root/src/Xertrov.Draw3D/Xertrov.Draw3D.csproj")
[ -n "$fh" ] || { echo "release-notes: no Fahrenheit.Sdk version in src/Xertrov.Draw3D/Xertrov.Draw3D.csproj" >&2; exit 1; }
if [ "${1:?usage: scripts/release-notes.sh <version> | --fahrenheit}" = --fahrenheit ]; then echo "$fh"; exit; fi
section=$("$root/scripts/changelog-section.sh" "$1")
echo "Posted by an AI agent on behalf of Max (XertroV)."
echo
echo "**Compatible with [Fahrenheit $fh](https://github.com/fahrenheit-crew/fahrenheit/releases/tag/v$fh)** and FINAL FANTASY X HD Remaster on Steam (build 25501027)."
echo
printf '%s\n' "$section"
