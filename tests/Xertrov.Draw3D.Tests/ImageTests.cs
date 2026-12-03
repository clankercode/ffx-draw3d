using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Xunit;
using Xertrov.Draw3D.Imaging;

namespace Xertrov.Draw3D.Tests;

public sealed class ImageTests {
    [Theory]
    [InlineData("DXT1", 71, 16, 8)]
    [InlineData("DXT3", 74, 32, 16)]
    [InlineData("DXT5", 77, 32, 16)]
    [InlineData("ATI1", 80, 16, 8)]
    [InlineData("ATI2", 83, 32, 16)]
    [InlineData("DX10", 98, 32, 16)]
    [InlineData("DX10", 28, 20, 8)]
    [InlineData("DX10", 87, 20, 8)]
    public void dds_parses_formats_and_mip_pitches(string fourCc, int format, int pitch, int secondPitch) {
        var image = Dds.Decode(DdsBytes(fourCc, format, pitch, secondPitch));
        Assert.Equal((5, 3, format), (image.Width, image.Height, image.Format));
        Assert.Equal(2, image.Mips.Length);
        Assert.Equal((pitch, secondPitch), (image.Mips[0].RowPitch, image.Mips[1].RowPitch));
    }

    [Fact]
    public void dds_rejects_truncated() {
        byte[] data = DdsBytes("DX10", 98, 32, 16);
        Assert.Throws<InvalidDataException>(() => Dds.Decode(data[..^1]));
        Assert.Throws<InvalidDataException>(() => Dds.Decode(data[..147]));
    }

    internal static byte[] DdsBytes(string tag, int format, int pitch, int second) {
        bool dx10 = tag == "DX10";
        bool rgba = dx10 && format is 28 or 87;
        byte[] b = new byte[(dx10 ? 148 : 128) + pitch * (rgba ? 3 : 1) + second];
        void U32(int i, int x) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i), x);
        Encoding.ASCII.GetBytes("DDS ").CopyTo(b, 0);
        U32(4, 124); U32(8, 0x21007); U32(12, 3); U32(16, 5); U32(28, 2);
        U32(76, 32); U32(80, 4); Encoding.ASCII.GetBytes(tag).CopyTo(b, 84); U32(108, 0x401008);
        if (dx10) { U32(128, format); U32(132, 3); U32(140, 1); }
        return b;
    }

    [Theory]
    [InlineData(0, 8, "65", "656565FF")]
    [InlineData(2, 8, "123456", "123456FF")]
    [InlineData(3, 1, "80", "AABBCC80")]
    [InlineData(3, 8, "01", "AABBCC80")]
    [InlineData(4, 8, "6660", "66666660")]
    [InlineData(6, 8, "AB23456F", "AB23456F")]
    [InlineData(6, 16, "ABCD234545676FAB", "AB23456F")]
    public void png_decodes_colour_type_and_bit_depth(int type, int depth, string scanline, string rgba) {
        Assert.Equal(Convert.FromHexString(rgba), Png.Decode(PngBytes(type, depth, scanline), out _, out _));
    }

    [Fact]
    public void png_rejects_bad_crc_or_truncated() {
        byte[] png = PngBytes(0, 8, "FF");
        Assert.Throws<InvalidDataException>(() => Png.Decode(png[..^1], out _, out _));
        png[29] ^= 1;
        Assert.Throws<InvalidDataException>(() => Png.Decode(png, out _, out _));
    }

    internal static byte[] PngBytes(int type, int depth, string scanline, int size = 1) {
        using var png = new MemoryStream();
        png.Write(Convert.FromHexString("89504E470D0A1A0A"));
        void Chunk(string tag, byte[] body) {
            Span<byte> field = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(field, body.Length); png.Write(field);
            byte[] name = Encoding.ASCII.GetBytes(tag);
            png.Write(name); png.Write(body);
            uint crc = ~0u;
            foreach (byte v in name.Concat(body)) {
                crc ^= v;
                for (int i = 0; i < 8; ++i) { crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320); }
            }
            BinaryPrimitives.WriteUInt32BigEndian(field, ~crc); png.Write(field);
        }
        byte[] header = [0, 0, 0, 0, 0, 0, 0, 0, (byte)depth, (byte)type, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        Chunk("IHDR", header);
        if (type == 3) { Chunk("PLTE", [0, 0, 0, 0xaa, 0xbb, 0xcc]); Chunk("tRNS", [255, 128]); }
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, true)) {
            z.WriteByte(0); z.Write(Convert.FromHexString(scanline));
        }
        Chunk("IDAT", compressed.ToArray()); Chunk("IEND", []);
        return png.ToArray();
    }

    [Theory]
    [InlineData(2, 24, 0, "FF00000000FF", "FF0000FF0000FFFF")]
    [InlineData(10, 32, 0x20, "8101020344", "0302014403020144")]
    [InlineData(10, 24, 0x30, "010000FF00FF00", "00FF00FFFF0000FF")]
    public void tga_decodes_raw_rle_and_origins(int kind, int bits, int origin, string pixels, string rgba) {
        byte[] data = new byte[18]; data[2] = (byte)kind; data[12] = 2; data[14] = 1;
        data[16] = (byte)bits; data[17] = (byte)origin;
        if (kind == 2) { data[12] = 1; data[14] = 2; }
        Assert.Equal(Convert.FromHexString(rgba), Tga.Decode([..data, ..Convert.FromHexString(pixels)], out _, out _));
    }

    [Theory]
    [InlineData(true, 8192)]
    [InlineData(false, 8192)]
    [InlineData(true, 4096)]
    [InlineData(false, 4096)]
    public void tiny_files_cannot_force_full_image_allocation(bool png, int size) {
        byte[] data = png ? PngBytes(0, 8, "", size) : new byte[23];
        if (!png) {
            data[2] = 10; data[16] = 32; data[18] = 0xff;
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)size);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)size);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => {
            if (png) { Png.Decode(data, out _, out _); }
            else { Tga.Decode(data, out _, out _); }
        });
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1024 * 1024);
    }

    [Fact]
    public void cpu_mips_box_filter_ignores_colour_under_zero_alpha_and_covers_odd_edge() {
        var image = CpuMips.Build(3, 1, [255, 0, 0, 0, 20, 40, 80, 255, 40, 60, 100, 255], default);
        Assert.Equal(2, image.Mips.Length);
        Assert.Equal((1, 1, 4), (image.Mips[1].Width, image.Mips[1].Height, image.Mips[1].RowPitch));
        Assert.Equal(new byte[] { 30, 50, 90, 170 }, image.Bytes[image.Mips[1].Offset..]);
    }
}
