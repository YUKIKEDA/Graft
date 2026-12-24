using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class SelectorTests
{
    /// <summary>
    /// ByAutomationId resolves a unique matching node.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Synthetic tree with SampleButton
    ///
    /// Steps:
    /// - TreeSelector.Resolve with Selector.ByAutomationId("SampleButton")
    ///
    /// Expected:
    /// - Returned node AutomationId is SampleButton and Name is Click Me
    /// </remarks>
    [Fact]
    public void Resolve_ByAutomationId_ReturnsUniqueMatch()
    {
        var root = SampleTree();
        var node = TreeSelector.Resolve(root, Selector.ByAutomationId("SampleButton"));
        Assert.Equal("SampleButton", node.AutomationId);
        Assert.Equal("Click Me", node.Name);
    }

    /// <summary>
    /// Name-only selector reaches threshold and resolves (Phase 27 F02).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Synthetic tree with a named button
    ///
    /// Steps:
    /// - Resolve with Name = "Click Me" only
    ///
    /// Expected:
    /// - SampleButton
    /// </remarks>
    [Fact]
    public void Resolve_NameOnly_ReturnsMatch()
    {
        var root = SampleTree();
        var node = TreeSelector.Resolve(root, Selector.ByName("Click Me"));
        Assert.Equal("SampleButton", node.AutomationId);
    }

    /// <summary>
    /// ControlType-only selector resolves when unique.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree with a single Button
    ///
    /// Steps:
    /// - Resolve ByControlType("Button")
    ///
    /// Expected:
    /// - SampleButton
    /// </remarks>
    [Fact]
    public void Resolve_ControlTypeOnly_ReturnsMatch()
    {
        var root = SampleTree();
        var node = TreeSelector.Resolve(root, Selector.ByControlType("Button"));
        Assert.Equal("SampleButton", node.AutomationId);
    }

    /// <summary>
    /// Name + near-path still resolves.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree: Window(Main) → Button(Click Me)
    ///
    /// Steps:
    /// - Resolve with Name and NearAutomationId=Main
    ///
    /// Expected:
    /// - Matched button
    /// </remarks>
    [Fact]
    public void Resolve_NamePlusNearPath_ReturnsMatch()
    {
        var root = SampleTree();
        var node = TreeSelector.Resolve(root, new Selector { Name = "Click Me", NearAutomationId = "Main" });
        Assert.Equal("SampleButton", node.AutomationId);
    }

    /// <summary>
    /// Two nodes with the same best score throw element.ambiguous.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Two buttons share AutomationId Dup
    ///
    /// Steps:
    /// - Resolve ByAutomationId("Dup")
    ///
    /// Expected:
    /// - GraftException with element.ambiguous
    /// </remarks>
    [Fact]
    public void Resolve_TiedBestScore_ThrowsElementAmbiguous()
    {
        var root = Node("Window", "Root", "Root", [Node("Button", "A", "Dup", []), Node("Button", "B", "Dup", [])]);

        var ex = Assert.Throws<GraftException>(() => TreeSelector.Resolve(root, Selector.ByAutomationId("Dup")));
        Assert.Equal(GraftErrorCodes.ElementAmbiguous, ex.Code);
    }

    /// <summary>
    /// Missing automation id yields element.notFound.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample tree without MissingId
    ///
    /// Steps:
    /// - Resolve ByAutomationId("MissingId")
    ///
    /// Expected:
    /// - GraftException with element.notFound
    /// </remarks>
    [Fact]
    public void Resolve_MissingAutomationId_ThrowsElementNotFound()
    {
        var ex = Assert.Throws<GraftException>(() => TreeSelector.Resolve(SampleTree(), Selector.ByAutomationId("MissingId")));
        Assert.Equal(GraftErrorCodes.ElementNotFound, ex.Code);
    }

    /// <summary>
    /// A specified AutomationId that does not match hard-fails even when Name/Near match.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample tree with Click Me under Main
    ///
    /// Steps:
    /// - Resolve with wrong AutomationId plus correct Name and NearAutomationId
    ///
    /// Expected:
    /// - element.notFound (Phase 4: AutomationId is hard when present)
    /// </remarks>
    [Fact]
    public void Resolve_WrongAutomationId_WithMatchingNameNear_ThrowsElementNotFound()
    {
        var ex = Assert.Throws<GraftException>(() =>
            TreeSelector.Resolve(
                SampleTree(),
                new Selector
                {
                    AutomationId = "Gone",
                    Name = "Click Me",
                    NearAutomationId = "Main",
                }
            )
        );
        Assert.Equal(GraftErrorCodes.ElementNotFound, ex.Code);
    }

    /// <summary>
    /// Empty selector is selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty Selector instance
    ///
    /// Steps:
    /// - TreeSelector.Resolve
    ///
    /// Expected:
    /// - GraftException with selector.invalid
    /// </remarks>
    [Fact]
    public void Resolve_EmptySelector_ThrowsSelectorInvalid()
    {
        var ex = Assert.Throws<GraftException>(() => TreeSelector.Resolve(SampleTree(), new Selector()));
        Assert.Equal(GraftErrorCodes.SelectorInvalid, ex.Code);
    }

    /// <summary>
    /// Nth-only selector is rejected as selector.invalid to match SelectorQuery.HasCriterion.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Selector with only Nth set and no match fields
    ///
    /// Steps:
    /// - Check Selector.HasAnyCriterion and call TreeSelector.Resolve
    ///
    /// Expected:
    /// - HasAnyCriterion is false and Resolve throws GraftException with selector.invalid
    /// </remarks>
    [Fact]
    public void Resolve_NthOnlySelector_ThrowsSelectorInvalid()
    {
        var selector = new Selector { Nth = 0 };

        Assert.False(selector.HasAnyCriterion());
        var ex = Assert.Throws<GraftException>(() => TreeSelector.Resolve(SampleTree(), selector));
        Assert.Equal(GraftErrorCodes.SelectorInvalid, ex.Code);
    }

    /// <summary>
    /// Score helper adds automationId / name / controlType / near weights.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Button node under ancestor Main
    ///
    /// Steps:
    /// - TreeSelector.Score with all criteria matching
    ///
    /// Expected:
    /// - Score equals sum of AutomationId + Name + ControlType + NearPath weights
    /// </remarks>
    [Fact]
    public void Score_AllCriteriaMatch_SumsWeights()
    {
        var button = Node("Button", "Click Me", "SampleButton", []);
        var score = TreeSelector.Score(
            button,
            new Selector
            {
                AutomationId = "SampleButton",
                Name = "Click Me",
                ControlType = "Button",
                NearAutomationId = "Main",
            },
            ancestorAutomationIds: ["Main"]
        );
        Assert.Equal(
            Graft.Core.Selectors.SelectorWeights.AutomationId
                + Graft.Core.Selectors.SelectorWeights.Name
                + Graft.Core.Selectors.SelectorWeights.ControlType
                + Graft.Core.Selectors.SelectorWeights.NearPath,
            score
        );
    }

    /// <summary>
    /// ResolveSibling keeps other siblings when RuntimeId is 0 for all nodes.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Parent Window contains three Button siblings whose RuntimeId is 0
    ///
    /// Steps:
    /// - Call TreeSelector.ResolveSibling from the first Button targeting Name "Second"
    ///
    /// Expected:
    /// - Returns the sibling named "Second" instead of dropping all RuntimeId 0 siblings
    /// </remarks>
    [Fact]
    public void ResolveSibling_ZeroRuntimeIds_DoesNotDropOtherSiblings()
    {
        var first = ZeroIdNode("Button", "First", string.Empty);
        var second = ZeroIdNode("Button", "Second", string.Empty);
        var third = ZeroIdNode("Button", "Third", string.Empty);
        var root = ZeroIdNode("Window", "Root", "Main", first, second, third);

        var matched = TreeSelector.ResolveSibling(root, first, Selector.ByName("Second"));

        Assert.Same(second, matched);
    }

    /// <summary>
    /// HasText narrows matching nodes using ordinal substring match across own or descendant Name and Value.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ListBox with three ListBoxItem rows containing descendant TextBlock names and one Value string
    ///
    /// Steps:
    /// - Resolve with ControlType ListBoxItem and HasText "Eggs"
    /// - Resolve with ControlType ListBoxItem and HasText "val-42"
    ///
    /// Expected:
    /// - Each selector resolves the unique matching row
    /// </remarks>
    [Fact]
    public void Resolve_HasText_MatchesDescendantNameOrValue()
    {
        var row1 = Node("ListBoxItem", string.Empty, "Row1", [Node("TextBlock", "Buy Milk", string.Empty, [])]);
        var row2 = Node("ListBoxItem", string.Empty, "Row2", [Node("TextBlock", "Buy Eggs", string.Empty, [])]);
        var row3 = NodeWithValue(
            "ListBoxItem",
            string.Empty,
            "Row3",
            value: null,
            [NodeWithValue("TextBox", string.Empty, "Note", value: "val-42", [])]
        );
        var root = Node("Window", "Main", "Main", [Node("ListBox", string.Empty, "List", [row1, row2, row3])]);

        Assert.Same(row2, TreeSelector.Resolve(root, new Selector { ControlType = "ListBoxItem", HasText = "Eggs" }));
        Assert.Same(row3, TreeSelector.Resolve(root, new Selector { ControlType = "ListBoxItem", HasText = "val-42" }));
    }

    /// <summary>
    /// Has matches only elements with a strict descendant matching the sub-selector and ignores self-matches.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree with a Panel containing a Button named "Delete" and an empty Panel, plus a standalone Button
    ///
    /// Steps:
    /// - Resolve Panel with Has = ByName("Delete")
    /// - ResolveAll Button with Has = ByControlType("Button")
    ///
    /// Expected:
    /// - Panel resolves to the panel containing the Delete button
    /// - Button with Has Button returns empty (no self-match)
    /// </remarks>
    [Fact]
    public void Resolve_Has_RequiresStrictDescendantAndExcludesSelf()
    {
        var withDelete = Node("Panel", string.Empty, "RowWithDelete", [Node("Button", "Delete", "Del", [])]);
        var emptyPanel = Node("Panel", string.Empty, "EmptyRow", []);
        var root = Node("Window", "Main", "Main", [withDelete, emptyPanel]);

        var matched = TreeSelector.Resolve(root, Selector.ByControlType("Panel").Filter(has: Selector.ByName("Delete")));
        Assert.Same(withDelete, matched);

        var selfMatches = TreeSelector.ResolveAll(root, Selector.ByControlType("Button").Filter(has: Selector.ByControlType("Button")));
        Assert.Empty(selfMatches);
    }

    /// <summary>
    /// Has and HasText filtering applies before Nth and before best-score tie selection.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - PanelA (with NearAutomationId match) has a ListBoxItem without "Target"
    /// - PanelB has two ListBoxItems containing "Target"
    ///
    /// Steps:
    /// - Resolve ListBoxItem with NearAutomationId "PanelA", HasText "Target", and Nth 1
    ///
    /// Expected:
    /// - Returns the second ListBoxItem containing "Target" even though PanelA scored higher without the filter
    /// </remarks>
    [Fact]
    public void Resolve_HasText_AppliesBeforeScoringTiesAndNth()
    {
        var nonMatchingHighScore = Node("ListBoxItem", string.Empty, "Item0", [Node("TextBlock", "Other", string.Empty, [])]);
        var firstTarget = Node("ListBoxItem", string.Empty, "Item1", [Node("TextBlock", "Target 1", string.Empty, [])]);
        var secondTarget = Node("ListBoxItem", string.Empty, "Item2", [Node("TextBlock", "Target 2", string.Empty, [])]);
        var root = Node(
            "Window",
            "Main",
            "Main",
            [Node("Panel", string.Empty, "PanelA", [nonMatchingHighScore]), Node("Panel", string.Empty, "PanelB", [firstTarget, secondTarget])]
        );

        var selector = new Selector
        {
            ControlType = "ListBoxItem",
            NearAutomationId = "PanelA",
            HasText = "Target",
            Nth = 1,
        };

        var matched = TreeSelector.Resolve(root, selector);
        Assert.Same(secondTarget, matched);
    }

    /// <summary>
    /// Invalid nested Has selector or blank HasText throws selector.invalid even when no parent matches.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sample tree without ListBoxItem nodes
    ///
    /// Steps:
    /// - Call TreeSelector.ResolveAll with empty Has selector and whitespace HasText
    ///
    /// Expected:
    /// - Both throw GraftException with code selector.invalid
    /// </remarks>
    [Fact]
    public void ResolveAll_InvalidHasOrHasText_ThrowsSelectorInvalid()
    {
        var emptyHas = Assert.Throws<GraftException>(() =>
            TreeSelector.ResolveAll(SampleTree(), new Selector { ControlType = "ListBoxItem", Has = new Selector() })
        );
        Assert.Equal(GraftErrorCodes.SelectorInvalid, emptyHas.Code);

        var blankHasText = Assert.Throws<GraftException>(() =>
            TreeSelector.ResolveAll(SampleTree(), new Selector { ControlType = "ListBoxItem", HasText = "   " })
        );
        Assert.Equal(GraftErrorCodes.SelectorInvalid, blankHasText.Code);
    }

    /// <summary>
    /// SelectorHealer does not auto-heal filtered selectors so relational constraints are never dropped.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree has a single Button named "Save" with AutomationId "SaveBtn"
    ///
    /// Steps:
    /// - Call SelectorHealer.TryGetAutoHeal with Name "Save", wrong ControlType "TextBlock", and HasText "Save"
    ///
    /// Expected:
    /// - Returns false instead of relaxing away HasText
    /// </remarks>
    [Fact]
    public void TryGetAutoHeal_FilteredSelector_ReturnsFalse()
    {
        var root = Node("Window", "Main", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        var failed = new Selector
        {
            Name = "Save",
            ControlType = "TextBlock",
            HasText = "Save",
        };

        Assert.False(SelectorHealer.TryGetAutoHeal(root, failed, out _));
    }

    /// <summary>
    /// Selector.Child narrows to direct children only, while Selector.Descendant searches strict descendants through intermediate template wrappers.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Tree containing two ListBoxItems with Border -> ContentPresenter -> Grid -> Button ("Delete") templates and distinct TextBlocks ("Milk", "Eggs")
    ///
    /// Steps:
    /// - Resolve with Descendant targeting Button named "Delete" under ListBoxItem with HasText "Eggs"
    /// - ResolveAll with Child targeting Button named "Delete" directly under ListBoxItem (where Border sits in between)
    /// - ResolveAll with Child targeting Border then Descendant targeting Button named "Delete"
    /// - Verify strict descendant excludes self (Border with Descendant Border returns only nested Border)
    ///
    /// Expected:
    /// - Descendant finds the Delete button inside Row2's nested template
    /// - Direct Child finds nothing because Border sits between ListBoxItem and Button
    /// - Chained Child -> Descendant finds Row2's Delete button
    /// - Border with Descendant Border returns only the inner Border, not the outer Border
    /// </remarks>
    [Fact]
    public void Resolve_ChildAndDescendant_DistinguishDirectChildFromStrictDescendant()
    {
        var delete1 = Node("Button", "Delete", "Del1", []);
        var delete2 = Node("Button", "Delete", "Del2", []);
        var innerBorder = Node("Border", string.Empty, "InnerBorder", [delete2]);
        var row1 = Node(
            "ListBoxItem",
            string.Empty,
            "Row1",
            [Node("Border", string.Empty, "Wrap1", [Node("TextBlock", "Milk", string.Empty, []), delete1])]
        );
        var row2 = Node(
            "ListBoxItem",
            string.Empty,
            "Row2",
            [Node("Border", string.Empty, "Wrap2", [Node("TextBlock", "Eggs", string.Empty, []), innerBorder])]
        );
        var root = Node("Window", "Main", "Main", [Node("ListBox", string.Empty, "List", [row1, row2])]);

        var viaDescendant = TreeSelector.Resolve(
            root,
            new Selector
            {
                ControlType = "ListBoxItem",
                HasText = "Eggs",
                Descendant = new Selector { ControlType = "Button", Name = "Delete" },
            }
        );
        Assert.Same(delete2, viaDescendant);

        var directChildMiss = TreeSelector.ResolveAll(
            root,
            new Selector
            {
                ControlType = "ListBoxItem",
                HasText = "Eggs",
                Child = new Selector { ControlType = "Button", Name = "Delete" },
            }
        );
        Assert.Empty(directChildMiss);

        var chainedChildDescendant = TreeSelector.Resolve(
            root,
            new Selector
            {
                ControlType = "ListBoxItem",
                HasText = "Eggs",
                Child = new Selector
                {
                    ControlType = "Border",
                    Descendant = new Selector { ControlType = "Button", Name = "Delete" },
                },
            }
        );
        Assert.Same(delete2, chainedChildDescendant);

        var strictBorderDescendant = TreeSelector.ResolveAll(
            root,
            new Selector
            {
                ControlType = "Border",
                Descendant = new Selector { ControlType = "Border" },
            }
        );
        Assert.Same(innerBorder, Assert.Single(strictBorderDescendant));
    }

    /// <summary>
    /// Descendant narrowing deduplicates matches in tree order when outer selectors match nested ancestors and supports Child/Descendant inside Has.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Outer Panel contains an inner Panel which contains a Button ("Save")
    /// - Second sibling Panel contains a Border with a Badge ("Urgent")
    ///
    /// Steps:
    /// - ResolveAll Panel with Descendant Button ("Save")
    /// - Resolve Panel with Has = { ControlType = "Border", Child = { Name = "Urgent" } }
    ///
    /// Expected:
    /// - Save button appears once in tree order (not duplicated across outer and inner Panel matches)
    /// - Has with nested Child resolves the unique Panel containing Border -> Urgent
    /// </remarks>
    [Fact]
    public void Resolve_NestedDescendantDeduplicationAndHasWithChild_WorkInTreeOrder()
    {
        var save = Node("Button", "Save", "SaveBtn", []);
        var innerPanel = Node("Panel", string.Empty, "InnerPanel", [save]);
        var outerPanel = Node("Panel", string.Empty, "OuterPanel", [innerPanel]);
        var urgentPanel = Node(
            "Panel",
            string.Empty,
            "UrgentPanel",
            [Node("Border", string.Empty, "UrgentBorder", [Node("TextBlock", "Urgent", "UrgentBadge", [])])]
        );
        var root = Node("Window", "Main", "Main", [outerPanel, urgentPanel]);

        var deduped = TreeSelector.ResolveAll(root, new Selector { ControlType = "Panel", Descendant = Selector.ByName("Save") });
        Assert.Same(save, Assert.Single(deduped));

        var viaHasChild = TreeSelector.Resolve(
            root,
            new Selector
            {
                ControlType = "Panel",
                Has = new Selector { ControlType = "Border", Child = Selector.ByName("Urgent") },
            }
        );
        Assert.Same(urgentPanel, viaHasChild);
    }

    /// <summary>
    /// TreeSelector rejects setting both Child and Descendant on the same Selector and enforces Selector.MaxNestingDepth (8).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Selector with both Child and Descendant set
    /// - Selector nested to depth 8 (allowed) and depth 9 (rejected) across Has, Child, and Descendant
    /// - Selector with Child or Descendant passed to SelectorHealer.TryGetAutoHeal
    ///
    /// Steps:
    /// - Call TreeSelector.ResolveAll for each case
    /// - Call SelectorHealer.TryGetAutoHeal with Child and Descendant selectors
    ///
    /// Expected:
    /// - Child + Descendant throws selector.invalid
    /// - Depth 8 succeeds without throwing selector.invalid; depth 9 throws selector.invalid
    /// - SelectorHealer.TryGetAutoHeal returns false for both Child and Descendant
    /// </remarks>
    [Fact]
    public void Validate_ChildXorDescendantAndMaxNestingDepth_Enforced()
    {
        var both = new Selector
        {
            ControlType = "Panel",
            Child = Selector.ByControlType("Border"),
            Descendant = Selector.ByControlType("Button"),
        };
        var bothEx = Assert.Throws<GraftException>(() => TreeSelector.ResolveAll(SampleTree(), both));
        Assert.Equal(GraftErrorCodes.SelectorInvalid, bothEx.Code);

        static Selector NestDepth(int depth)
        {
            var current = Selector.ByControlType("Button");
            for (var i = depth - 1; i >= 0; i--)
            {
                current = (i % 3) switch
                {
                    0 => new Selector { ControlType = "Panel", Descendant = current },
                    1 => new Selector { ControlType = "Panel", Child = current },
                    _ => new Selector { ControlType = "Panel", Has = current },
                };
            }

            return current;
        }

        Assert.Equal(8, Selector.MaxNestingDepth);
        var depth8Matches = TreeSelector.ResolveAll(SampleTree(), NestDepth(Selector.MaxNestingDepth));
        Assert.Empty(depth8Matches);

        var depth9Ex = Assert.Throws<GraftException>(() => TreeSelector.ResolveAll(SampleTree(), NestDepth(Selector.MaxNestingDepth + 1)));
        Assert.Equal(GraftErrorCodes.SelectorInvalid, depth9Ex.Code);

        var root = Node("Window", "Main", "Main", [Node("Button", "Save", "SaveBtn", [])]);
        Assert.False(
            SelectorHealer.TryGetAutoHeal(
                root,
                new Selector
                {
                    Name = "Save",
                    ControlType = "TextBlock",
                    Child = Selector.ByName("X"),
                },
                out _
            )
        );
        Assert.False(
            SelectorHealer.TryGetAutoHeal(
                root,
                new Selector
                {
                    Name = "Save",
                    ControlType = "TextBlock",
                    Descendant = Selector.ByName("X"),
                },
                out _
            )
        );
    }

    private static TreeNode SampleTree() =>
        Node("Window", "Sample", "Main", [Node("Button", "Click Me", "SampleButton", []), Node("Text", "Idle", "StatusText", [])]);

    private static TreeNode NodeWithValue(string controlType, string name, string automationId, string? value, TreeNode[] children) =>
        new()
        {
            RuntimeId = automationId.GetHashCode(StringComparison.Ordinal),
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Value = value,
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

    private static TreeNode ZeroIdNode(string controlType, string name, string automationId, params TreeNode[] children) =>
        new()
        {
            RuntimeId = 0,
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
