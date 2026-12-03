using System.Buffers.Binary;

namespace Xertrov.Draw3D.Imaging;

internal static class Tga {
    public static byte[] Decode(ReadOnlySpan<byte> data, out int width, out int height) {
        if (data.Length < 18 || data[1] != 0 || data[2] is not (2 or 10) || data[16] is not (24 or 32) || (data[17] & 0xc0) != 0) {
            throw new InvalidDataException("expected uncompressed or RLE 24/32-bit true-colour TGA");
        }
        width = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]);
        height = BinaryPrimitives.ReadUInt16LittleEndian(data[14..]);
        Image.ValidateSize(width, height);
        int inOffset = 18 + data[0], stride = data[16] / 8, total = width * height;
        bool rle = data[2] == 10, right = (data[17] & 0x10) != 0, top = (data[17] & 0x20) != 0;
        if (inOffset > data.Length || data.Length - inOffset < (rle ? ((total + 127) / 128) * (stride + 1) : total * stride)) { throw new InvalidDataException("truncated TGA"); }
        byte[] pixels = new byte[total * 4];
        int i = 0;
        while (i < total) {
            int count = total - i;
            bool repeat = false;
            if (rle) {
                if (inOffset == data.Length) { throw new InvalidDataException("truncated TGA RLE header"); }
                byte packet = data[inOffset++];
                count = (packet & 127) + 1;
                repeat = (packet & 128) != 0;
            }
            int bytes = (repeat ? 1 : count) * stride;
            if (count > total - i || bytes > data.Length - inOffset) { throw new InvalidDataException("invalid TGA pixel packet"); }
            for (int j = 0; j < count; ++j, ++i) {
                int x = i % width, y = i / width;
                int o = ((top ? y : height - 1 - y) * width + (right ? width - 1 - x : x)) * 4;
                int s = repeat ? inOffset : inOffset + j * stride;
                pixels[o] = data[s + 2]; pixels[o + 1] = data[s + 1]; pixels[o + 2] = data[s];
                pixels[o + 3] = stride == 4 ? data[s + 3] : (byte)255;
            }
            inOffset += bytes;
        }
        return pixels;
    }
}
