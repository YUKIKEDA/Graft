using System.Text.Json;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Protocol.Tests;

public sealed class JsonMessageCodecTests
{
    /// <summary>
    /// Request envelopes survive length-prefixed JSON round-trip.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - Request with v=Current, id, method getTree, params.depth=25
    ///
    /// Steps:
    /// - WriteRequestAsync, seek to 0, ReadRequestAsync
    ///
    /// Expected:
    /// - Fields and params.depth match the original request
    /// </remarks>
    [Fact]
    public async Task Request_RoundTrip_OverMemoryStream()
    {
        await using var stream = new MemoryStream();
        var request = new RequestMessage
        {
            V = ProtocolVersion.Current,
            Id = "1",
            Method = "getTree",
            Params = JsonSerializer.SerializeToElement(new { depth = 25 }),
        };

        await JsonMessageCodec.WriteRequestAsync(stream, request);
        stream.Position = 0;

        var decoded = await JsonMessageCodec.ReadRequestAsync(stream);
        Assert.Equal(ProtocolVersion.Current, decoded.V);
        Assert.Equal("1", decoded.Id);
        Assert.Equal("getTree", decoded.Method);
        Assert.True(decoded.Params.HasValue);
        Assert.Equal(25, decoded.Params.Value.GetProperty("depth").GetInt32());
    }

    /// <summary>
    /// Successful response envelopes round-trip with result and without error.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - Ok response with result.truncated=false
    ///
    /// Steps:
    /// - WriteResponseAsync, seek to 0, ReadResponseAsync
    ///
    /// Expected:
    /// - Ok is true, Error is null, result.truncated is false
    /// </remarks>
    [Fact]
    public async Task Response_Ok_RoundTrip_OverMemoryStream()
    {
        await using var stream = new MemoryStream();
        var response = new ResponseMessage
        {
            V = ProtocolVersion.Current,
            Id = "1",
            Ok = true,
            Result = JsonSerializer.SerializeToElement(new { truncated = false }),
        };

        await JsonMessageCodec.WriteResponseAsync(stream, response);
        stream.Position = 0;

        var decoded = await JsonMessageCodec.ReadResponseAsync(stream);
        Assert.True(decoded.Ok);
        Assert.Null(decoded.Error);
        Assert.True(decoded.Result.HasValue);
        Assert.False(decoded.Result.Value.GetProperty("truncated").GetBoolean());
    }

    /// <summary>
    /// Error responses preserve code, message, and details.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - Ok=false response with protocol.versionMismatch and details.actual=2
    ///
    /// Steps:
    /// - WriteResponseAsync, seek to 0, ReadResponseAsync
    ///
    /// Expected:
    /// - Ok is false; Error.Code/Message/Details match
    /// </remarks>
    [Fact]
    public async Task Response_Error_RoundTrip_IncludesCodeAndMessage()
    {
        await using var stream = new MemoryStream();
        var response = new ResponseMessage
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Ok = false,
            Error = new ErrorObject
            {
                Code = GraftErrorCodes.ProtocolVersionMismatch,
                Message = "expected v=1",
                Details = JsonSerializer.SerializeToElement(new { actual = 2 }),
            },
        };

        await JsonMessageCodec.WriteResponseAsync(stream, response);
        stream.Position = 0;

