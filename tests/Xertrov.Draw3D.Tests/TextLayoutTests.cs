using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Text;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The built-in font and text layout (plan task 5).</summary>
public class TextLayoutTests {
    private static readonly BitmapFont F = BitmapFont.Default;

    private static PlacedGlyph[] Lay(string s, float size = 20, TextAlign a = TextAlign.Centre) {
        var buf = new PlacedGlyph[64];
        return buf[..TextLayout.Layout(F, s, size, a, buf)];
    }

    [Fact]
    public void atlas_decodes_and_has_ascii() {
        Assert.Equal(F.AtlasWidth * F.AtlasHeight, F.Atlas.Length);
        for (int c = 33; c < 127; c++) { Assert.True(F.TryGlyph(c, out Glyph g) && g.W > 0, $"glyph {(char)c}"); }
        Assert.True(F.Atlas.Max() > 200 && F.Atlas.Min() < 20);   // inside and outside both present
    }

    [Fact]
    public void font_has_every_promised_code_point() {
        // spec 5.4: printable ASCII and Latin-1 (U+0020..U+007E, U+00A0..U+00FF); review r1 #8 found 93 missing
        for (int c = 0x20; c <= 0x7E; c++) { Assert.True(F.TryGlyph(c, out _), $"U+{c:X4}"); }
        for (int c = 0xA0; c <= 0xFF; c++) { Assert.True(F.TryGlyph(c, out _), $"U+{c:X4}"); }
        PlacedGlyph[] g = Lay("Café Müller Señor", 20, TextAlign.Left);
        Assert.Equal(15, g.Length);                                        // no '?' fallbacks, spaces have no quad
        F.TryGlyph('?', out Glyph q);
        Assert.DoesNotContain(g, p => p.UvMin == new System.Numerics.Vector2((float)q.X / F.AtlasWidth, (float)q.Y / F.AtlasHeight));
    }

    [Fact]
    public void layout_advances_by_glyph_advance() {
        PlacedGlyph[] g = Lay("AB", 20, TextAlign.Left);
        Assert.Equal(2, g.Length);
        F.TryGlyph('A', out Glyph a);
        F.TryGlyph('B', out Glyph b);
        float scale = 20f / F.LineHeight;
        float penB = a.Advance * scale;
        Assert.Equal(penB + b.OffsetX * scale, g[1].Min.X, 3);
        Assert.Equal(a.OffsetX * scale, g[0].Min.X, 3);
    }

    [Fact]
    public void centre_align_centres_on_anchor() {
        PlacedGlyph[] g = Lay("HELLO");
        float left = g.Min(x => x.Min.X), right = g.Max(x => x.Max.X);
        Assert.InRange((left + right) / 2f, -2.5f, 2.5f);
        float top = g.Min(x => x.Min.Y), bottom = g.Max(x => x.Max.Y);
        Assert.InRange((top + bottom) / 2f, -6f, 6f);
    }

    [Fact]
    public void right_align_ends_at_anchor() {
        // the pen's end (advance) is at the anchor; glyph boxes carry the SDF padding (spread + 1 texels) beyond it
        PlacedGlyph[] g = Lay("Hi", 30, TextAlign.Right);
        float pad = (F.Spread + 1) * 30f / F.LineHeight;
        Assert.InRange(g.Max(x => x.Max.X), -pad, pad + 0.5f);
    }

    [Fact]
    public void unknown_char_renders_as_question_mark() {
        PlacedGlyph[] q = Lay("?"), u = Lay("一");
        Assert.Single(u);
        Assert.Equal(q[0].UvMin, u[0].UvMin);
    }

    [Fact]
    public void newline_moves_down_one_line_height() {
        PlacedGlyph[] g = Lay("A\nA", 20, TextAlign.Left);
        Assert.Equal(2, g.Length);
        Assert.Equal(20f * 1f, g[1].Min.Y - g[0].Min.Y, 2);
    }

    [Fact]
    public void empty_and_space_emit_nothing() {
        Assert.Empty(Lay(""));
        Assert.Empty(Lay("   "));
    }

    [Fact]
    public void output_is_limited_by_the_destination() {
        var buf = new PlacedGlyph[3];
        Assert.Equal(3, TextLayout.Layout(F, "ABCDEFG", 20, TextAlign.Centre, buf));
    }

    [Fact]
    public void size_scales_linearly() {
        Vector2 a = TextLayout.Measure(F, "Wakka", 10), b = TextLayout.Measure(F, "Wakka", 40);
        Assert.Equal(a.X * 4, b.X, 2);
        Assert.Equal(a.Y * 4, b.Y, 2);
    }
}
