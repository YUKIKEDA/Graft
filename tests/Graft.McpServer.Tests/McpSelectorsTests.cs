using System.Text.Json;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Selectors;
using Graft.McpServer.Tools;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests for <see cref="McpSelectors"/> summary and payload helpers.
/// </summary>
public sealed class McpSelectorsTests
{
    /// <summary>
    /// ApplyTarget retains automationId and adds a target object for shorthand selectors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Selector resolved from automationId shorthand "SaveButton"
    ///
    /// Steps:
    /// - Call McpSelectors.ApplyTarget on an empty JsonObject
    ///
    /// Expected:
    /// - payload["automationId"] equals "SaveButton"
    /// - payload["target"]["automationId"] equals "SaveButton"
    /// </remarks>
    [Fact]
    public void ApplyTarget_AutomationIdShorthand_RetainsIdAndAddsTarget()
    {
        var selector = McpSelectors.Require("SaveButton", null);
        var payload = McpSelectors.ApplyTarget(new JsonObject(), selector);

        Assert.Equal("SaveButton", payload["automationId"]?.GetValue<string>());
        var target = Assert.IsType<JsonObject>(payload["target"]);
        Assert.Equal("SaveButton", target["automationId"]?.GetValue<string>());
        Assert.Single(target);
    }

    /// <summary>
    /// ApplyTarget omits automationId when a nested target selector has no automationId.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Nested Selector with name, controlType, nearAutomationId, and nth, without automationId
    ///
    /// Steps:
    /// - Call McpSelectors.ApplyTarget on an empty JsonObject
    ///
    /// Expected:
    /// - payload does not contain an automationId key (no null automationId)
    /// - payload["target"] contains name, controlType, nearAutomationId, and nth
    /// </remarks>
    [Fact]
    public void ApplyTarget_NestedSelectorWithoutId_OmitsNullIdAndIncludesSummary()
    {
        var selector = McpSelectors.Require(
            null,
            new Selector
            {
                Name = "Save",
                ControlType = "Button",
                NearAutomationId = "Toolbar",
                Nth = 1,
            }
        );

        var payload = McpSelectors.ApplyTarget(new JsonObject(), selector);

        Assert.False(payload.ContainsKey("automationId"));
        var target = Assert.IsType<JsonObject>(payload["target"]);
        Assert.False(target.ContainsKey("automationId"));
        Assert.Equal("Save", target["name"]?.GetValue<string>());
        Assert.Equal("Button", target["controlType"]?.GetValue<string>());
        Assert.Equal("Toolbar", target["nearAutomationId"]?.GetValue<string>());
        Assert.Equal(1, target["nth"]?.GetValue<int>());
    }

    /// <summary>
    /// ApplyTarget supports custom property names for drag destinations and list selectors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - One selector with automationId and one selector with only name
    ///
    /// Steps:
    /// - Call ApplyTarget with ("toAutomationId", "to") for the named selector
    /// - Call ApplyTarget with ("listAutomationId", "target") for the automationId selector
    ///
    /// Expected:
    /// - Named selector omits toAutomationId and writes to.name
    /// - AutomationId selector writes both listAutomationId and target.automationId
    /// </remarks>
    [Fact]
    public void ApplyTarget_CustomPropertyNames_ApplyConditionally()
    {
        var destination = new Selector { Name = "DropZone" };
        var dragPayload = McpSelectors.ApplyTarget(new JsonObject(), destination, "toAutomationId", "to");
        Assert.False(dragPayload.ContainsKey("toAutomationId"));
        Assert.Equal("DropZone", dragPayload["to"]?["name"]?.GetValue<string>());

        var list = new Selector { AutomationId = "ItemsList" };
        var scrollPayload = McpSelectors.ApplyTarget(new JsonObject { ["automationId"] = "Row3" }, list, "listAutomationId");
        Assert.Equal("Row3", scrollPayload["automationId"]?.GetValue<string>());
        Assert.Equal("ItemsList", scrollPayload["listAutomationId"]?.GetValue<string>());
        Assert.Equal("ItemsList", scrollPayload["target"]?["automationId"]?.GetValue<string>());
    }

    /// <summary>
    /// Selector serialization includes Has, HasText, Child, and Descendant per Q171 while wire SelectorQuery stays flat.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Selector with Name, Has, HasText, and Descendant populated
    /// - Equivalent wire SelectorQuery constructed with the flat fields
    ///
    /// Steps:
    /// - Serialize Selector and SelectorQuery with System.Text.Json.JsonSerializer
    ///
    /// Expected:
    /// - Selector JSON includes Name, Has, HasText, and Descendant
    /// - Wire SelectorQuery JSON stays flat without Has, HasText, Child, or Descendant
    /// </remarks>
    [Fact]
    public void Selector_JsonSerialization_IncludesCoreFiltersWhileWireQueryStaysFlat()
    {
        var selector = new Selector
        {
            Name = "Row",
            Has = Selector.ByName("Delete"),
            HasText = "Milk",
            Descendant = Selector.ByControlType("Button"),
        };
        using var selectorDoc = JsonDocument.Parse(JsonSerializer.Serialize(selector));

        Assert.Equal("Row", selectorDoc.RootElement.GetProperty("Name").GetString());
        Assert.Equal("Delete", selectorDoc.RootElement.GetProperty("Has").GetProperty("Name").GetString());
        Assert.Equal("Milk", selectorDoc.RootElement.GetProperty("HasText").GetString());
        Assert.Equal("Button", selectorDoc.RootElement.GetProperty("Descendant").GetProperty("ControlType").GetString());

        var wireQuery = new Graft.Protocol.SelectorQuery { Name = "Row", ControlType = "ListBoxItem" };
        using var wireDoc = JsonDocument.Parse(JsonSerializer.Serialize(wireQuery, Graft.Protocol.Framing.JsonMessageCodec.Options));
        Assert.Equal("Row", wireDoc.RootElement.GetProperty("Name").GetString());
        Assert.False(wireDoc.RootElement.TryGetProperty("Has", out _));
        Assert.False(wireDoc.RootElement.TryGetProperty("HasText", out _));
        Assert.False(wireDoc.RootElement.TryGetProperty("Child", out _));
        Assert.False(wireDoc.RootElement.TryGetProperty("Descendant", out _));
    }

