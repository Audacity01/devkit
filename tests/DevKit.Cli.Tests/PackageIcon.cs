using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace DevKit.Cli.Tests;

/// <summary>
/// Draws the NuGet package icon, <c>src/DevKit.Cli/icon.png</c>: a lowercase "dk" monogram on a dark rounded tile,
/// 128 by 128 pixels. Each pixel counts 8 x 8 samples against shapes built from <c>+</c>, <c>-</c>, <c>*</c>,
/// <c>/</c> and comparisons only, and colours are mixed in integers, so every platform draws the same pixels. Also
/// reads and writes the 8-bit RGBA PNG files the icon is stored in.
/// </summary>
internal static class PackageIcon
{
    public const int Size = 128;

    private const int SamplesPerAxis = 8;
    private const int SamplesPerPixel = SamplesPerAxis * SamplesPerAxis;

    private static readonly byte[] s_pngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] s_crcTable = BuildCrcTable();

    // Tile: slate #0F172A. Monogram: teal #5EEAD4 (a contrast ratio of about 12:1 against the tile).
    private static readonly byte[] s_tile = [0x0F, 0x17, 0x2A];
    private static readonly byte[] s_ink = [0x5E, 0xEA, 0xD4];

    /// <summary>Renders the icon as straight (not premultiplied) RGBA, row by row from the top left.</summary>
    public static byte[] Render()
    {
        var rgba = new byte[Size * Size * 4];
        for (var py = 0; py < Size; py++)
        {
            for (var px = 0; px < Size; px++)
            {
                int tile = 0, ink = 0;
                for (var sy = 0; sy < SamplesPerAxis; sy++)
                {
                    for (var sx = 0; sx < SamplesPerAxis; sx++)
                    {
                        var x = px + ((sx + 0.5) / SamplesPerAxis);
                        var y = py + ((sy + 0.5) / SamplesPerAxis);
                        if (InTile(x, y))
                        {
                            tile++;
                            if (InMonogram(x, y))
                            {
                                ink++;
                            }
                        }
                    }
                }

                if (tile == 0)
                {
                    continue; // fully transparent corner
                }

                var i = ((py * Size) + px) * 4;
                for (var c = 0; c < 3; c++)
                {
                    rgba[i + c] = (byte)(((s_tile[c] * (tile - ink)) + (s_ink[c] * ink) + (tile / 2)) / tile);
                }

                rgba[i + 3] = (byte)(((255 * tile) + (SamplesPerPixel / 2)) / SamplesPerPixel);
            }
        }

        return rgba;
    }

    // A square tile with rounded corners, filling the whole icon.
    private static bool InTile(double x, double y)
    {
        const double Radius = 24;
        var cx = Math.Clamp(x, Radius, Size - Radius);
        var cy = Math.Clamp(y, Radius, Size - Radius);
        return Square(x - cx) + Square(y - cy) <= Radius * Radius;
    }

    // Geometric lowercase letters with an 11-pixel stroke: ascenders from y = 27, x-height from y = 57, baseline
    // at y = 101.
    private static bool InMonogram(double x, double y)
    {
        const double Top = 27, XHeight = 57, Baseline = 101, Stroke = 11;

        // "d": a ring for the bowl, and a stem on its right that rises to the ascender line.
        const double BowlX = 37, BowlY = (XHeight + Baseline) / 2, BowlOuter = (Baseline - XHeight) / 2;
        var bowl = Square(x - BowlX) + Square(y - BowlY);
        if (bowl <= BowlOuter * BowlOuter && bowl >= Square(BowlOuter - Stroke))
        {
            return true;
        }

        if (InRectangle(x, y, BowlX + BowlOuter - Stroke, Top, BowlX + BowlOuter, Baseline))
        {
            return true;
        }

        // "k": a stem, an arm up to the x-height line and a leg down to the baseline, both cut flat at those lines.
        const double StemLeft = 70;
        if (InRectangle(x, y, StemLeft, Top, StemLeft + Stroke, Baseline))
        {
            return true;
        }

        if (y >= XHeight && y <= Baseline
            && NearSegment(x, y, StemLeft + 7, 90, StemLeft + 40, 48, Stroke / 2))
        {
            return true;
        }

        return y <= Baseline && NearSegment(x, y, StemLeft + 19, 74, StemLeft + 42, 108, Stroke / 2);
    }

    private static bool InRectangle(double x, double y, double left, double top, double right, double bottom) =>
        x >= left && x <= right && y >= top && y <= bottom;

    // Whether (x, y) is within halfWidth of the segment from (x1, y1) to (x2, y2).
    private static bool NearSegment(double x, double y, double x1, double y1, double x2, double y2, double halfWidth)
    {
        double dx = x2 - x1, dy = y2 - y1;
        var t = Math.Clamp((((x - x1) * dx) + ((y - y1) * dy)) / ((dx * dx) + (dy * dy)), 0, 1);
        return Square(x - x1 - (t * dx)) + Square(y - y1 - (t * dy)) <= halfWidth * halfWidth;
    }

    private static double Square(double value) => value * value;

    /// <summary>
    /// Encodes straight RGBA pixels as a PNG with 8 bits per channel and no interlacing, applying one row filter to
    /// every row: 0 None (the icon's), 1 Sub, 2 Up, 3 Average or 4 Paeth.
    /// </summary>
    public static byte[] EncodePng(byte[] rgba, int width, int height, byte filter = 0)
    {
        var stride = width * 4;
        var scanlines = new MemoryStream();
        using (var zlib = new ZLibStream(scanlines, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var filtered = new byte[stride];
            for (var row = 0; row < height; row++)
            {
                ReadOnlySpan<byte> line = rgba.AsSpan(row * stride, stride);
                ReadOnlySpan<byte> previous = row == 0 ? new byte[stride] : rgba.AsSpan((row - 1) * stride, stride);
                for (var i = 0; i < stride; i++)
                {
                    filtered[i] = (byte)(line[i] - Predict(filter, line, previous, i));
                }

                zlib.WriteByte(filter);
                zlib.Write(filtered);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits per channel
        header[9] = 6; // colour type: RGBA

        var png = new MemoryStream();
        png.Write(s_pngSignature);
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", scanlines.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>
    /// Decodes an 8-bit RGBA, non-interlaced PNG into straight RGBA pixels. It undoes all five row filters, so a file
    /// that a PNG optimiser re-compressed still compares equal, and checks the signature and every chunk's CRC.
    /// </summary>
    public static (int Width, int Height, byte[] Rgba) DecodePng(byte[] png)
    {
        if (!png.AsSpan().StartsWith(s_pngSignature))
        {
            throw new InvalidDataException("Not a PNG file.");
        }

        int width = 0, height = 0;
        var compressed = new MemoryStream();
        for (var offset = s_pngSignature.Length; offset < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset));
            var typeAndData = png.AsSpan(offset + 4, 4 + length);
            var type = Encoding.ASCII.GetString(typeAndData[..4]);
            var data = typeAndData[4..];
            if (BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8 + length)) != Crc32(typeAndData))
            {
                throw new InvalidDataException($"The {type} chunk has a bad CRC.");
            }

            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    if (data[8] != 8 || data[9] != 6 || data[12] != 0)
                    {
                        throw new InvalidDataException("Only 8-bit RGBA PNG files without interlacing are supported.");
                    }

                    break;
                case "IDAT":
                    compressed.Write(data);
                    break;
                default:
                    break;
            }

            offset += 12 + length;
        }

        compressed.Position = 0;
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        var stride = width * 4;
        var rgba = new byte[height * stride];
        var filter = new byte[1];
        for (var row = 0; row < height; row++)
        {
            zlib.ReadExactly(filter);
            var line = rgba.AsSpan(row * stride, stride);
            zlib.ReadExactly(line);
            ReadOnlySpan<byte> previous = row == 0 ? new byte[stride] : rgba.AsSpan((row - 1) * stride, stride);
            for (var i = 0; i < stride; i++)
            {
                line[i] = (byte)(line[i] + Predict(filter[0], line, previous, i));
            }
        }

        return (width, height, rgba);
    }

    // The value a row filter predicts for byte i of a row from the bytes to its left and above (already decoded).
    private static int Predict(byte filter, ReadOnlySpan<byte> line, ReadOnlySpan<byte> previous, int i)
    {
        int left = i >= 4 ? line[i - 4] : 0, up = previous[i], upLeft = i >= 4 ? previous[i - 4] : 0;
        return filter switch
        {
            0 => 0,
            1 => left,
            2 => up,
            3 => (left + up) / 2,
            4 => Paeth(left, up, upLeft),
            _ => throw new InvalidDataException($"Unknown PNG row filter {filter}."),
        };
    }

    private static int Paeth(int left, int up, int upLeft)
    {
        var estimate = left + up - upLeft;
        int toLeft = Math.Abs(estimate - left), toUp = Math.Abs(estimate - up), toUpLeft = Math.Abs(estimate - upLeft);
        return toLeft <= toUp && toLeft <= toUpLeft ? left : toUp <= toUpLeft ? up : upLeft;
    }

    private static void WriteChunk(Stream png, string type, byte[] data)
    {
        var typeAndData = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, typeAndData);
        data.CopyTo(typeAndData, 4);

        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(typeAndData);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(typeAndData));
        png.Write(number);
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc = s_crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
