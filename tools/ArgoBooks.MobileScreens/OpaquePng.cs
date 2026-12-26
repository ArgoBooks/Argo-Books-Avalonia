using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ArgoBooks.MobileScreens;

/// <summary>Saves a picture as a 24-bit PNG with no alpha channel, because the App Store and Google Play both turn down screenshots that have one.</summary>
internal static class OpaquePng
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Writes the picture and returns how many pixels were not fully opaque, which a whole phone screen should never have.</summary>
    public static int Save(Bitmap bitmap, string path)
    {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var buffer = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buffer.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        var bgra = bitmap.Format is not { } format || format.Equals(PixelFormat.Bgra8888);
        var seeThrough = 0;
        var rows = new byte[(size.Width * 3 + 1) * size.Height];
        var o = 0;
        for (var y = 0; y < size.Height; y++)
        {
            rows[o++] = 0;
            var row = y * stride;
            for (var x = 0; x < size.Width; x++)
            {
                var i = row + x * 4;
                rows[o++] = buffer[bgra ? i + 2 : i];
                rows[o++] = buffer[i + 1];
                rows[o++] = buffer[bgra ? i : i + 2];
                if (buffer[i + 3] != 255)
                    seeThrough++;
            }
        }

        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size.Height);
        header[8] = 8;
        header[9] = 2;
        WriteChunk(file, "IHDR", header);
        using (var packed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
                zlib.Write(rows);
            WriteChunk(file, "IDAT", packed.ToArray());
        }
        WriteChunk(file, "IEND", []);
        return seeThrough;
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        stream.Write(number);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        var crc = Crc(Crc(0xFFFFFFFFu, typeBytes), data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(number, crc);
        stream.Write(number);
    }

    private static uint Crc(uint crc, byte[] data)
    {
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
