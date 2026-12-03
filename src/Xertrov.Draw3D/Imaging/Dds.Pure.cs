using System.Buffers.Binary;

namespace Xertrov.Draw3D.Imaging;

/// <summary>2D DDS surfaces; formats use the DXGI enum values for lossless upload.</summary>
internal static class Dds {
    public static Image Decode(byte[] bytes, bool noMips = false) {
        ReadOnlySpan<byte> b = bytes;
        if (b.Length < 128 || !b[..4].SequenceEqual("DDS "u8) || U(b, 4) != 124 || U(b, 76) != 32) {
            throw new InvalidDataException("invalid DDS header");
        }
        int height = (int)U(b, 12), width = (int)U(b, 16);
        Image.ValidateSize(width, height);
        if ((U(b, 112) & 0x00fe0200) != 0 || U(b, 24) > 1) { throw new InvalidDataException("DDS must be a single 2D surface"); }
        int offset = 128, format;
        bool opaque = false;
        if ((U(b, 80) & 4) != 0) {
            format = U(b, 84) switch {
                0x31545844 => 71,                         // DXT1
                0x32545844 or 0x33545844 => 74,           // DXT2/DXT3
                0x34545844 or 0x35545844 => 77,           // DXT4/DXT5
                0x31495441 or 0x55344342 => 80,           // ATI1/BC4U
                0x53344342 => 81,
                0x32495441 or 0x55354342 => 83,           // ATI2/BC5U
                0x53354342 => 84,
                0x30315844 => Dx10(b, ref offset),
                _ => throw new InvalidDataException("unsupported DDS FourCC"),
            };
        } else {
            (format, opaque) = LegacyRgb(b);
        }
        int block = format switch {
            71 or 72 or 80 or 81 => 8,
            74 or 75 or 77 or 78 or 83 or 84 or 98 or 99 => 16,
            28 or 29 or 87 or 91 => 0,
            _ => throw new InvalidDataException($"unsupported DDS DXGI format {format}"),
        };
        int levels = (int)Math.Max(U(b, 28), 1);
        int maxLevels = 1 + System.Numerics.BitOperations.Log2((uint)Math.Max(width, height));
        if (levels < 1 || levels > maxLevels) { throw new InvalidDataException("invalid DDS mip count"); }
        var mips = new ImageMip[noMips ? 1 : levels];
        int w = width, h = height;
        for (int i = 0; i < levels; i++) {
            int pitch = block == 0 ? w * 4 : ((w + 3) / 4) * block;
            int rows = block == 0 ? h : (h + 3) / 4;
            if (pitch * rows > b.Length - offset) { throw new InvalidDataException($"truncated DDS mip {i}"); }
            if (i < mips.Length) { mips[i] = new ImageMip(w, h, offset, pitch); }
            offset += pitch * rows;
            w = Math.Max(1, w / 2); h = Math.Max(1, h / 2);
        }
        if (opaque) {
            bytes = bytes[..offset];
            for (int i = mips[0].Offset + 3; i < offset; i += 4) { bytes[i] = 255; }
        }
        return new Image(width, height, format, bytes, mips);
    }

    private static int Dx10(ReadOnlySpan<byte> b, ref int offset) {
        if (b.Length < 148) { throw new InvalidDataException("truncated DDS DX10 header"); }
        if (U(b, 132) != 3 || U(b, 140) != 1 || (U(b, 136) & 4) != 0) {
            throw new InvalidDataException("DDS DX10 must be a single 2D surface");
        }
        offset = 148;
        return (int)U(b, 128);
    }

    private static (int, bool) LegacyRgb(ReadOnlySpan<byte> b) {
        uint r = U(b, 92), g = U(b, 96), blue = U(b, 100), a = U(b, 104);
        if ((U(b, 80) & 0x40) == 0 || U(b, 88) != 32 || g != 0xff00 || a is not (0 or 0xff000000)) {
            throw new InvalidDataException("unsupported DDS RGB masks");
        }
        int format = (r, blue) switch {
            (0xff, 0xff0000) => Image.Rgba8, (0xff0000, 0xff) => Image.Bgra8,
            _ => throw new InvalidDataException("unsupported DDS RGB masks"),
        };
        return (format, a == 0);
    }

    private static uint U(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b[offset..]);
}
