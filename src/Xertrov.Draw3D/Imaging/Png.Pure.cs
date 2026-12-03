using System.Buffers.Binary;
using System.IO.Compression;

namespace Xertrov.Draw3D.Imaging;

internal static class Png {
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Decode(ReadOnlySpan<byte> data, out int width, out int height) {
        if (data.Length < 8 || !data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) {
            throw new InvalidDataException("invalid PNG signature");
        }
        width = height = 0;
        int depth = 0, type = 0, channels = 0, offset = 8;
        ReadOnlySpan<byte> palette = default, transparency = default;
        bool header = false, idat = false, afterIdat = false, hasTransparency = false;
        using var compressed = new MemoryStream();
        while (offset <= data.Length - 12) {
            uint length = U(data[offset..]);
            if (length > data.Length - offset - 12) { throw new InvalidDataException("truncated PNG chunk"); }
            int len = (int)length;
            ReadOnlySpan<byte> chunk = data.Slice(offset + 4, len + 4);
            if (Crc(chunk) != U(data[(offset + len + 8)..])) { throw new InvalidDataException("PNG chunk CRC mismatch"); }
            ReadOnlySpan<byte> body = chunk[4..];
            uint tag = U(chunk);
            offset += len + 12;
            if (!header && tag != 0x49484452) { throw new InvalidDataException("PNG must start with IHDR"); }
            if (idat && tag != 0x49444154) { afterIdat = true; }
            switch (tag) {
                case 0x49484452: // IHDR
                    if (header || len != 13) { throw new InvalidDataException("invalid PNG IHDR"); }
                    width = (int)U(body); height = (int)U(body[4..]); Image.ValidateSize(width, height);
                    depth = body[8]; type = body[9]; channels = Channels(type, depth);
                    if (body[10] != 0 || body[11] != 0) { throw new InvalidDataException("unsupported PNG compression/filter method"); }
                    if (body[12] != 0) { throw new InvalidDataException("interlaced PNG is not supported"); }
                    header = true;
                    break;
                case 0x504c5445: // PLTE
                    if (idat || !palette.IsEmpty || len == 0 || len > 768 || len % 3 != 0 || type is 0 or 4 ||
                        (type == 3 && len / 3 > 1 << depth)) { throw new InvalidDataException("invalid PNG palette"); }
                    palette = body;
                    break;
                case 0x74524e53: // tRNS
                    if (idat || hasTransparency || !(type switch { 0 => len == 2, 2 => len == 6, 3 => !palette.IsEmpty && len > 0 && len <= palette.Length / 3, _ => false })) {
                        throw new InvalidDataException("invalid PNG transparency chunk");
                    }
                    transparency = body; hasTransparency = true;
                    break;
                case 0x49444154: // IDAT
                    if (afterIdat || (type == 3 && palette.IsEmpty)) { throw new InvalidDataException("misplaced PNG IDAT"); }
                    compressed.Write(body); idat = true;
                    break;
                case 0x49454e44: // IEND
                    if (!idat || len != 0 || offset != data.Length) { throw new InvalidDataException("invalid PNG IEND"); }
                    return Inflate(compressed, width, height, type, depth, channels, palette, transparency);
                default:
                    if ((chunk[0] & 32) == 0) { throw new InvalidDataException("unsupported critical PNG chunk"); }
                    break;
            }
        }
        throw new InvalidDataException("missing or truncated PNG IEND");
    }

    private static int Channels(int type, int depth) => type switch {
        0 when depth is 1 or 2 or 4 or 8 or 16 => 1,
        2 when depth is 8 or 16 => 3,
        3 when depth is 1 or 2 or 4 or 8 => 1,
        4 when depth is 8 or 16 => 2,
        6 when depth is 8 or 16 => 4,
        _ => throw new InvalidDataException("invalid PNG colour type / bit depth"),
    };

