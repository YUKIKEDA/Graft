using Graft.Protocol;
using Graft.Protocol.Messages;
using Graft.TestSupport;

namespace Graft.Core.Tests;

[Collection(SampleUiCollection.Name)]
[Trait("Category", "UI")]
public sealed class LaunchTests
{
    /// <summary>
    /// LaunchAsync starts SampleWpfApp and getTree finds AddRowButton.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SampleWpfApp.csproj is available under the repo
    /// - GraftTest configuration builds with GRAFT_TEST
    ///
    /// Steps:
    /// - Application.LaunchAsync with the sample csproj
    /// - Poll GetTreeAsync until AddRowButton appears
    /// - Dispose the session
    ///
    /// Expected:
    /// - AddRowButton exists with Automation Name "Add Row"
    /// - Dispose completes without throwing
    /// </remarks>
    [Fact]
    public async Task Launch_SampleWpfApp_GetTreeFindsAddRowButton()
    {
        var appPath = SampleWpfAppLocator.ResolveProjectPath();
        await using var session = await Application.LaunchAsync(new LaunchOptions { AppPath = appPath, Timeout = TimeSpan.FromSeconds(60) });

        var button = await WaitForAddRowButtonAsync(session.Connection);
        Assert.Equal("Add Row", button.Name);
        Assert.True(session.ProcessId > 0);
    }

    private static async Task<TreeNode> WaitForAddRowButtonAsync(AgentConnection connection)
    {
        GraftException? last = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                var tree = await connection.GetTreeAsync();
                var button = FindByAutomationId(tree.Root, "AddRowButton");
                if (button is not null)
                {
                    return button;
                }

                last = new GraftException(GraftErrorCodes.ElementNotFound, "Element 'AddRowButton' was not in the tree yet.");
            }
            catch (GraftException ex) when (ex.Code is GraftErrorCodes.ActionFailed or GraftErrorCodes.ElementNotFound)
            {
                last = ex;
            }

            await Task.Delay(100);
        }

        throw last ?? new GraftException(GraftErrorCodes.ElementNotFound, "Element 'AddRowButton' not found.");
    }

    private static TreeNode? FindByAutomationId(TreeNode node, string automationId)
    {
        if (string.Equals(node.AutomationId, automationId, StringComparison.Ordinal))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var found = FindByAutomationId(child, automationId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
