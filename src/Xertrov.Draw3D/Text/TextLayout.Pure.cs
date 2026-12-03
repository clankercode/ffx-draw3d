using System.Numerics;
using System.Text;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Text;

/// <summary>A glyph placed on screen relative to the text's anchor: a pixel rectangle (x right, y down) and its atlas
///     rectangle in 0..1 texture coordinates.</summary>
internal readonly record struct PlacedGlyph(Vector2 Min, Vector2 Max, Vector2 UvMin, Vector2 UvMax);

/// <summary>Lays text out in pixels around an anchor point (design 5.2): lines are centred (or aligned) on the
///     anchor horizontally, and the block is centred vertically. Newlines start new lines; tabs are four spaces;
///     other control characters are skipped; characters the font lacks draw as '?'.</summary>
internal static class TextLayout {
    public const float DEFAULT_SIZE_PX = 18f;
    public const int MAX_CHARS = 2048;

    /// <summary>The size of the text block in pixels at <paramref name="sizePx"/>.</summary>
    public static Vector2 Measure(BitmapFont f, ReadOnlySpan<char> text, float sizePx) {
        float scale = Scale(f, sizePx);
        float width = 0, line = 0;
        int lines = 1;
        foreach (Rune r in Clip(text).EnumerateRunes()) {
            if (r.Value == '\n') { width = MathF.Max(width, line); line = 0; lines++; continue; }
            line += Advance(f, r.Value) * scale;
        }
        width = MathF.Max(width, line);
        return new Vector2(width, lines * f.LineHeight * scale);
    }

    /// <summary>Places every visible glyph into <paramref name="dst"/> (its length is the limit) and returns how many
    ///     were written.</summary>
    public static int Layout(BitmapFont f, ReadOnlySpan<char> text, float sizePx, TextAlign align, Span<PlacedGlyph> dst) {
        text = Clip(text);
        float scale = Scale(f, sizePx);
        Vector2 block = Measure(f, text, sizePx);
        float y = -block.Y / 2f;
        int n = 0;
        int lineStart = 0;
        while (lineStart <= text.Length) {
            int nl = text[lineStart..].IndexOf('\n');
            ReadOnlySpan<char> line = nl < 0 ? text[lineStart..] : text.Slice(lineStart, nl);
            float w = Measure(f, line, sizePx).X;
            float x = align switch { TextAlign.Left => 0f, TextAlign.Right => -w, _ => -w / 2f };
            float baseline = y + f.Ascent * scale;
            foreach (Rune r in line.EnumerateRunes()) {
                int c = r.Value;
                if (c == '\t') { x += Advance(f, ' ') * scale * 4; continue; }
                if (c < 32) { continue; }
                Glyph g = f.TryGlyph(c, out Glyph found) ? found : f.Fallback;
                if (g.W > 0 && g.H > 0) {
                    if (n >= dst.Length) { return n; }
                    var min = new Vector2(x + g.OffsetX * scale, baseline + g.OffsetY * scale);
                    dst[n++] = new PlacedGlyph(min, min + new Vector2(g.W, g.H) * scale,
                        new Vector2((float)g.X / f.AtlasWidth, (float)g.Y / f.AtlasHeight),
                        new Vector2((float)(g.X + g.W) / f.AtlasWidth, (float)(g.Y + g.H) / f.AtlasHeight));
                }
                x += g.Advance * scale;
            }
            if (nl < 0) { break; }
            lineStart += nl + 1;
            y += f.LineHeight * scale;
        }
        return n;
    }

    public static float Scale(BitmapFont f, float sizePx) =>
        (sizePx > 0 && float.IsFinite(sizePx) ? MathF.Min(sizePx, 512f) : DEFAULT_SIZE_PX) / f.LineHeight;

    private static float Advance(BitmapFont f, int c) =>
        c == '\t' ? (f.TryGlyph(' ', out Glyph s) ? s.Advance * 4 : 0)
        : c < 32 ? 0
        : (f.TryGlyph(c, out Glyph g) ? g : f.Fallback).Advance;

    private static ReadOnlySpan<char> Clip(ReadOnlySpan<char> s) => s.Length > MAX_CHARS ? s[..MAX_CHARS] : s;
}
