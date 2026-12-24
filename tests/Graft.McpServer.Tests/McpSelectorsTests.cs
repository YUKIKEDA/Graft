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
    /// Selector serialization omits Core-only Has and HasText fields so MCP tool schemas stay flat per Q145.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Selector with Name, Has, and HasText populated
    ///
    /// Steps:
    /// - Serialize Selector with System.Text.Json.JsonSerializer
    ///
    /// Expected:
    /// - Output JSON contains name and omits has and hasText
    /// </remarks>
    [Fact]
    public void Selector_JsonSerialization_OmitsCoreOnlyFilters()
    {
        var selector = Selector.ByName("Row").Filter(has: Selector.ByName("Delete"), hasText: "Milk");
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(selector));

        Assert.Equal("Row", doc.RootElement.GetProperty("Name").GetString());
        Assert.False(doc.RootElement.TryGetProperty("Has", out _));
        Assert.False(doc.RootElement.TryGetProperty("has", out _));
        Assert.False(doc.RootElement.TryGetProperty("HasText", out _));
        Assert.False(doc.RootElement.TryGetProperty("hasText", out _));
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
