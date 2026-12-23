using Graft.Protocol.Framing;

namespace Graft.Protocol.Tests;

public sealed class FrameIOTests
{
    /// <summary>
    /// WriteAsync/ReadAsync round-trips a non-empty payload on a MemoryStream.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - UTF-8 payload bytes for "hello-graft"
    ///
    /// Steps:
    /// - FrameIO.WriteAsync then seek to 0
    /// - FrameIO.ReadAsync
    ///
    /// Expected:
    /// - Read bytes equal the original payload
    /// </remarks>
    [Fact]
    public async Task WriteThenRead_RoundTripsPayload()
    {
        await using var stream = new MemoryStream();
        var payload = "hello-graft"u8.ToArray();

        await FrameIO.WriteAsync(stream, payload);
        stream.Position = 0;

        var read = await FrameIO.ReadAsync(stream);
        Assert.Equal(payload, read);
    }

    /// <summary>
    /// Empty payloads are valid frames (length prefix 0).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - Empty payload
    ///
    /// Steps:
    /// - WriteAsync empty payload, seek to 0, ReadAsync
    ///
    /// Expected:
    /// - Read result is an empty byte array
    /// </remarks>
    [Fact]
    public async Task WriteThenRead_EmptyPayload_Succeeds()
    {
        await using var stream = new MemoryStream();

        await FrameIO.WriteAsync(stream, ReadOnlyMemory<byte>.Empty);
        stream.Position = 0;

        var read = await FrameIO.ReadAsync(stream);
        Assert.Empty(read);
    }

    /// <summary>
    /// WriteAsync rejects payloads larger than maxPayloadBytes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - 8-byte payload with maxPayloadBytes = 4
    ///
    /// Steps:
    /// - Call FrameIO.WriteAsync
    ///
    /// Expected:
    /// - Throws InvalidOperationException
    /// </remarks>
    [Fact]
    public async Task Write_WhenPayloadExceedsMax_Throws()
    {
        await using var stream = new MemoryStream();
        var payload = new byte[8];

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await FrameIO.WriteAsync(stream, payload, maxPayloadBytes: 4));
    }

    /// <summary>
    /// ReadAsync rejects frames whose declared length exceeds maxPayloadBytes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Stream containing a valid 16-byte frame written with default max
    /// - Read with maxPayloadBytes = 8
    ///
    /// Steps:
    /// - Write 16-byte frame, seek to 0
    /// - ReadAsync with a smaller max
    ///
    /// Expected:
    /// - Throws InvalidOperationException
    /// </remarks>
    [Fact]
    public async Task Read_WhenLengthExceedsMax_Throws()
    {
        await using var stream = new MemoryStream();
        await FrameIO.WriteAsync(stream, new byte[16]);
        stream.Position = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await FrameIO.ReadAsync(stream, maxPayloadBytes: 8));
    }

    /// <summary>
    /// WriteAsync throws ArgumentOutOfRangeException when maxPayloadBytes is negative.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - Negative maxPayloadBytes (-1)
    ///
    /// Steps:
    /// - Call FrameIO.WriteAsync with maxPayloadBytes = -1
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public async Task Write_WhenMaxPayloadBytesIsNegative_ThrowsArgumentOutOfRange()
    {
        await using var stream = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await FrameIO.WriteAsync(stream, ReadOnlyMemory<byte>.Empty, maxPayloadBytes: -1)
        );
    }

    /// <summary>
    /// ReadAsync throws ArgumentOutOfRangeException when maxPayloadBytes is negative.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - Negative maxPayloadBytes (-1)
    ///
    /// Steps:
    /// - Call FrameIO.ReadAsync with maxPayloadBytes = -1
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public async Task Read_WhenMaxPayloadBytesIsNegative_ThrowsArgumentOutOfRange()
    {
        await using var stream = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await FrameIO.ReadAsync(stream, maxPayloadBytes: -1));
    }

    /// <summary>
    /// WriteAsync and ReadAsync still allow empty payloads when maxPayloadBytes is zero.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - Empty payload and maxPayloadBytes = 0
    ///
    /// Steps:
    /// - Call FrameIO.WriteAsync, seek to 0, then call FrameIO.ReadAsync
    ///
    /// Expected:
    /// - Returns an empty byte array without throwing
    /// </remarks>
    [Fact]
    public async Task WriteThenRead_ZeroMaxPayloadBytesWithEmptyPayload_Succeeds()
    {
        await using var stream = new MemoryStream();

        await FrameIO.WriteAsync(stream, ReadOnlyMemory<byte>.Empty, maxPayloadBytes: 0);
        stream.Position = 0;

        var read = await FrameIO.ReadAsync(stream, maxPayloadBytes: 0);
        Assert.Empty(read);
    }

    /// <summary>
    /// ReadAsync throws EndOfStreamException when the stream ends mid-frame.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MemoryStream containing only 2 bytes of a 4-byte length prefix
    ///
    /// Steps:
    /// - Call FrameIO.ReadAsync on the truncated stream
    ///
    /// Expected:
    /// - Throws EndOfStreamException
    /// </remarks>
    [Fact]
    public async Task Read_WhenStreamEndsMidPrefix_ThrowsEndOfStream()
    {
        await using var stream = new MemoryStream([1, 0]);

        await Assert.ThrowsAsync<EndOfStreamException>(async () => await FrameIO.ReadAsync(stream));
    }
}
