using System.Globalization;

namespace Xertrov.Draw3D.Api;

/// <summary>A colour with straight (not premultiplied) alpha, each channel 0..1.</summary>
public readonly record struct Color4 {
    /// <summary>Red, 0..1.</summary>
    public float R { get; init; }
    /// <summary>Green, 0..1.</summary>
    public float G { get; init; }
    /// <summary>Blue, 0..1.</summary>
    public float B { get; init; }
    /// <summary>Alpha (opacity), 0..1.</summary>
    public float A { get; init; }

    /// <summary>A colour from channels 0..1.</summary>
    public static Color4 Rgba(float r, float g, float b, float a) => new() { R = r, G = g, B = b, A = a };
    /// <summary>An opaque colour from channels 0..1.</summary>
    public static Color4 Rgb(float r, float g, float b) => new() { R = r, G = g, B = b, A = 1f };
    /// <summary>A colour from bytes 0..255.</summary>
    public static Color4 FromBytes(byte r, byte g, byte b, byte a) => Rgba(r / 255f, g / 255f, b / 255f, a / 255f);
    /// <summary>An opaque colour from bytes 0..255.</summary>
    public static Color4 FromBytes(byte r, byte g, byte b) => FromBytes(r, g, b, 255);

    /// <summary>A colour from "#RRGGBB" or "#RRGGBBAA" (the '#' is optional).</summary>
    /// <exception cref="FormatException">The text is not 6 or 8 hex digits.</exception>
    public static Color4 FromHex(string hex) {
        ArgumentNullException.ThrowIfNull(hex);
        ReadOnlySpan<char> s = hex.AsSpan().Trim();
        if (s.StartsWith("#")) { s = s[1..]; }
        if ((s.Length != 6 && s.Length != 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) {
            throw new FormatException($"not a #RRGGBB or #RRGGBBAA colour: '{hex}'");
        }
        if (s.Length == 6) { v = (v << 8) | 0xFF; }
        return FromBytes((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    /// <summary>This colour with another alpha.</summary>
    public Color4 WithAlpha(float a) => this with { A = a };

    /// <summary>Packed as bytes R, G, B, A in memory (DXGI R8G8B8A8_UNORM), channels clamped to 0..1.</summary>
    public uint ToRgba8() {
        static uint b(float f) => (uint)MathF.Round(Math.Clamp(float.IsFinite(f) ? f : 0f, 0f, 1f) * 255f);
        return b(R) | (b(G) << 8) | (b(B) << 16) | (b(A) << 24);
    }

    /// <summary>Opaque white.</summary>
    public static Color4 White => Rgb(1, 1, 1);
    /// <summary>Opaque black.</summary>
    public static Color4 Black => Rgb(0, 0, 0);
    /// <summary>Opaque red.</summary>
    public static Color4 Red => Rgb(1, 0.2f, 0.2f);
    /// <summary>Opaque green.</summary>
    public static Color4 Green => Rgb(0.2f, 1, 0.3f);
    /// <summary>Opaque blue.</summary>
    public static Color4 Blue => Rgb(0.25f, 0.5f, 1);
    /// <summary>Opaque yellow.</summary>
    public static Color4 Yellow => Rgb(1, 0.9f, 0.2f);
    /// <summary>Opaque cyan.</summary>
    public static Color4 Cyan => Rgb(0.2f, 0.95f, 1);
    /// <summary>Opaque magenta.</summary>
    public static Color4 Magenta => Rgb(1, 0.3f, 1);
    /// <summary>Opaque orange.</summary>
    public static Color4 Orange => Rgb(1, 0.6f, 0.15f);
    /// <summary>Fully transparent.</summary>
    public static Color4 Transparent => Rgba(0, 0, 0, 0);
}
