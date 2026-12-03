#!/usr/bin/env python3
"""Rewrites the code snippets of docs/api.md from the sample mod's source.

Every C# and XML block of docs/api.md is a region of samples/Xertrov.Draw3D.Sample: the lines between
`// docs:<id> begin` and `// docs:<id> end` (a .cs file) or `<!-- docs:<id> begin -->` and `<!-- docs:<id> end -->`
(the .csproj). This script puts each region where the page has a `{{SNIP:id}}` line, as a fenced block whose first
line is the marker, at the left margin. A block it wrote before goes back to its placeholder first, so:
   1. edit the sample, or add a region and a `{{SNIP:id}}` line to the page;
   2. run `python3 -I scripts/docs-snippets.py` from anywhere;
   3. the test suite fails if the page and the sample still differ.
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
DOC = ROOT / "docs" / "api.md"
SAMPLE = ROOT / "samples" / "Xertrov.Draw3D.Sample"
BEGIN = r"^\s*(?://|<!--)\s*docs:([a-z0-9-]+) begin\s*(?:-->)?\s*$"
# a block as this script writes it
BLOCK = re.compile(r"^```(?:csharp|xml)\n(?://|<!--) docs:([a-z0-9-]+)(?: -->)?\n.*?\n```\n", re.S | re.M)


def dedent(lines):
    ind = min((len(l) - len(l.lstrip(" "))) for l in lines if l.strip())
    return [l[ind:].rstrip() if l.strip() else "" for l in lines]


def regions():
    found = {}
    for f in sorted(SAMPLE.iterdir()):
        if f.suffix not in (".cs", ".csproj"):
            continue
        lines = f.read_text().split("\n")
        for i, line in enumerate(lines):
            m = re.match(BEGIN, line)
            if not m:
                continue
            rid = m.group(1)
            end = re.compile(rf"^\s*(?://|<!--)\s*docs:{re.escape(rid)} end\s*(?:-->)?\s*$")
            j = i + 1
            while j < len(lines) and not end.match(lines[j]):
                j += 1
            if j >= len(lines):
                sys.exit(f"docs-snippets: {f.name}: the region {rid} is not closed")
            if rid in found:
                sys.exit(f"docs-snippets: the region {rid} appears twice")
            found[rid] = dedent(lines[i + 1:j])
    return found


def main():
    found = regions()
    text = BLOCK.sub(lambda m: "{{SNIP:%s}}\n" % m.group(1), DOC.read_text())
    out, used = [], []
    for line in text.split("\n"):
        m = re.match(r"^\{\{SNIP:([a-z0-9-]+)\}\}$", line)
        if not m:
            out.append(line)
            continue
        rid = m.group(1)
        if rid not in found:
            sys.exit(f"docs-snippets: the page asks for {rid}, which the sample does not have")
        xml = rid == "csproj"
        out += ["```xml" if xml else "```csharp", f"<!-- docs:{rid} -->" if xml else f"// docs:{rid}"]
        out += found[rid] + ["```"]
        used.append(rid)
    unshown = sorted(set(found) - set(used))
    if unshown:
        sys.exit(f"docs-snippets: the page does not show {', '.join(unshown)}")
    DOC.write_text("\n".join(out))
    print(f"docs-snippets: {len(used)} snippets written to {DOC.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
