using System.Buffers.Binary;
using System.IO.Compression;
using Graft.Core.Imaging;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for the pure-managed <see cref="PngCodec"/> decoder and encoder.
/// </summary>
public sealed class PngCodecTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// EncodeRgba and Decode round-trip an RGBA image with exact pixel values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 3x2 RGBA pixel buffer with distinct color and alpha values
    ///
    /// Steps:
    /// - Encode the buffer with PngCodec.EncodeRgba
    /// - Decode the resulting PNG bytes with PngCodec.Decode
    ///
    /// Expected:
    /// - Decoded width, height, and RGBA pixel bytes equal the original input
    /// </remarks>
    [Fact]
    public void EncodeRgba_Decode_RoundTripsExactPixels()
    {
        var rgba = new byte[] { 10, 20, 30, 255, 40, 50, 60, 128, 70, 80, 90, 0, 100, 110, 120, 200, 130, 140, 150, 64, 255, 0, 255, 255 };

        var png = PngCodec.EncodeRgba(3, 2, rgba);
        var decoded = PngCodec.Decode(png);

        Assert.Equal(3, decoded.Width);
        Assert.Equal(2, decoded.Height);
        Assert.Equal(rgba, decoded.Pixels);
    }

    /// <summary>
    /// Decode supports 8-bit Grayscale (0), RGB (2), GrayscaleAlpha (4), and RGBA (6) PNG color types.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Hand-crafted valid 2x1 PNGs for color types 0, 2, 4, and 6
    ///
    /// Steps:
    /// - Decode each PNG with PngCodec.Decode
    ///
    /// Expected:
    /// - Each color type converts to the expected 8-bit RGBA pixel sequence
    /// </remarks>
    [Theory]
    [InlineData(0, new byte[] { 42, 200 }, new byte[] { 42, 42, 42, 255, 200, 200, 200, 255 })]
    [InlineData(2, new byte[] { 10, 20, 30, 250, 128, 5 }, new byte[] { 10, 20, 30, 255, 250, 128, 5, 255 })]
    [InlineData(4, new byte[] { 90, 100, 180, 255 }, new byte[] { 90, 90, 90, 100, 180, 180, 180, 255 })]
    [InlineData(6, new byte[] { 1, 2, 3, 4, 200, 150, 100, 50 }, new byte[] { 1, 2, 3, 4, 200, 150, 100, 50 })]
    public void Decode_AllSupportedColorTypes_ConvertsToExpectedRgba(byte colorType, byte[] rawRow, byte[] expectedRgba)
    {
        var scanline = new byte[1 + rawRow.Length];
        scanline[0] = 0; // Filter 0 (None)
        Buffer.BlockCopy(rawRow, 0, scanline, 1, rawRow.Length);

        var png = BuildCustomPng(width: 2, height: 1, bitDepth: 8, colorType: colorType, rawScanlines: scanline);
        var decoded = PngCodec.Decode(png);

        Assert.Equal(2, decoded.Width);
        Assert.Equal(1, decoded.Height);
        Assert.Equal(expectedRgba, decoded.Pixels);
    }

    /// <summary>
    /// Decode reconstructs pixels accurately across all five PNG scanline filter types (0 through 4).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 4x3 RGBA image encoded manually with each PNG scanline filter type (0=None, 1=Sub, 2=Up, 3=Average, 4=Paeth)
    ///
    /// Steps:
    /// - Apply the filter to every scanline, build a valid PNG, and call PngCodec.Decode
    ///
    /// Expected:
    /// - Decoded RGBA pixels match the original unfiltered pixels for every filter type
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Decode_AllFiveScanlineFilters_ReconstructsOriginalPixels(byte filterType)
    {
        const int width = 4;
        const int height = 3;
        const int bpp = 4;
        var stride = width * bpp;
        var original = new byte[width * height * bpp];
        for (var i = 0; i < original.Length; i++)
        {
            original[i] = (byte)(((i * 37) + 13) % 256);
        }

        var rawScanlines = new byte[height * (1 + stride)];
        for (var y = 0; y < height; y++)
        {
            var dstRow = y * (1 + stride);
            rawScanlines[dstRow] = filterType;
            for (var x = 0; x < stride; x++)
            {
                var cur = original[(y * stride) + x];
                var left = x >= bpp ? original[(y * stride) + x - bpp] : (byte)0;
                var up = y > 0 ? original[((y - 1) * stride) + x] : (byte)0;
                var upLeft = y > 0 && x >= bpp ? original[((y - 1) * stride) + x - bpp] : (byte)0;

                byte predictor = filterType switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (byte)((left + up) >> 1),
                    4 => Paeth(left, up, upLeft),
                    _ => throw new ArgumentOutOfRangeException(nameof(filterType)),
                };
                rawScanlines[dstRow + 1 + x] = (byte)(cur - predictor);
            }
        }

        var png = BuildCustomPng(width, height, bitDepth: 8, colorType: 6, rawScanlines);
        var decoded = PngCodec.Decode(png);

        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(original, decoded.Pixels);
    }

    /// <summary>
    /// Decode rejects invalid PNG signatures and corrupted chunk CRCs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A valid 1x1 PNG encoded by PngCodec.EncodeRgba
    ///
    /// Steps:
    /// - Corrupt the signature byte and call PngCodec.Decode
    /// - Corrupt a byte inside the IHDR chunk CRC and call PngCodec.Decode
    ///
    /// Expected:
    /// - Both calls throw InvalidDataException
    /// </remarks>
    [Fact]
    public void Decode_InvalidSignatureOrCorruptedCrc_ThrowsInvalidDataException()
    {
        var valid = PngCodec.EncodeRgba(1, 1, [10, 20, 30, 255]);

        var badSig = valid.ToArray();
        badSig[0] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(badSig));

        var badCrc = valid.ToArray();
        badCrc[8 + 4 + 4 + 13] ^= 0x01; // Flip bit in IHDR CRC
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(badCrc));
    }

    /// <summary>
    /// Decode rejects PNGs whose width or height exceeds 16,384 px or whose total pixel count exceeds 64 MP.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Synthetic PNG headers declaring 16,385x1, 1x16,385, and 10,000x7,000 (70 MP > 67,108,864)
    ///
    /// Steps:
    /// - Call PngCodec.Decode for each oversized header
    ///
    /// Expected:
    /// - Each call throws InvalidDataException without allocating the oversized image buffer
    /// </remarks>
    [Theory]
    [InlineData(16_385, 1)]
    [InlineData(1, 16_385)]
    [InlineData(10_000, 7_000)]
    public void Decode_OversizedDimensionsOrPixelCount_ThrowsInvalidDataException(int width, int height)
    {
        var png = BuildCustomPng(width, height, bitDepth: 8, colorType: 6, rawScanlines: [0, 0, 0, 0, 0]);
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(png));
    }

    /// <summary>
    /// Decode rejects a decompression-bomb IDAT payload that expands beyond height * (1 + width * bytesPerPixel).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A 2x2 RGBA PNG (expected decompressed size: 2 * (1 + 8) = 18 bytes) whose IDAT zlib stream decompresses to 1 MB of zeros
    ///
    /// Steps:
    /// - Call PngCodec.Decode on the crafted bomb PNG
    ///
    /// Expected:
    /// - Throws InvalidDataException immediately when decompressed output exceeds the expected 18 bytes
    /// </remarks>
    [Fact]
    public void Decode_DecompressionBombPayload_ThrowsInvalidDataException()
    {
        var oversizedRaw = new byte[1024 * 1024];
        var bombPng = BuildCustomPng(width: 2, height: 2, bitDepth: 8, colorType: 6, rawScanlines: oversizedRaw);

        var ex = Assert.Throws<InvalidDataException>(() => PngCodec.Decode(bombPng));
        Assert.Contains("exceeds", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static byte Paeth(int a, int b, int c)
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

    private static byte[] BuildCustomPng(int width, int height, byte bitDepth, byte colorType, byte[] rawScanlines)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(rawScanlines, 0, rawScanlines.Length);
        }

        using var output = new MemoryStream();
        output.Write(PngSignature);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;

        WriteChunk(output, "IHDR"u8, ihdr);
        WriteChunk(output, "IDAT"u8, compressed.ToArray());
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, payload.Length);
        output.Write(buf);
        output.Write(type);
        output.Write(payload);

        var combined = new byte[4 + payload.Length];
        type.CopyTo(combined);
        payload.CopyTo(combined.AsSpan(4));
        BinaryPrimitives.WriteUInt32BigEndian(buf, ComputeCrc32(combined));
        output.Write(buf);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
