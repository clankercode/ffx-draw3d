using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Imaging;

internal readonly record struct ImageMip(int Width, int Height, int Offset, int RowPitch);

internal sealed record Image(int Width, int Height, int Format, byte[] Bytes, ImageMip[] Mips) {
    public const int Rgba8 = 28, Bgra8 = 87;
    public static void ValidateSize(int width, int height) {
        if (width is < 1 or > 8192 || height is < 1 or > 8192 || width * height > 4096 * 4096) {
            throw new InvalidDataException("image dimensions must be 1 to 8192, with at most 16,777,216 pixels");
        }
    }
}

internal static class CpuMips {
    public static Image Build(int width, int height, byte[] pixels, TextureOptions options) {
        Image.ValidateSize(width, height);
        if (pixels.Length != width * height * 4) { throw new InvalidDataException("invalid RGBA8 byte count"); }
        int w = width, h = height, bytes = 0;
        var mips = new List<ImageMip>();
        while (true) {
            mips.Add(new ImageMip(w, h, bytes, w * 4));
            bytes += w * h * 4;
            if (options.NoMips || (w == 1 && h == 1)) { break; }
            w = Math.Max(1, w / 2); h = Math.Max(1, h / 2);
        }
        if (mips.Count == 1) { return new Image(width, height, Image.Rgba8, pixels, [..mips]); }
        byte[] chain = new byte[bytes];
        pixels.CopyTo(chain, 0);
        for (int i = 1; i < mips.Count; i++) { Downsample(chain, mips[i - 1], mips[i], options.Premultiplied); }
        return new Image(width, height, Image.Rgba8, chain, [..mips]);
    }

    private static void Downsample(byte[] pixels, ImageMip src, ImageMip dst, bool premultiplied) {
        for (int y = 0; y < dst.Height; y++) {
            int y0 = y * src.Height / dst.Height, y1 = (y + 1) * src.Height / dst.Height;
            for (int x = 0; x < dst.Width; x++) {
                int x0 = x * src.Width / dst.Width, x1 = (x + 1) * src.Width / dst.Width;
                int r = 0, g = 0, b = 0, a = 0, n = (y1 - y0) * (x1 - x0);
                for (int sy = y0; sy < y1; sy++) {
                    for (int sx = x0; sx < x1; sx++) {
                        int s = src.Offset + sy * src.RowPitch + sx * 4;
                        int alpha = pixels[s + 3], weight = premultiplied ? 1 : alpha;
                        r += pixels[s] * weight; g += pixels[s + 1] * weight; b += pixels[s + 2] * weight; a += alpha;
                    }
                }
                int d = dst.Offset + y * dst.RowPitch + x * 4;
                int divisor = premultiplied ? n : Math.Max(1, a);
                pixels[d] = Average(r, divisor); pixels[d + 1] = Average(g, divisor);
                pixels[d + 2] = Average(b, divisor); pixels[d + 3] = Average(a, n);
            }
        }
    }

    private static byte Average(int sum, int count) => (byte)((sum + count / 2) / count);
}
