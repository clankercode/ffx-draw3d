#!/usr/bin/env bash
# Prints the CHANGELOG.md section of one version (Keep a Changelog: "## [<version>] - <date>"), without its heading.
#   scripts/changelog-section.sh <version> [CHANGELOG.md]
# Fails when the section is missing or empty, so a release never goes out without notes.
set -euo pipefail
version=${1:?usage: scripts/changelog-section.sh <version> [file]}
file=${2:-$(cd "$(dirname "$0")/.." && pwd)/CHANGELOG.md}
section=$(awk -v v="$version" '
    /^## \[/ { if (on) exit; if (index($0, "## [" v "]") == 1) { on = 1; next } }
    on { print }
' "$file")
if [ -z "$(printf '%s' "$section" | tr -d '[:space:]')" ]; then
    echo "changelog-section: no notes for $version in $file" >&2
    exit 1
fi
printf '%s\n' "$section"