    /// <summary>
    /// McpSelectors.Require validates recursive has, hasText, child, descendant, mutual exclusion, and max depth, and ToSummary emits them.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid nested selector with has, hasText, and descendant, plus depth-8 selector
    /// - Invalid selectors with child+descendant, depth 9, blank hasText, and nested empty selector
    /// - Filtered selectors passed to RequireWire
    ///
    /// Steps:
    /// - Call McpSelectors.Require and ToSummary on valid selectors
    /// - Call McpSelectors.Require on invalid selectors and McpSelectors.RequireWire on filtered selectors
    ///
    /// Expected:
    /// - Valid selectors pass and ToSummary includes has, hasText, and descendant
    /// - Invalid selectors and filtered RequireWire selectors throw GraftException with selector.invalid
    /// </remarks>
    [Fact]
    public void RequireAndToSummary_RecursiveSelectorsAndWireGuard_EnforceContract()
    {
        var nested = new Selector
        {
            ControlType = "ListBoxItem",
            HasText = "Eggs",
            Has = Selector.ByName("Badge"),
            Descendant = new Selector { ControlType = "Button", Name = "Delete" },
        };

        var resolved = McpSelectors.Require(null, nested);
        var summary = McpSelectors.ToSummary(resolved);
        Assert.Equal("ListBoxItem", summary["controlType"]?.GetValue<string>());
        Assert.Equal("Eggs", summary["hasText"]?.GetValue<string>());
        Assert.Equal("Badge", summary["has"]?["name"]?.GetValue<string>());
        Assert.Equal("Delete", summary["descendant"]?["name"]?.GetValue<string>());

        static Selector Nest(int depth)
        {
            var current = Selector.ByControlType("Button");
            for (var i = depth - 1; i >= 0; i--)
            {
                current = new Selector { ControlType = "Panel", Descendant = current };
            }

            return current;
        }

        _ = McpSelectors.Require(null, Nest(Selector.MaxNestingDepth));

        Selector[] invalidSelectors =
        [
            new Selector
            {
                ControlType = "Panel",
                Child = Selector.ByName("A"),
                Descendant = Selector.ByName("B"),
            },
            new Selector { ControlType = "Panel", HasText = "   " },
            new Selector { ControlType = "Panel", Has = new Selector() },
            new Selector
            {
                ControlType = "Panel",
                Descendant = new Selector { Nth = 0 },
            },
            Nest(Selector.MaxNestingDepth + 1),
        ];

        foreach (var bad in invalidSelectors)
        {
            var ex = Assert.Throws<Graft.Core.GraftException>(() => McpSelectors.Require(null, bad));
            Assert.Equal(Graft.Protocol.GraftErrorCodes.SelectorInvalid, ex.Code);
        }

        Selector[] wireRejected =
        [
            new Selector { ControlType = "Button", HasText = "Save" },
            new Selector { ControlType = "Panel", Has = Selector.ByName("Save") },
            new Selector { ControlType = "Panel", Child = Selector.ByName("Save") },
            new Selector { ControlType = "Panel", Descendant = Selector.ByName("Save") },
        ];

        foreach (var filtered in wireRejected)
        {
            var ex = Assert.Throws<Graft.Core.GraftException>(() => McpSelectors.RequireWire(null, filtered));
            Assert.Equal(Graft.Protocol.GraftErrorCodes.SelectorInvalid, ex.Code);
        }
    }

    /// <summary>
    /// OptionalSide returns null when both sides are omitted, resolves either side independently, and rejects dual or blank inputs with selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Combinations of toAutomationId and to selector inputs
    ///
    /// Steps:
    /// - Call McpSelectors.OptionalSide with (null, null), ("Dst", null), (null, Selector), ("Dst", Selector), and ("   ", null)
    ///
    /// Expected:
    /// - (null, null) returns null
    /// - Single side resolves cleanly
    /// - Dual inputs or whitespace automationId throw GraftException with selector.invalid
    /// </remarks>
    [Fact]
    public void OptionalSide_HandlesOmittedSingleDualAndBlankInputs()
    {
        Assert.Null(McpSelectors.OptionalSide(null, null, "toAutomationId", "to"));

        var byId = McpSelectors.OptionalSide("Dst", null, "toAutomationId", "to");
        Assert.NotNull(byId);
        Assert.Equal("Dst", byId.AutomationId);

        var byObj = McpSelectors.OptionalSide(null, Selector.ByName("DropZone"), "toAutomationId", "to");
        Assert.NotNull(byObj);
        Assert.Equal("DropZone", byObj.Name);

        var bothEx = Assert.Throws<GraftException>(() => McpSelectors.OptionalSide("Dst", Selector.ByName("DropZone"), "toAutomationId", "to"));
        Assert.Equal(Graft.Protocol.GraftErrorCodes.SelectorInvalid, bothEx.Code);

        var blankEx = Assert.Throws<GraftException>(() => McpSelectors.OptionalSide("   ", null, "toAutomationId", "to"));
        Assert.Equal(Graft.Protocol.GraftErrorCodes.SelectorInvalid, blankEx.Code);
    }
}