        var decoded = await JsonMessageCodec.ReadResponseAsync(stream);
        Assert.False(decoded.Ok);
        Assert.NotNull(decoded.Error);
        Assert.Equal(GraftErrorCodes.ProtocolVersionMismatch, decoded.Error.Code);
        Assert.Equal("expected v=1", decoded.Error.Message);
        Assert.True(decoded.Error.Details.HasValue);
        Assert.Equal(2, decoded.Error.Details.Value.GetProperty("actual").GetInt32());
    }

    /// <summary>
    /// ProtocolVersion.Current is fixed at 1 for v1 wire compatibility.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - None
    ///
    /// Steps:
    /// - Read ProtocolVersion.Current
    ///
    /// Expected:
    /// - Value equals 1
    /// </remarks>
    [Fact]
    public void ProtocolVersion_Current_IsOne()
    {
        Assert.Equal(1, ProtocolVersion.Current);
    }

    /// <summary>
    /// JsonMessageCodec.Options is frozen so callers cannot mutate shared serializer state.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Static <see cref="JsonMessageCodec.Options"/> instance
    ///
    /// Steps:
    /// - Check IsReadOnly and attempt to mutate WriteIndented
    ///
    /// Expected:
    /// - IsReadOnly is true and mutation throws <see cref="InvalidOperationException"/>
    /// </remarks>
    [Fact]
    public void Options_IsReadOnly_ThrowsOnMutation()
    {
        Assert.True(JsonMessageCodec.Options.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => JsonMessageCodec.Options.WriteIndented = true);
    }

    /// <summary>
    /// JsonMessageCodec.Options configures MaxDepth 256 so depth-100 trees round-trip cleanly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Static <see cref="JsonMessageCodec.Options"/> instance
    ///
    /// Steps:
    /// - Read MaxDepth on JsonMessageCodec.Options
    ///
    /// Expected:
    /// - MaxDepth equals 256
    /// </remarks>
    [Fact]
    public void Options_MaxDepth_Is256()
    {
        Assert.Equal(256, JsonMessageCodec.Options.MaxDepth);
    }

    /// <summary>
    /// A depth-100 TreeNode chain round-trips through JsonMessageCodec without hitting the default 64 JSON depth cap.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty MemoryStream
    /// - GetTreeResult containing a 101-node chain (depth 0 root to depth 100 leaf, over 200 JSON nesting levels)
    ///
    /// Steps:
    /// - Serialize GetTreeResult with JsonMessageCodec.Options into a ResponseMessage
    /// - WriteResponseAsync, seek to 0, ReadResponseAsync, and deserialize GetTreeResult
    ///
    /// Expected:
    /// - Round-trip succeeds without JsonException and preserves the leaf at depth 100
    /// </remarks>
    [Fact]
    public async Task Response_DeepTreeAtDepth100_RoundTripsOverMemoryStream()
    {
        await using var stream = new MemoryStream();
        var deepTree = BuildDeepTree(depth: 100);
        var response = new ResponseMessage
        {
            V = ProtocolVersion.Current,
            Id = "deep-1",
            Ok = true,
            Result = JsonSerializer.SerializeToElement(new GetTreeResult { Root = deepTree, Truncated = false }, JsonMessageCodec.Options),
        };

        await JsonMessageCodec.WriteResponseAsync(stream, response);
        stream.Position = 0;

        var decoded = await JsonMessageCodec.ReadResponseAsync(stream);
        Assert.True(decoded.Ok);
        Assert.True(decoded.Result.HasValue);

        var result = decoded.Result.Value.Deserialize<GetTreeResult>(JsonMessageCodec.Options);
        Assert.NotNull(result);

        var (leafDepth, leaf) = WalkToDeepestLeaf(result.Root);
        Assert.Equal(100, leafDepth);
        Assert.Equal("Depth100Leaf", leaf.AutomationId);
    }

    /// <summary>
    /// NullAsEmptyStringConverter is internal rather than part of the public protocol API.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Load Graft.Protocol assembly containing JsonMessageCodec
    ///
    /// Steps:
    /// - Look up Graft.Protocol.Messages.NullAsEmptyStringConverter by reflection
    ///
    /// Expected:
    /// - Type exists and is not public
    /// </remarks>
    [Fact]
    public void NullAsEmptyStringConverter_IsNotPublic()
    {
        var type = typeof(JsonMessageCodec).Assembly.GetType("Graft.Protocol.Messages.NullAsEmptyStringConverter", throwOnError: true);
        Assert.NotNull(type);
        Assert.False(type.IsPublic);
    }

    private static TreeNode BuildDeepTree(int depth)
    {
        var current = new TreeNode
        {
            ControlType = "Button",
            Name = $"Leaf {depth}",
            AutomationId = $"Depth{depth}Leaf",
            Bounds = new ElementBounds(),
            Children = [],
        };

        for (var level = depth - 1; level >= 0; level--)
        {
            current = new TreeNode
            {
                ControlType = level == 0 ? "Window" : "Border",
                Name = $"Level {level}",
                AutomationId = $"Level{level}",
                Bounds = new ElementBounds(),
                Children = [current],
            };
        }

        return current;
    }

    private static (int Depth, TreeNode Leaf) WalkToDeepestLeaf(TreeNode root)
    {
        var depth = 0;
        var current = root;
        while (current.Children.Count > 0)
        {
            current = current.Children[0];
            depth++;
        }

        return (depth, current);
    }
}
