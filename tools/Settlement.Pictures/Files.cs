using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Settlement.Presentation.Interface;

namespace Settlement.Pictures;

/// <summary>Writes pictures as files: PNG, BMP (24 bits, as NSIS wants it) and ICO.</summary>
public static class Files
{
    public static byte[] Png(IconImage image)
    {
        using var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), image.Height);
        (head[8], head[9]) = (8, 6); // 8 bits, RGBA
        Chunk(file, "IHDR", head);
        using var data = new MemoryStream();
        using (var zip = new ZLibStream(data, CompressionLevel.SmallestSize, leaveOpen: true))
            for (var y = 0; y < image.Height; y++)
            {
                zip.WriteByte(0); // no filter
                zip.Write(image.Rgba, y * image.Width * 4, image.Width * 4);
            }
        Chunk(file, "IDAT", data.ToArray());
        Chunk(file, "IEND", []);
        return file.ToArray();
    }

    private static void Chunk(Stream file, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        file.Write(number);
        byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
        file.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(body));
        file.Write(number);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    public static byte[] Bmp(IconImage image)
    {
        var row = (image.Width * 3 + 3) / 4 * 4;
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write((ushort)0x4D42);
        w.Write(54 + row * image.Height);
        w.Write(0);
        w.Write(54);
        DibHeader(w, image.Width, image.Height, 24);
        for (var y = image.Height - 1; y >= 0; y--)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var (r, g, b, _) = image.At(x, y);
                w.Write([b, g, r]);
            }
            w.Write(new byte[row - image.Width * 3]);
        }
        return file.ToArray();
    }

    private static void DibHeader(BinaryWriter w, int width, int height, ushort bits)
    {
        w.Write(40);
        w.Write(width);
        w.Write(height);
        w.Write((ushort)1);
        w.Write(bits);
        w.Write(new byte[24]);
    }

    /// <summary>Square pictures, the largest (256) as PNG and the others as plain bitmaps, as Windows expects.</summary>
    public static byte[] Ico(IEnumerable<IconImage> images)
    {
        var all = images.Select(i => (Image: i, Bytes: i.Width >= 256 ? Png(i) : Dib(i))).ToList();
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)all.Count);
        var at = 6 + 16 * all.Count;
        foreach (var (image, bytes) in all)
        {
            w.Write((byte)image.Width); // 256 is written as 0
            w.Write((byte)image.Height);
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(bytes.Length);
            w.Write(at);
            at += bytes.Length;
        }
        foreach (var (_, bytes) in all) w.Write(bytes);
        return file.ToArray();
    }

    private static byte[] Dib(IconImage image)
    {
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        DibHeader(w, image.Width, image.Height * 2, 32); // the picture and its mask
        for (var y = image.Height - 1; y >= 0; y--)
            for (var x = 0; x < image.Width; x++)
            {
                var (r, g, b, a) = image.At(x, y);
                w.Write([b, g, r, a]);
            }
        w.Write(new byte[(image.Width + 31) / 32 * 4 * image.Height]); // empty mask: the alpha decides
        return file.ToArray();
    }
}
