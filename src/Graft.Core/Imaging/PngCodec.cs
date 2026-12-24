using System.Buffers.Binary;
using System.IO.Compression;

namespace Graft.Core.Imaging;

/// <summary>
/// Minimal pure-managed PNG decoder and encoder built on <see cref="ZLibStream"/> (no native graphics dependencies).
/// </summary>
/// <remarks>
/// Decodes 8-bit non-interlaced Grayscale (0), RGB (2), Grayscale+Alpha (4), and RGBA (6) PNGs with scanline filters 0–4,
/// enforcing dimension and decompression-bomb limits. Encodes 8-bit RGBA PNGs.
/// </remarks>
internal static class PngCodec
{
    internal const int MaxDimension = 16_384;
    internal const long MaxTotalPixels = 67_108_864L;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] CrcTable = BuildCrcTable();

    internal readonly record struct RgbaImage(int Width, int Height, byte[] Pixels);

    internal static RgbaImage Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || !data[..8].SequenceEqual(PngSignature))
        {
            throw new InvalidDataException("Invalid PNG signature.");
        }

        var offset = 8;
        var sawIhdr = false;
        var sawIend = false;
        var sawIdat = false;
        var width = 0;
        var height = 0;
        byte colorType = 0;
        var bytesPerPixel = 0;

        using var idatStream = new MemoryStream();

        while (offset < data.Length)
        {
            if (data.Length - offset < 12)
            {
                throw new InvalidDataException("Truncated PNG chunk header.");
            }

            var chunkLengthU32 = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
            if (chunkLengthU32 > int.MaxValue)
            {
                throw new InvalidDataException("PNG chunk length exceeds supported maximum.");
            }

            var chunkLength = (int)chunkLengthU32;
            var chunkEnd = (long)offset + 12L + chunkLength;
            if (chunkEnd > data.Length)
            {
                throw new InvalidDataException("Truncated PNG chunk payload.");
            }

            var typeSpan = data.Slice(offset + 4, 4);
            var payloadSpan = data.Slice(offset + 8, chunkLength);
            var expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset + 8 + chunkLength, 4));
            var actualCrc = ComputeCrc32(data.Slice(offset + 4, 4 + chunkLength));
            if (actualCrc != expectedCrc)
            {
                throw new InvalidDataException($"PNG chunk CRC mismatch (expected 0x{expectedCrc:X8}, computed 0x{actualCrc:X8}).");
            }

            var chunkType = BinaryPrimitives.ReadUInt32BigEndian(typeSpan);
            offset = (int)chunkEnd;

            if (!sawIhdr)
            {
                if (chunkType != ChunkTypes.Ihdr)
                {
                    throw new InvalidDataException("PNG must begin with an IHDR chunk.");
                }

                if (chunkLength != 13)
                {
                    throw new InvalidDataException($"Invalid IHDR chunk length {chunkLength}; expected 13.");
                }

                var rawWidth = BinaryPrimitives.ReadUInt32BigEndian(payloadSpan.Slice(0, 4));
                var rawHeight = BinaryPrimitives.ReadUInt32BigEndian(payloadSpan.Slice(4, 4));
                if (rawWidth == 0 || rawHeight == 0)
                {
                    throw new InvalidDataException("PNG dimensions must be positive.");
                }

                if (rawWidth > MaxDimension || rawHeight > MaxDimension)
                {
                    throw new InvalidDataException(
                        $"PNG dimensions {rawWidth}x{rawHeight} exceed the maximum allowed dimension of {MaxDimension} px."
                    );
                }

                var totalPixels = (long)rawWidth * rawHeight;
                if (totalPixels > MaxTotalPixels)
                {
                    throw new InvalidDataException($"PNG total pixel count {totalPixels} exceeds the maximum allowed {MaxTotalPixels} pixels.");
                }

                var bitDepth = payloadSpan[8];
                colorType = payloadSpan[9];
                var compressionMethod = payloadSpan[10];
                var filterMethod = payloadSpan[11];
                var interlaceMethod = payloadSpan[12];

                if (bitDepth != 8)
                {
                    throw new InvalidDataException($"Unsupported PNG bit depth {bitDepth}; only 8-bit PNGs are supported.");
                }

                bytesPerPixel = colorType switch
                {
                    0 => 1,
                    2 => 3,
                    4 => 2,
                    6 => 4,
                    _ => throw new InvalidDataException(
                        $"Unsupported PNG color type {colorType}; supported types are 0 (Grayscale), 2 (RGB), 4 (GrayscaleAlpha), and 6 (RGBA)."
                    ),
                };

                if (compressionMethod != 0)
                {
                    throw new InvalidDataException($"Unsupported PNG compression method {compressionMethod}.");
                }

                if (filterMethod != 0)
                {
                    throw new InvalidDataException($"Unsupported PNG filter method {filterMethod}.");
                }

                if (interlaceMethod != 0)
                {
                    throw new InvalidDataException($"Unsupported PNG interlace method {interlaceMethod}; only non-interlaced PNGs are supported.");
                }

                width = (int)rawWidth;
                height = (int)rawHeight;
                sawIhdr = true;
                continue;
            }

            if (chunkType == ChunkTypes.Ihdr)
            {
                throw new InvalidDataException("Duplicate IHDR chunk.");
            }

            if (chunkType == ChunkTypes.Idat)
            {
                sawIdat = true;
                idatStream.Write(payloadSpan);
                continue;
            }

            if (chunkType == ChunkTypes.Iend)
            {
                if (chunkLength != 0)
                {
                    throw new InvalidDataException($"Invalid IEND chunk length {chunkLength}; expected 0.");
                }

                sawIend = true;
                break;
            }
        }

        if (!sawIhdr)
        {
            throw new InvalidDataException("PNG is missing an IHDR chunk.");
        }

        if (!sawIdat)
        {
            throw new InvalidDataException("PNG is missing IDAT image data.");
        }

        if (!sawIend)
        {
            throw new InvalidDataException("PNG is missing an IEND chunk.");
        }

        var stride = width * bytesPerPixel;
        var expectedDecompressedSize = (long)height * (1L + stride);
        var rawScanlines = DecompressExact(idatStream, (int)expectedDecompressedSize);
        var rgbaPixels = UnfilterAndConvertToRgba(rawScanlines, width, height, colorType, bytesPerPixel);
        return new RgbaImage(width, height, rgbaPixels);
    }

    internal static byte[] EncodeRgba(int width, int height, ReadOnlySpan<byte> rgbaPixels)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "PNG dimensions must be positive.");
        }

        if (width > MaxDimension || height > MaxDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"PNG dimensions {width}x{height} exceed the maximum allowed {MaxDimension} px.");
        }

        var totalPixels = (long)width * height;
        if (totalPixels > MaxTotalPixels)
        {
            throw new ArgumentOutOfRangeException(
                nameof(width),
                $"PNG total pixel count {totalPixels} exceeds the maximum allowed {MaxTotalPixels} pixels."
            );
        }

        var expectedLength = checked(width * height * 4);
        if (rgbaPixels.Length != expectedLength)
        {
            throw new ArgumentException(
                $"Expected {expectedLength} RGBA bytes for {width}x{height} image, got {rgbaPixels.Length}.",
                nameof(rgbaPixels)
            );
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var stride = width * 4;
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0); // Filter 0 (None)
                zlib.Write(rgbaPixels.Slice(y * stride, stride));
            }
        }

        var idatPayload = compressed.ToArray();

        using var output = new MemoryStream(8 + 25 + 12 + idatPayload.Length + 12);
        output.Write(PngSignature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(4, 4), height);
        ihdr[8] = 8; // Bit depth
        ihdr[9] = 6; // Color type: RGBA
        ihdr[10] = 0; // Compression: deflate
        ihdr[11] = 0; // Filter: adaptive
        ihdr[12] = 0; // Interlace: none
        WriteChunk(output, "IHDR"u8, ihdr);
        WriteChunk(output, "IDAT"u8, idatPayload);
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);

        return output.ToArray();
    }

    private static byte[] DecompressExact(MemoryStream idatStream, int expectedSize)
    {
        idatStream.Position = 0;
        var buffer = new byte[expectedSize];
        var totalRead = 0;

        try
        {
            using var zlib = new ZLibStream(idatStream, CompressionMode.Decompress, leaveOpen: true);
            while (totalRead < expectedSize)
            {
                var read = zlib.Read(buffer, totalRead, expectedSize - totalRead);
                if (read == 0)
                {
                    throw new InvalidDataException($"PNG decompressed data is truncated (read {totalRead} of {expectedSize} bytes).");
                }

                totalRead += read;
            }

            Span<byte> probe = stackalloc byte[1];
            if (zlib.Read(probe) > 0)
            {
                throw new InvalidDataException($"PNG decompressed data exceeds the expected {expectedSize} bytes.");
            }
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("PNG compressed stream ended unexpectedly.", ex);
        }

        return buffer;
    }

    private static byte[] UnfilterAndConvertToRgba(byte[] rawScanlines, int width, int height, byte colorType, int bytesPerPixel)
    {
        var stride = width * bytesPerPixel;
        var prevRow = new byte[stride];
        var currRow = new byte[stride];
        var rgba = new byte[checked(width * height * 4)];

        for (var y = 0; y < height; y++)
        {
            var rowStart = y * (stride + 1);
            var filter = rawScanlines[rowStart];
            var srcOffset = rowStart + 1;

            switch (filter)
            {
                case 0: // None
                    Buffer.BlockCopy(rawScanlines, srcOffset, currRow, 0, stride);
                    break;

                case 1: // Sub
                    for (var x = 0; x < stride; x++)
                    {
                        var left = x >= bytesPerPixel ? currRow[x - bytesPerPixel] : 0;
                        currRow[x] = (byte)(rawScanlines[srcOffset + x] + left);
                    }

                    break;

                case 2: // Up
                    for (var x = 0; x < stride; x++)
                    {
                        var up = y > 0 ? prevRow[x] : 0;
                        currRow[x] = (byte)(rawScanlines[srcOffset + x] + up);
                    }

                    break;

                case 3: // Average
                    for (var x = 0; x < stride; x++)
                    {
                        var left = x >= bytesPerPixel ? currRow[x - bytesPerPixel] : 0;
                        var up = y > 0 ? prevRow[x] : 0;
                        currRow[x] = (byte)(rawScanlines[srcOffset + x] + ((left + up) >> 1));
                    }

                    break;

                case 4: // Paeth
                    for (var x = 0; x < stride; x++)
                    {
                        var left = x >= bytesPerPixel ? currRow[x - bytesPerPixel] : 0;
                        var up = y > 0 ? prevRow[x] : 0;
                        var upLeft = y > 0 && x >= bytesPerPixel ? prevRow[x - bytesPerPixel] : 0;
                        currRow[x] = (byte)(rawScanlines[srcOffset + x] + PaethPredictor(left, up, upLeft));
                    }

                    break;

                default:
                    throw new InvalidDataException($"Unsupported PNG scanline filter {filter} at row {y}.");
            }

            var dstRowOffset = y * width * 4;
            switch (colorType)
            {
                case 0: // Grayscale
                    for (var x = 0; x < width; x++)
                    {
                        var g = currRow[x];
                        var dst = dstRowOffset + (x * 4);
                        rgba[dst] = g;
                        rgba[dst + 1] = g;
                        rgba[dst + 2] = g;
                        rgba[dst + 3] = 255;
                    }

                    break;

                case 2: // RGB
                    for (var x = 0; x < width; x++)
                    {
                        var src = x * 3;
                        var dst = dstRowOffset + (x * 4);
                        rgba[dst] = currRow[src];
                        rgba[dst + 1] = currRow[src + 1];
                        rgba[dst + 2] = currRow[src + 2];
                        rgba[dst + 3] = 255;
                    }

                    break;

                case 4: // Grayscale + Alpha
                    for (var x = 0; x < width; x++)
                    {
                        var src = x * 2;
                        var g = currRow[src];
                        var dst = dstRowOffset + (x * 4);
                        rgba[dst] = g;
                        rgba[dst + 1] = g;
                        rgba[dst + 2] = g;
                        rgba[dst + 3] = currRow[src + 1];
                    }

                    break;

                case 6: // RGBA
                    Buffer.BlockCopy(currRow, 0, rgba, dstRowOffset, stride);
                    break;
            }

            (prevRow, currRow) = (currRow, prevRow);
        }

        return rgba;
    }

    private static byte PaethPredictor(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return (byte)a;
        }

        return pb <= pc ? (byte)b : (byte)c;
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> payload)
    {
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        output.Write(header);
        output.Write(chunkType);
        output.Write(payload);

        var crc = UpdateCrc32(0xFFFFFFFFu, chunkType);
        crc = UpdateCrc32(crc, payload) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(header, crc);
        output.Write(header);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data) => UpdateCrc32(0xFFFFFFFFu, data) ^ 0xFFFFFFFFu;

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data)
    {
        for (var i = 0; i < data.Length; i++)
        {
            crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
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

    private static class ChunkTypes
    {
        public const uint Ihdr = 0x49484452u; // "IHDR"
        public const uint Idat = 0x49444154u; // "IDAT"
        public const uint Iend = 0x49454E44u; // "IEND"
    }
}
