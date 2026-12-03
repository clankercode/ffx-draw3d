#!/usr/bin/env python3
"""pixel-identity.py <dir>: pixel identity of launch A (draw3d not loaded) and B (loaded, nothing drawn).

Each launch has 8 frames <label>-0..7.png. A pixel is "still" in a launch when all 8 frames agree there. Over the
pixels still in both launches, A and B must be equal. Prints the counts and writes diff.png (red = differs, grey =
masked as animated) when anything differs.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image

d = Path(sys.argv[1])


def load(label):
    frames = [np.asarray(Image.open(d / f"{label}-{k}.png").convert("RGB"), dtype=np.int16) for k in range(8)]
    stack = np.stack(frames)
    still = (stack == stack[0]).all(axis=(0, 3))
    return stack[0], still


a, still_a = load("a")
b, still_b = load("b")
both = still_a & still_b
diff = (np.abs(a - b).max(axis=2) > 0) & both
total = both.size
print(f"frame {a.shape[1]}x{a.shape[0]}")
print(f"still in A {still_a.sum() / total:.1%}, in B {still_b.sum() / total:.1%}, in both {both.sum() / total:.1%}")
print(f"differing still pixels: {int(diff.sum())} ({diff.sum() / max(both.sum(), 1):.4%})")
if diff.any():
    ys, xs = np.nonzero(diff)
    print(f"bounding box of differences: x {xs.min()}-{xs.max()}, y {ys.min()}-{ys.max()}")
    print(f"max channel difference: {int(np.abs(a - b).max(axis=2)[diff].max())}")
    out = np.where(both[..., None], (a // 2 + 64), 96).astype(np.uint8)
    out[diff] = [255, 0, 0]
    Image.fromarray(out).save(d / "diff.png")
# the unmasked whole-frame difference too, for the record
print(f"whole frame (frame 0 vs 0), any pixel differs: {int((np.abs(a - b).max(axis=2) > 0).sum())}")
