using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class SelectorHealerTests
{
    /// <summary>
    /// Dropping a stale AutomationId heals via Name + Near when that subset is unique.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree: Window(Main) → Button(Click Me / SampleButton)
    /// - Failed selector has wrong AutomationId plus correct Name / ControlType / Near
    ///
    /// Steps:
    /// - TryGetAutoHeal
    ///
    /// Expected:
    /// - true; healed selector has no AutomationId and matches Name + Near (and ControlType)
    /// </remarks>
    [Fact]
    public void TryGetAutoHeal_StaleAutomationId_RelaxesToNameNear()
    {
        var root = SampleTree();
        var failed = new Selector
        {
            AutomationId = "GoneButton",
            Name = "Click Me",
            ControlType = "Button",
            NearAutomationId = "Main",
        };

        Assert.True(SelectorHealer.TryGetAutoHeal(root, failed, out var healed));
        Assert.True(string.IsNullOrWhiteSpace(healed.AutomationId));
        Assert.Equal("Click Me", healed.Name);
        Assert.Equal("Main", healed.NearAutomationId);
        var node = TreeSelector.Resolve(root, healed);
        Assert.Equal("SampleButton", node.AutomationId);
    }

    /// <summary>
    /// AutomationId-only miss yields stable-identity candidates but no unique auto-heal
    /// when multiple named controls exist.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample tree with Button and Status Text under Main
    ///
    /// Steps:
    /// - ProposeCandidates for ByAutomationId("Missing")
    /// - TryGetAutoHeal
    ///
    /// Expected:
    /// - Candidates non-empty; TryGetAutoHeal false (tied stable identities)
    /// </remarks>
    [Fact]
    public void ProposeCandidates_MissingAutomationId_ListsStableIdentities_WithoutAutoHeal()
    {
        var root = SampleTree();
        var failed = Selector.ByAutomationId("Missing");
        var candidates = SelectorHealer.ProposeCandidates(root, failed);
        Assert.NotEmpty(candidates);
        Assert.False(SelectorHealer.TryGetAutoHeal(root, failed, out _));
    }

    /// <summary>
    /// A single unrelated stable-identity candidate must not auto-heal an AutomationId-only miss (#81).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree with only one named actionable child under Main
    ///
    /// Steps:
    /// - ProposeCandidates / TryGetAutoHeal for ByAutomationId("Missing")
    ///
    /// Expected:
    /// - The button is still listed as a report candidate
    /// - TryGetAutoHeal returns false (no silent redirect to an unrelated element)
    /// </remarks>
    [Fact]
    public void TryGetAutoHeal_SingleStableIdentity_DoesNotRedirect()
    {
        var root = Node("Window", "Sample", "Main", [Node("Button", "Click Me", "SampleButton", [])]);
        var failed = Selector.ByAutomationId("Missing");

        Assert.Contains(SelectorHealer.ProposeCandidates(root, failed), c => c.Reason == SelectorHealer.ReasonStableIdentity);
        Assert.False(SelectorHealer.TryGetAutoHeal(root, failed, out _));
    }

    /// <summary>
    /// A composite selector whose remaining criteria match nothing does not fall back to stable identities.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree with a single uniquely identifiable button
    ///
    /// Steps:
    /// - TryGetAutoHeal for AutomationId "Missing" + Name "Save" (neither exists)
    ///
    /// Expected:
    /// - false
    /// </remarks>
    [Fact]
    public void TryGetAutoHeal_NoRelaxedMatch_DoesNotFallBackToStableIdentity()
    {
        var root = Node("Window", "Sample", "Main", [Node("Button", "Click Me", "SampleButton", [])]);
        var failed = new Selector { AutomationId = "Missing", Name = "Save" };

        Assert.False(SelectorHealer.TryGetAutoHeal(root, failed, out _));
    }

    /// <summary>
    /// Relaxed healing variants preserve Nth so healing targets the requested index.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Window(Main) contains two Buttons with AutomationId Item0 and Item1
    /// - Failed selector specifies stale AutomationId, ControlType Button, and Nth 1
    ///
    /// Steps:
    /// - Call SelectorHealer.TryGetAutoHeal
    ///
    /// Expected:
    /// - Returns true with a healed selector that drops AutomationId and keeps ControlType Button and Nth 1
    /// - Resolving the healed selector returns Item1
    /// </remarks>
    [Fact]
    public void TryGetAutoHeal_WithNth_PreservesNthOnRelaxedVariant()
    {
        var root = Node("Window", "Sample", "Main", [Node("Button", "First", "Item0", []), Node("Button", "Second", "Item1", [])]);
        var failed = new Selector
        {
            AutomationId = "StaleItem",
            ControlType = "Button",
            Nth = 1,
        };

        Assert.True(SelectorHealer.TryGetAutoHeal(root, failed, out var healed));
        Assert.Null(healed.AutomationId);
        Assert.Equal("Button", healed.ControlType);
        Assert.Equal(1, healed.Nth);
        Assert.Equal("Item1", TreeSelector.Resolve(root, healed).AutomationId);
    }

    /// <summary>
    /// Candidate deduplication uses structured tuple keys so pipe characters across populated fields do not collide.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Window(Main) contains two buttons whose populated Name and ControlType split a '|' identically: ("a|b", "c") and ("a", "b|c")
    ///
    /// Steps:
    /// - Call SelectorHealer.ProposeCandidates with a failing selector
    ///
    /// Expected:
    /// - Both distinct stable-identity candidates are returned without colliding on a '|' delimiter
    /// </remarks>
    [Fact]
    public void ProposeCandidates_WithPipeCharacters_DoesNotCollideOnDelimiter()
    {
        var root = Node("Window", "Sample", "Main", [Node("c", "a|b", "Btn1", []), Node("b|c", "a", "Btn2", [])]);
        var failed = new Selector { AutomationId = "Missing", Name = "Other" };

        var candidates = SelectorHealer.ProposeCandidates(root, failed);

        Assert.Contains(candidates, c => c.Selector.Name == "a|b" && c.Selector.ControlType == "c" && c.Selector.NearAutomationId == "Main");
        Assert.Contains(candidates, c => c.Selector.Name == "a" && c.Selector.ControlType == "b|c" && c.Selector.NearAutomationId == "Main");
    }

    private static TreeNode SampleTree() =>
        Node("Window", "Sample", "Main", [Node("Button", "Click Me", "SampleButton", []), Node("Text", "Idle", "StatusText", [])]);

    private static TreeNode Node(string controlType, string name, string automationId, TreeNode[] children) =>
        new()
        {
            RuntimeId = automationId.GetHashCode(StringComparison.Ordinal),
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Bounds = new ElementBounds
            {
                X = 0,
                Y = 0,
                Width = 10,
                Height = 10,
            },
            Enabled = true,
            Visible = true,
            Focused = false,
            Children = children,
        };
}
