using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Text;

/// <summary>Where a label's parts go, in draw3d pixels (a 1080-line target) relative to the anchor's projected point
///     (x right, y down), before the text style's <see cref="TextStyle.OffsetPx"/>.</summary>
internal readonly record struct LabelGeometry {
    /// <summary>The plate's centre and size (stripe and padding included).</summary>
    public Vector2 PlateCentre { get; init; }
    public Vector2 PlateSize { get; init; }
    /// <summary>The anchor point of each text line for <see cref="TextLayout.Layout"/> (the line block is centred on
    ///     it vertically, and aligned on it horizontally by the style's alignment).</summary>
    public Vector2 Line1 { get; init; }
    public Vector2 Line2 { get; init; }
    /// <summary>Line heights in pixels (<see cref="TextStyle.SizePx"/> resolved); <see cref="Size2"/> is 0 without a
    ///     second line.</summary>
    public float Size1 { get; init; }
    public float Size2 { get; init; }
    /// <summary>From the anchor up to the plate's bottom edge; 1 or less = no leader.</summary>
    public float LeaderLength { get; init; }
    /// <summary>Corner radius, border width and stripe width (0 = none).</summary>
    public float Corner { get; init; }
    public float Border { get; init; }
    public float Stripe { get; init; }
}

/// <summary>Lays out <see cref="IDraw3DFrame.Label(Vector3, string, LabelStyle)"/> (R6): a plate holding one or two
///     lines, lifted above the anchor, with a stripe on its left edge and a border inside its edge. The recorder draws
///     exactly this layout, and <c>IDraw3D.MeasureLabel</c> reports its plate size.</summary>
internal static class LabelLayout {
    /// <summary>Defaults, pixels.</summary>
    public const float LIFT_PX = 28f, CORNER_PX = 6f, BORDER_PX = 1f, STRIPE_PX = 3f;
    /// <summary>The second line's size as a fraction of the first's when its style gives none.</summary>
    public const float SECOND_LINE_SCALE = 0.8f;
    /// <summary>Default padding as fractions of the first line's size (x, y).</summary>
    public static readonly Vector2 PADDING = new(0.35f, 0.15f);

    public static float TextSize(in TextStyle t) => Positive(t.SizePx) ? MathF.Min(t.SizePx, 512f) : TextLayout.DEFAULT_SIZE_PX;

    /// <summary>The plate size of a plain text background (<see cref="TextStyle.Background"/>) at
    ///     <paramref name="sizePx"/>: the text block plus the default padding.</summary>
    public static Vector2 BackgroundPadding(float sizePx) => PADDING * sizePx;

    public static LabelGeometry Compute(BitmapFont f, string text, in LabelStyle l) {
        float size1 = TextSize(l.Text);
        Vector2 block1 = TextLayout.Measure(f, text, size1);
        bool two = !string.IsNullOrEmpty(l.SecondLine);
        float size2 = two ? (Positive(l.SecondLineStyle.SizePx) ? MathF.Min(l.SecondLineStyle.SizePx, 512f) : size1 * SECOND_LINE_SCALE) : 0f;
        Vector2 block2 = two ? TextLayout.Measure(f, l.SecondLine, size2) : Vector2.Zero;
        var content = new Vector2(MathF.Max(block1.X, block2.X), block1.Y + block2.Y);

        Vector2 defPad = BackgroundPadding(size1);
        Vector2 pad = l.PaddingPx is Vector2 p
            ? new Vector2(NonNegative(p.X) ? p.X : defPad.X, NonNegative(p.Y) ? p.Y : defPad.Y)
            : defPad;
        float stripe = Visible(l.Stripe) ? (Positive(l.StripePx) ? MathF.Min(l.StripePx, 256f) : STRIPE_PX) : 0f;
        float border = Visible(l.Border) ? (Positive(l.BorderPx) ? MathF.Min(l.BorderPx, 64f) : BORDER_PX) : 0f;
        float corner = l.CornerPx is float c && NonNegative(c) ? MathF.Min(c, 256f) : CORNER_PX;
        float lift = Positive(l.LiftPx) ? MathF.Min(l.LiftPx, 4096f) : LIFT_PX;

        Vector2 plate = content + pad * 2 + new Vector2(stripe, 0);
        float cx = l.Text.Align switch { TextAlign.Left => plate.X * 0.5f, TextAlign.Right => -plate.X * 0.5f, _ => 0f };
        var centre = new Vector2(cx, -lift);
        // the content area: right of the stripe, inside the padding; each line aligned in it like the text style says
        float left = centre.X - plate.X * 0.5f + stripe + pad.X, right = centre.X + plate.X * 0.5f - pad.X;
        float lineX = l.Text.Align switch { TextAlign.Left => left, TextAlign.Right => right, _ => (left + right) * 0.5f };
        float top = centre.Y - plate.Y * 0.5f + pad.Y;
        return new LabelGeometry {
            PlateCentre = centre, PlateSize = plate,
            Line1 = new Vector2(lineX, top + block1.Y * 0.5f),
            Line2 = new Vector2(lineX, top + block1.Y + block2.Y * 0.5f),
            Size1 = size1, Size2 = size2,
            LeaderLength = lift - plate.Y * 0.5f,
            Corner = corner, Border = border, Stripe = stripe,
        };
    }

    /// <summary><c>IDraw3D.MeasureText</c>.</summary>
    public static Vector2 MeasureText(BitmapFont f, string? text, float sizePx) =>
        string.IsNullOrEmpty(text) ? Vector2.Zero : TextLayout.Measure(f, text, TextSize(new TextStyle { SizePx = sizePx }));

    /// <summary><c>IDraw3D.MeasureLabel</c>: zero for empty text (nothing is drawn).</summary>
    public static Vector2 MeasureLabel(BitmapFont f, string? text, in LabelStyle style) =>
        string.IsNullOrEmpty(text) ? Vector2.Zero : Compute(f, text, style).PlateSize;

    private static bool Visible(Color4? c) => c is Color4 v && v.A > 0;
    private static bool Positive(float f) => f > 0 && float.IsFinite(f);
    private static bool NonNegative(float f) => f >= 0 && float.IsFinite(f);
}
