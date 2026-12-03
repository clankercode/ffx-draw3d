using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Frame;

/// <summary>Which World items a pass draws (task 30; spec section 6, "World, split by depth write"). The game draws its
///     refractive water (<c>postTransparent</c>) after draw3d's World callback; items that write no depth are drawn
///     after that pass, so the water does not paint over them, and depth-writing items before it, so water in front
///     still covers them. Other layers ignore it.</summary>
internal enum WorldPart {
    /// <summary>Every item (no late pass this frame).</summary>
    All = 0,
    /// <summary>Items that write depth (<see cref="DepthMode.TestWrite"/>).</summary>
    Early = 1,
    /// <summary>Items that write no depth (<see cref="DepthMode.Test"/>, <see cref="DepthMode.XRay"/>,
    ///     <see cref="DepthMode.Always"/>).</summary>
    Late = 2,
}

/// <summary>Draw order of a packet's items (design 7, "Batching"): per layer, opaque items first (grouped by state to
///     save state changes), then x-ray hidden passes, then transparent items back to front.</summary>
internal static class Batching {
    /// <summary>Writes the indices of the items of <paramref name="layer"/> in draw order to <paramref name="order"/>
    ///     and returns how many. Items whose anchor resolved to NaN (absent this frame) are left out.
    ///     <paramref name="distance"/> is scratch space (at least as long as the item count).</summary>
    public static int Order(FramePacket p, Layer layer, Vector3 eye, ReadOnlySpan<Vector3> anchors, Span<int> order, Span<float> distance,
                            WorldPart part = WorldPart.All) {
        int n = 0;
        for (int i = 0; i < p.ItemCount; i++) {
            ref DrawItem item = ref p.Items[i];
            if (item.Key.Layer != layer || !InPart(item.Key, part)) { continue; }
            Vector3 c = item.Centre;
            if (item.Anchor >= 0) {
                if (item.Anchor >= anchors.Length) { continue; }
                Vector3 a = anchors[item.Anchor];
                if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(a.Z)) { continue; }
                c += a;
            }
            distance[i] = Vector3.DistanceSquared(c, eye);
            order[n++] = i;
        }
        Sort(order[..n], p.Items, distance);
        return n;
    }

    /// <summary>Whether the item belongs to <paramref name="part"/> (the split applies to the World layer only).</summary>
    public static bool InPart(in PipelineKey k, WorldPart part) =>
        part == WorldPart.All || k.Layer != Layer.World || (part == WorldPart.Early) == (k.Depth == DepthMode.TestWrite);

    /// <summary>Whether the packet has items of <paramref name="layer"/> in <paramref name="part"/>.</summary>
    public static bool Has(FramePacket p, Layer layer, WorldPart part = WorldPart.All) {
        for (int i = 0; i < p.ItemCount; i++) {
            ref DrawItem item = ref p.Items[i];
            if (item.Key.Layer == layer && InPart(item.Key, part)) { return true; }
        }
        return false;
    }

    [ThreadStatic] private static int[]? t_scratch;

    /// <summary>A stable bottom-up merge sort: no allocation once the scratch array has grown (Span.Sort with a
    ///     comparer boxes it).</summary>
    private static void Sort(Span<int> a, DrawItem[] items, ReadOnlySpan<float> dist) {
        int n = a.Length;
        if (n < 2) { return; }
        if (t_scratch == null || t_scratch.Length < n) { t_scratch = new int[Math.Max(n, 64)]; }
        Span<int> b = t_scratch.AsSpan(0, n);
        Span<int> src = a, dst = b;
        for (int width = 1; width < n; width *= 2) {
            for (int lo = 0; lo < n; lo += 2 * width) {
                int mid = Math.Min(lo + width, n), hi = Math.Min(lo + 2 * width, n);
                int i = lo, j = mid, k = lo;
                while (i < mid && j < hi) {
                    dst[k++] = Compare(items[src[j]], items[src[i]], dist[src[j]], dist[src[i]]) < 0 ? src[j++] : src[i++];
                }
                while (i < mid) { dst[k++] = src[i++]; }
                while (j < hi) { dst[k++] = src[j++]; }
            }
            Span<int> t = src;
            src = dst;
            dst = t;
        }
        if (src != a) { src.CopyTo(a); }
    }

    /// <summary>0 opaque, 1 x-ray hidden pass, 2 transparent.</summary>
    public static int Bucket(in PipelineKey k) =>
        k.Pass == DepthPass.Hidden ? 1 : k.Transparent ? 2 : 0;

    private static int Compare(in DrawItem a, in DrawItem b, float da, float db) {
        int ba = Bucket(a.Key), bb = Bucket(b.Key);
        if (ba != bb) { return ba.CompareTo(bb); }
        int c;
        if (ba == 2) {
            // back to front; ties keep the recording order
            c = db.CompareTo(da);
            if (c != 0) { return c; }
            c = a.Order.CompareTo(b.Order);
            return c != 0 ? c : a.Sequence.CompareTo(b.Sequence);
        }
        c = a.Order.CompareTo(b.Order);
        if (c != 0) { return c; }
        c = KeyRank(a.Key).CompareTo(KeyRank(b.Key));
        if (c != 0) { return c; }
        c = a.Texture.CompareTo(b.Texture);
        return c != 0 ? c : a.Sequence.CompareTo(b.Sequence);
    }

    private static int KeyRank(in PipelineKey k) =>
        ((int)k.Stream << 24) | ((int)k.Shader << 16) | ((int)k.Depth << 12) | ((int)k.Blend << 8) | ((int)k.Cull << 4) | (int)k.Pass;
}
