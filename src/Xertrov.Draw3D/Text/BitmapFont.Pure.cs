using System.IO.Compression;

namespace Xertrov.Draw3D.Text;

/// <summary>One glyph of the atlas, in atlas pixels at <see cref="BitmapFont.Em"/>.</summary>
internal readonly record struct Glyph(short X, short Y, short W, short H, float OffsetX, float OffsetY, float Advance);

/// <summary>The built-in signed-distance-field font (DejaVu Sans Bold, scripts/make-font.py). Texel 128 is the
///     glyph's edge; larger is inside. Thread-safe once built.</summary>
internal sealed class BitmapFont {
    private readonly Dictionary<int, Glyph> _glyphs;

    public int AtlasWidth { get; }
    public int AtlasHeight { get; }
    /// <summary>One byte per texel, rows top to bottom.</summary>
    public byte[] Atlas { get; }
    /// <summary>The rasterised size: a font size of <see cref="Em"/> pixels draws the atlas at 1:1.</summary>
    public int Em { get; }
    /// <summary>Distance range in atlas texels around the edge.</summary>
    public int Spread { get; }
    public float Ascent { get; }
    public float LineHeight { get; }
    /// <summary>Drawn for characters the font lacks.</summary>
    public Glyph Fallback { get; }

    private static readonly Lazy<BitmapFont> _default = new(() => new BitmapFont());
    public static BitmapFont Default => _default.Value;

    private BitmapFont() {
        AtlasWidth = FontData.ATLAS_W;
        AtlasHeight = FontData.ATLAS_H;
        Em = FontData.EM;
        Spread = FontData.SPREAD;
        Ascent = FontData.ASCENT;
        LineHeight = FontData.LINE_HEIGHT;
        byte[] zipped = Convert.FromBase64String(FontData.ATLAS_ZLIB_BASE64);
        using var z = new ZLibStream(new MemoryStream(zipped), CompressionMode.Decompress);
        Atlas = new byte[AtlasWidth * AtlasHeight];
        z.ReadExactly(Atlas);
        _glyphs = new Dictionary<int, Glyph>(FontData.GLYPHS.Length);
        foreach (var g in FontData.GLYPHS) { _glyphs[g.Code] = new Glyph(g.X, g.Y, g.W, g.H, g.Ox, g.Oy, g.Advance); }
        Fallback = _glyphs['?'];
    }

    /// <summary>The glyph of a character, or false (use <see cref="Fallback"/>).</summary>
    public bool TryGlyph(int codePoint, out Glyph g) => _glyphs.TryGetValue(codePoint, out g);
}
