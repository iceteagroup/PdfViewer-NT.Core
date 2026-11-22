// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System.IO.Compression;
using PdfEngine.Rendering;

namespace PdfEngine.Tests;

/// <summary>Writes a PdfBitmap as a PNG (for looking at test renderings).</summary>
internal static class Png
{
    public static void Save(PdfBitmap bitmap, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var raw = new MemoryStream();
        for (int y = 0; y < bitmap.Height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < bitmap.Width; x++)
            {
                int i = y * bitmap.Stride + x * 4;
                raw.WriteByte(bitmap.Pixels[i + 2]);
                raw.WriteByte(bitmap.Pixels[i + 1]);
                raw.WriteByte(bitmap.Pixels[i]);
                raw.WriteByte(bitmap.Pixels[i + 3]);
            }
        }
        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            raw.WriteTo(z);
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteInt(header, 0, bitmap.Width);
        WriteInt(header, 4, bitmap.Height);
        header[8] = 8; header[9] = 6;
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void WriteInt(byte[] b, int o, int v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteInt(len, 0, data.Length);
        s.Write(len);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc(typeBytes, data);
        var c = new byte[4];
        WriteInt(c, 0, (int)crc);
        s.Write(c);
    }

    private static uint Crc(byte[] a, byte[] b)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte x in a.Concat(b))
        {
            c ^= x;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }
}
