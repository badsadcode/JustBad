using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace JustBad.Core.Atlas;

/// <summary>
/// Minimal PNG reader for atlas masks: 8-bit, non-interlaced, grey / grey+alpha / RGB / RGBA. Returns the FIRST
/// channel only (masks are greyscale; a mask repainted in an RGB paint tool still works if painted in grey).
/// Kept in Core so world generation never needs an engine.
/// </summary>
public static class PngReader
{
    public sealed record Gray8(int Width, int Height, byte[] Pixels)
    {
        public byte this[int x, int y] => Pixels[y * Width + x];
    }

    public static Gray8 ReadFirstChannel(byte[] png)
    {
        ReadOnlySpan<byte> sig = [137, 80, 78, 71, 13, 10, 26, 10];
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(sig)) throw new InvalidDataException("Not a PNG file.");

        int width = 0, height = 0, channels = 0;
        using var idat = new MemoryStream();
        int pos = 8;
        while (pos + 8 <= png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            var data = png.AsSpan(pos + 8, len);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                byte depth = data[8], colour = data[9], interlace = data[12];
                if (depth != 8 || interlace != 0)
                    throw new InvalidDataException($"Atlas PNGs must be 8-bit, non-interlaced (got depth {depth}, interlace {interlace}).");
                channels = colour switch
                {
                    0 => 1, 4 => 2, 2 => 3, 6 => 4,
                    _ => throw new InvalidDataException($"Unsupported PNG colour type {colour} (save as greyscale or RGB)."),
                };
            }
            else if (type == "IDAT") idat.Write(data);
            else if (type == "IEND") break;
            pos += 12 + len;
        }
        if (channels == 0) throw new InvalidDataException("PNG has no IHDR.");

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        int stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        int read = 0;
        while (read < raw.Length)
        {
            int n = z.Read(raw, read, raw.Length - read);
            if (n == 0) throw new InvalidDataException("PNG image data is truncated.");
            read += n;
        }

        var cur = new byte[stride];
        var prev = new byte[stride];
        var outPixels = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int filter = raw[y * (stride + 1)];
            Array.Copy(raw, y * (stride + 1) + 1, cur, 0, stride);
            Unfilter(filter, cur, prev, channels);
            for (int x = 0; x < width; x++) outPixels[y * width + x] = cur[x * channels];
            (cur, prev) = (prev, cur);
        }
        return new Gray8(width, height, outPixels);
    }

    private static void Unfilter(int filter, byte[] cur, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0: return;
            case 1: for (int i = bpp; i < cur.Length; i++) cur[i] += cur[i - bpp]; return;
            case 2: for (int i = 0; i < cur.Length; i++) cur[i] += prev[i]; return;
            case 3:
                for (int i = 0; i < cur.Length; i++)
                    cur[i] += (byte)(((i >= bpp ? cur[i - bpp] : 0) + prev[i]) / 2);
                return;
            case 4:
                for (int i = 0; i < cur.Length; i++)
                {
                    int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    cur[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                return;
            default: throw new InvalidDataException($"Bad PNG filter {filter}.");
        }
    }
}
