using System.Numerics;

namespace Xertrov.Draw3D.Maths;

/// <summary>Counts camera cuts between rendered frames (R9, <c>IDraw3DCamera.CutIndex</c>): a jump of the eye, a
///     sharp turn, a zoom, a change of scene kind, or a camera that comes back after frames without one. Smooth moves
///     (pans, follow cameras, eased battle cameras) are not cuts. Thresholds are per rendered frame, so a cut is still
///     a cut at any frame rate; a slow move stays below them at 30 fps and above.</summary>
internal sealed class CameraCuts {
    /// <summary>An eye move larger than this fraction of the focus distance (how far away what the camera looks at
    ///     is: the player in the field), or a turn larger than this angle, or a field-of-view change larger than this
    ///     fraction, is a cut.</summary>
    public const float MOVE_FRACTION = 0.35f, TURN_RADIANS = 0.35f, FOV_FRACTION = 0.12f;
    /// <summary>The focus distance when none is known, and the smallest one used (world units).</summary>
    public const float DEFAULT_FOCUS = 100f, MIN_FOCUS = 20f;

    private CameraSnapshot _last;
    private bool _have;
    private bool _gap;

    /// <summary>The number of cuts so far (starts at 0).</summary>
    public long Index { get; private set; }

    /// <summary>Feeds the camera of a rendered frame and how far away what it looks at is (0 or less = unknown);
    ///     returns <see cref="Index"/>.</summary>
    public long Update(in CameraSnapshot s, float focusDistance) {
        if (!s.IsValid) {
            _gap = _have;
            return Index;
        }
        if (_have && (_gap || IsCut(_last, s, focusDistance))) { Index++; }
        _last = s;
        _have = true;
        _gap = false;
        return Index;
    }

    /// <summary>Whether going from <paramref name="a"/> to <paramref name="b"/> in one frame is a cut.</summary>
    public static bool IsCut(in CameraSnapshot a, in CameraSnapshot b, float focusDistance) {
        if (a.Kind != b.Kind) { return true; }
        if (!Finite(a.Eye) || !Finite(b.Eye) || !Finite(a.Forward) || !Finite(b.Forward)) { return false; }
        float focus = focusDistance > 0 && float.IsFinite(focusDistance) ? MathF.Max(focusDistance, MIN_FOCUS) : DEFAULT_FOCUS;
        if (Vector3.Distance(a.Eye, b.Eye) > focus * MOVE_FRACTION) { return true; }
        float cos = Math.Clamp(Vector3.Dot(Vector3.Normalize(a.Forward), Vector3.Normalize(b.Forward)), -1f, 1f);
        if (MathF.Acos(cos) > TURN_RADIANS) { return true; }
        if (a.FovY > 0 && b.FovY > 0 && MathF.Abs(b.FovY - a.FovY) / a.FovY > FOV_FRACTION) { return true; }
        return false;
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
