using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using Graft.TestSupport;

namespace Graft.Instrumentation.Tests;

public sealed class GetTreeDispatchTests : IDisposable
{
    private readonly string _pipeName = "graft-gtd-" + Guid.NewGuid().ToString("N");

    public GetTreeDispatchTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
        Agent.Reset();
    }

    public void Dispose()
    {
        Agent.Stop();
        Agent.Reset();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// getTree without a registered provider returns action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started; no tree provider is registered
    ///
    /// Steps:
    /// - Handshake then getTree
    ///
    /// Expected:
    /// - ok=false with action.failed
    /// </remarks>
    [Fact]
    public async Task GetTree_WithoutProvider_ReturnsActionFailed()
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, GetTreeRequest());
        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
    }

    /// <summary>
    /// getTree returns the fake provider payload after handshake.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IUiTreeProvider registered
    ///
    /// Steps:
    /// - Handshake then getTree
    ///
    /// Expected:
    /// - ok=true and root.automationId matches the fake tree
    /// </remarks>
    [Fact]
    public async Task GetTree_WithFakeProvider_ReturnsRoot()
    {
        Agent.Use(new AgentBackend { TreeProvider = new FakeTreeProvider() });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, GetTreeRequest());
        Assert.True(response.Ok, response.Error?.Message);
        Assert.True(response.Result.HasValue);

        var result = response.Result.Value.Deserialize<GetTreeResult>(JsonMessageCodec.Options);
        Assert.NotNull(result);
        Assert.Equal("SampleButton", result.Root.AutomationId);
        Assert.Equal("Click Me", result.Root.Name);
        Assert.False(result.Truncated);
    }

    /// <summary>
    /// getTree returns window.notFound when the tree provider reports a closed or missing target window.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - IUiTreeProvider throws ElementResolveException with WindowNotFound
    ///
    /// Steps:
    /// - Handshake then getTree
    ///
    /// Expected:
    /// - ok=false with error code window.notFound
    /// </remarks>
    [Fact]
    public async Task GetTree_WhenWindowNotFound_ReturnsWindowNotFound()
    {
        Agent.Use(new AgentBackend { TreeProvider = new ClosedWindowTreeProvider() });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var response = await PipeTestClient.SendAsync(client, GetTreeRequest());
        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.WindowNotFound, response.Error?.Code);
    }

    /// <summary>
    /// GetTreeOptions defaults and hard ceilings match the documented contract.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Default-constructed GetTreeOptions instance
    ///
    /// Steps:
    /// - Read GetTreeOptions constants and instance defaults
    ///
    /// Expected:
    /// - DefaultMaxDepth is 50, DefaultMaxNodes is 4000, MaxAllowedDepth is 100, MaxAllowedNodes is 50000
    /// - Instance MaxDepth and MaxNodes equal 50 and 4000
    /// </remarks>
    [Fact]
    public void GetTreeOptions_DefaultsAndHardCeilings_MatchContract()
    {
        var defaults = new GetTreeOptions();

        Assert.Equal(50, GetTreeOptions.DefaultMaxDepth);
        Assert.Equal(4000, GetTreeOptions.DefaultMaxNodes);
        Assert.Equal(100, GetTreeOptions.MaxAllowedDepth);
        Assert.Equal(50_000, GetTreeOptions.MaxAllowedNodes);
        Assert.Equal(50, defaults.MaxDepth);
        Assert.Equal(4000, defaults.MaxNodes);
    }

    /// <summary>
    /// ReadGetTreeOptions applies the 50-depth and 4000-node defaults when params are omitted.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Omitted (null) params JsonElement
    ///
    /// Steps:
    /// - Call RequestParamsReader.ReadGetTreeOptions with null
    ///
    /// Expected:
    /// - MaxDepth equals 50 and MaxNodes equals 4000
    /// </remarks>
    [Fact]
    public void ReadGetTreeOptions_WhenParamsOmitted_UsesDefaults()
    {
        var options = Graft.Instrumentation.Pipe.RequestParamsReader.ReadGetTreeOptions(null);

        Assert.Equal(50, options.MaxDepth);
        Assert.Equal(4000, options.MaxNodes);
    }

    /// <summary>
    /// getTree dispatches default 50/4000 limits and round-trips a depth-100 tree over the named pipe.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording IUiTreeProvider returning a chain whose depth matches options.MaxDepth
    /// - Agent started on a test pipe
    ///
    /// Steps:
    /// - Send getTree with omitted params
    /// - Send getTree with depth=100 and maxNodes=4000
    ///
    /// Expected:
    /// - Omitted-params request receives MaxDepth=50, MaxNodes=4000 and returns the depth-50 leaf
    /// - Explicit depth=100 request receives MaxDepth=100, MaxNodes=4000 and round-trips the depth-100 leaf
    /// </remarks>
    [Fact]
    public async Task GetTree_DefaultsAndDepth100_RoundTripOverPipe()
    {
        var provider = new DeepTreeProvider();
        Agent.Use(new AgentBackend { TreeProvider = provider });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var defaultResponse = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "default-tree",
                Method = ProtocolMethods.GetTree,
            }
        );
        Assert.True(defaultResponse.Ok, defaultResponse.Error?.Message);
        Assert.NotNull(provider.LastOptions);
        Assert.Equal(50, provider.LastOptions.MaxDepth);
        Assert.Equal(4000, provider.LastOptions.MaxNodes);
        var defaultResult = defaultResponse.Result!.Value.Deserialize<GetTreeResult>(JsonMessageCodec.Options);
        Assert.NotNull(defaultResult);
        Assert.Equal((50, "Depth50Leaf"), WalkToDeepestLeaf(defaultResult.Root));

        var deepResponse = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = "deep-tree",
                Method = ProtocolMethods.GetTree,
                Params = JsonSerializer.SerializeToElement(new { depth = 100, maxNodes = 4000 }),
            }
        );
        Assert.True(deepResponse.Ok, deepResponse.Error?.Message);
        Assert.Equal(100, provider.LastOptions.MaxDepth);
        Assert.Equal(4000, provider.LastOptions.MaxNodes);
        var deepResult = deepResponse.Result!.Value.Deserialize<GetTreeResult>(JsonMessageCodec.Options);
        Assert.NotNull(deepResult);
        Assert.Equal((100, "Depth100Leaf"), WalkToDeepestLeaf(deepResult.Root));
    }

    /// <summary>
    /// ReadGetTreeOptions clamps oversized depth and maxNodes values to hard ceilings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Client supplies depth=9999 and maxNodes=999999
    ///
    /// Steps:
    /// - Call RequestParamsReader.ReadGetTreeOptions with the oversized payload
    ///
    /// Expected:
    /// - MaxDepth equals GetTreeOptions.MaxAllowedDepth
    /// - MaxNodes equals GetTreeOptions.MaxAllowedNodes
    /// </remarks>
    [Fact]
    public void ReadGetTreeOptions_ClampsDepthAndMaxNodesToHardCeilings()
    {
        var element = JsonSerializer.SerializeToElement(new { depth = 9999, maxNodes = 999_999 });

        var options = Graft.Instrumentation.Pipe.RequestParamsReader.ReadGetTreeOptions(element);

        Assert.Equal(GetTreeOptions.MaxAllowedDepth, options.MaxDepth);
        Assert.Equal(GetTreeOptions.MaxAllowedNodes, options.MaxNodes);
    }

    private static RequestMessage GetTreeRequest() =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.GetTree,
            Params = JsonSerializer.SerializeToElement(new { depth = 50, maxNodes = 4000 }),
        };

    private static (int Depth, string AutomationId) WalkToDeepestLeaf(TreeNode root)
    {
        var depth = 0;
        var current = root;
        while (current.Children.Count > 0)
        {
            current = current.Children[0];
            depth++;
        }

        return (depth, current.AutomationId);
    }

    private sealed class DeepTreeProvider : IUiTreeProvider
    {
        public GetTreeOptions? LastOptions { get; private set; }

        public GetTreeResult GetTree(GetTreeOptions options)
        {
            LastOptions = options;
            var current = new TreeNode
            {
                ControlType = "Button",
                Name = $"Leaf {options.MaxDepth}",
                AutomationId = $"Depth{options.MaxDepth}Leaf",
                Bounds = new ElementBounds(),
                Children = [],
            };

            for (var level = options.MaxDepth - 1; level >= 0; level--)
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

            return new GetTreeResult { Root = current, Truncated = false };
        }
    }

    private sealed class ClosedWindowTreeProvider : IUiTreeProvider
    {
        public GetTreeResult GetTree(GetTreeOptions options) =>
            throw new ElementResolveException(GraftErrorCodes.WindowNotFound, "Target window id 2 was closed.");
    }
}