    private static byte[] Inflate(MemoryStream compressed, int width, int height, int type, int depth, int channels,
        ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency) {
        int stride = (width * channels * depth + 7) / 8, step = Math.Max(1, channels * depth / 8);
        // Even a maximum-length DEFLATE match (258 bytes) needs a length and a distance code.
        // Use a conservative expansion bound before allocating the output; actual row lengths are checked below.
        if ((long)(stride + 1) * height > compressed.Length * 1032) { throw new InvalidDataException("truncated PNG image data"); }
        byte[] row = new byte[stride], above = new byte[stride], pixels = new byte[width * height * 4];
        compressed.Position = 0;
        using var z = new ZLibStream(compressed, CompressionMode.Decompress);
        for (int y = 0; y < height; y++) {
            int filter = z.ReadByte();
            if ((uint)filter > 4) { throw new InvalidDataException("invalid or truncated PNG row filter"); }
            try { z.ReadExactly(row); }
            catch (EndOfStreamException e) { throw new InvalidDataException("truncated PNG image data", e); }
            UndoFilter(row, above, filter, step);
            ConvertRow(row, pixels.AsSpan(y * width * 4, width * 4), type, depth, channels, palette, transparency);
            (row, above) = (above, row);
        }
        if (z.ReadByte() != -1) { throw new InvalidDataException("extra PNG image data"); }
        return pixels;
    }

    private static void UndoFilter(byte[] row, byte[] above, int filter, int step) {
        for (int i = 0; i < row.Length; i++) {
            int a = i >= step ? row[i - step] : 0, b = above[i], c = i >= step ? above[i - step] : 0;
            row[i] = unchecked((byte)(row[i] + (filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0 })));
        }
    }

    private static int Paeth(int a, int b, int c) {
        int da = Math.Abs(b - c), db = Math.Abs(a - c), dc = Math.Abs(a + b - 2 * c);
        return da <= db && da <= dc ? a : db <= dc ? b : c;
    }

    private static void ConvertRow(ReadOnlySpan<byte> row, Span<byte> rgba, int type, int depth, int channels,
        ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency) {
        for (int x = 0; x < rgba.Length / 4; ++x) {
            int i = x * channels, o = x * 4;
            int r = Sample(row, i, depth), g = r, b = r;
            byte alpha = 255;
            switch (type) {
                case 0:
                    if (!transparency.IsEmpty && r == U16(transparency)) { alpha = 0; }
                    break;
                case 2:
                case 6:
                    g = Sample(row, i + 1, depth); b = Sample(row, i + 2, depth);
                    if (type == 6) { alpha = ToByte(Sample(row, i + 3, depth), depth); }
                    else if (!transparency.IsEmpty && r == U16(transparency) && g == U16(transparency[2..]) && b == U16(transparency[4..])) { alpha = 0; }
                    break;
                case 3:
                    if (r >= palette.Length / 3) { throw new InvalidDataException("PNG palette index out of range"); }
                    rgba[o] = palette[r * 3]; rgba[o + 1] = palette[r * 3 + 1]; rgba[o + 2] = palette[r * 3 + 2];
                    rgba[o + 3] = r < transparency.Length ? transparency[r] : (byte)255;
                    continue;
                case 4:
                    alpha = ToByte(Sample(row, i + 1, depth), depth);
                    break;
            }
            rgba[o] = ToByte(r, depth); rgba[o + 1] = ToByte(g, depth); rgba[o + 2] = ToByte(b, depth); rgba[o + 3] = alpha;
        }
    }

    private static int Sample(ReadOnlySpan<byte> row, int i, int depth) => depth switch {
        16 => U16(row[(i * 2)..]), 8 => row[i], _ => (row[i * depth / 8] >> (8 - depth - (i * depth & 7))) & ((1 << depth) - 1),
    };
    private static byte ToByte(int value, int depth) => (byte)(depth == 16 ? value >> 8 : value * 255 / ((1 << depth) - 1));
    private static int U16(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt16BigEndian(b);
    private static uint U(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt32BigEndian(b);

    internal static uint Crc(ReadOnlySpan<byte> bytes) {
        uint crc = ~0u;
        foreach (byte b in bytes) { crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8); }
        return ~crc;
    }

    private static uint[] BuildCrcTable() {
        uint[] table = new uint[256];
        for (uint i = 0; i < table.Length; i++) {
            uint crc = i;
            for (int j = 0; j < 8; ++j) { crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0); }
            table[i] = crc;
        }
        return table;
    }
}
