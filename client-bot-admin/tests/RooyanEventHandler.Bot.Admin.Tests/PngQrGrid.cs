using System.IO.Compression;
using System.Text;

namespace RooyanEventHandler.Bot.Admin.Tests;

/// <summary>
/// Minimal PNG → module-grid reader for QRCoder's <c>PngByteQRCode</c> output
/// (grayscale, bit depth 1 or 8, non-interlaced, zlib-compressed IDAT).
/// It exists so a test can prove that the PIXELS of a generated QR image are
/// exactly the QR matrix of the expected deep link — not merely that "some
/// PNG" came back.
/// </summary>
internal static class PngQrGrid
{
    /// <summary>Decodes every module (true = black/on) at the given pixels-per-module scale.</summary>
    public static bool[,] DecodeModules(byte[] png, int pixelsPerModule)
    {
        var (width, height, bitDepth, colorType, idat) = Parse(png);

        if (colorType != 0)
        {
            throw new InvalidOperationException($"expected grayscale PNG, got colorType={colorType}");
        }
        if (bitDepth is not (1 or 8))
        {
            throw new InvalidOperationException($"unsupported bitDepth={bitDepth}");
        }
        if (width != height || width % pixelsPerModule != 0)
        {
            throw new InvalidOperationException($"image {width}x{height} is not a {pixelsPerModule}px module grid");
        }

        var stride = width * bitDepth / 8;           // 1-bit rows are byte-aligned here (width % 8 == 0)
        var raw = Inflate(idat, (stride + 1) * height);
        var pixels = Unfilter(raw, height, stride);

        var modules = width / pixelsPerModule;
        var grid = new bool[modules, modules];
        for (var r = 0; r < modules; r++)
        {
            for (var c = 0; c < modules; c++)
            {
                var x = c * pixelsPerModule + pixelsPerModule / 2;   // module center sample
                var y = r * pixelsPerModule + pixelsPerModule / 2;
                grid[r, c] = IsBlack(pixels, stride, x, y, bitDepth);
            }
        }

        return grid;
    }

    /// <summary>Reads the PNG chunks: IHDR scalars + concatenated IDAT payload.</summary>
    private static (int Width, int Height, int BitDepth, int ColorType, MemoryStream Idat) Parse(byte[] png)
    {
        var sig = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        for (var i = 0; i < sig.Length; i++)
        {
            if (png[i] != sig[i]) throw new InvalidOperationException("not a PNG");
        }

        int width = 0, height = 0, bitDepth = 0, colorType = 0;
        var idat = new MemoryStream();
        var pos = 8;

        while (pos + 8 <= png.Length)
        {
            var length = Be(png, pos);
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            var data = pos + 8;

            switch (type)
            {
                case "IHDR":
                    width = Be(png, data);
                    height = Be(png, data + 4);
                    bitDepth = png[data + 8];
                    colorType = png[data + 9];
                    if (png[data + 10] != 0 || png[data + 11] != 0 || png[data + 12] != 0)
                    {
                        throw new InvalidOperationException("unsupported compression/filter/interlace");
                    }
                    break;

                case "IDAT":
                    idat.Write(png, data, length);
                    break;

                case "IEND":
                    pos = png.Length;
                    continue;
            }

            pos = data + length + 4; // skip CRC
        }

        return (width, height, bitDepth, colorType, idat);
    }

    private static int Be(byte[] b, int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];

    private static byte[] Inflate(MemoryStream idat, int expectedLength)
    {
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var buf = new byte[expectedLength];
        z.ReadExactly(buf);
        return buf;
    }

    /// <summary>Applies the per-scanline PNG filters (None/Sub/Up/Average/Paeth); bpp = 1 (gray).</summary>
    private static byte[] Unfilter(byte[] raw, int height, int stride)
    {
        const int bpp = 1;
        var outBytes = new byte[height * stride];
        var prior = new byte[stride];
        var cur = new byte[stride];

        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            Array.Copy(raw, y * (stride + 1) + 1, cur, 0, stride);

            switch (filter)
            {
                case 0:
                    break;
                case 1:
                    for (var i = bpp; i < stride; i++) cur[i] = (byte)(cur[i] + cur[i - bpp]);
                    break;
                case 2:
                    for (var i = 0; i < stride; i++) cur[i] = (byte)(cur[i] + prior[i]);
                    break;
                case 3:
                    for (var i = 0; i < stride; i++)
                    {
                        var left = i >= bpp ? cur[i - bpp] : 0;
                        cur[i] = (byte)(cur[i] + ((left + prior[i]) >> 1));
                    }
                    break;
                case 4:
                    for (var i = 0; i < stride; i++)
                    {
                        var a = i >= bpp ? cur[i - bpp] : 0;
                        var b = prior[i];
                        var c = i >= bpp ? prior[i - bpp] : 0;
                        var p = a + b - c;
                        var pa = Math.Abs(p - a);
                        var pb = Math.Abs(p - b);
                        var pc = Math.Abs(p - c);
                        var pred = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
                        cur[i] = (byte)(cur[i] + pred);
                    }
                    break;
                default:
                    throw new InvalidOperationException($"unknown PNG filter {filter}");
            }

            Array.Copy(cur, 0, outBytes, y * stride, stride);
            Array.Copy(cur, prior, stride);
        }

        return outBytes;
    }

    /// <summary>Sample luminance: value 0 (black) means the QR module is ON.</summary>
    private static bool IsBlack(byte[] pixels, int stride, int x, int y, int bitDepth)
        => bitDepth switch
        {
            8 => pixels[y * stride + x] < 128,
            1 => ((pixels[y * stride + (x >> 3)] >> (7 - (x & 7))) & 1) == 0,
            _ => false
        };
}
