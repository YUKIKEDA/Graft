using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Selectors;
using Graft.Protocol;

namespace Graft.McpServer.Tools;

/// <summary>
/// Resolves the short automation id and the nested selector on an MCP tool.
/// </summary>
internal static class McpSelectors
{
    /// <summary>
    /// Returns the selector from exactly one of <paramref name="automationId"/> or <paramref name="target"/>.
    /// </summary>
    /// <param name="automationId">Short-form automation id.</param>
    /// <param name="target">Nested public selector.</param>
    /// <returns>The selector to resolve.</returns>
    public static Selector Require(string? automationId, Selector? target) => RequireSide(automationId, target, "automationId", "target");

    /// <summary>
    /// Returns a flat wire-compatible selector from exactly one of <paramref name="automationId"/> or <paramref name="target"/>.
    /// </summary>
    /// <param name="automationId">Short-form automation id.</param>
    /// <param name="target">Nested public selector without Core-side filters.</param>
    /// <returns>The wire-compatible selector.</returns>
    public static Selector RequireWire(string? automationId, Selector? target) => RequireWireSide(automationId, target, "automationId", "target");

    /// <summary>
    /// Returns the selector from exactly one side, or <see langword="null"/> when both are omitted.
    /// </summary>
    /// <param name="automationId">Short-form automation id.</param>
    /// <param name="target">Nested public selector.</param>
    /// <returns>The selector, or <see langword="null"/> when the call clips the window.</returns>
    public static Selector? Optional(string? automationId, Selector? target)
    {
        if (string.IsNullOrWhiteSpace(automationId) && target is null)
        {
            return null;
        }

        return Require(automationId, target);
    }

    /// <summary>
    /// Returns the selector from at most one of the named short form or object, or <see langword="null"/> when both are omitted.
    /// </summary>
    /// <param name="automationId">Short-form automation id.</param>
    /// <param name="target">Nested public selector.</param>
    /// <param name="idName">Short-form argument name.</param>
    /// <param name="objectName">Object argument name.</param>
    /// <returns>The selector, or <see langword="null"/> when both arguments are omitted.</returns>
    public static Selector? OptionalSide(string? automationId, Selector? target, string idName, string objectName)
    {
        if (automationId is null && target is null)
        {
            return null;
        }

        if (automationId is not null && string.IsNullOrWhiteSpace(automationId))
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, $"{idName} must be a non-empty string when set.");
        }

        return RequireSide(automationId, target, idName, objectName);
    }

    /// <summary>
    /// Returns the selector from exactly one of the named short form or object.
    /// </summary>
    /// <param name="automationId">Short-form automation id.</param>
    /// <param name="target">Nested public selector.</param>
    /// <param name="idName">Short-form argument name.</param>
    /// <param name="objectName">Object argument name.</param>
    /// <returns>The selector to resolve.</returns>
    public static Selector RequireSide(string? automationId, Selector? target, string idName, string objectName)
    {
        var hasId = !string.IsNullOrWhiteSpace(automationId);
        var hasTarget = target is not null;
        if (hasId && hasTarget)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, $"Set {idName} or {objectName}, not both.");
        }

        if (!hasId && !hasTarget)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, $"Set {idName} or {objectName}.");
        }

        if (hasId)
        {
            return Selector.ByAutomationId(automationId!);
        }

        return RequireObject(target!);
    }

    /// <summary>
    /// Returns a flat wire-compatible selector from exactly one of the named short form or object, rejecting Core-side filters.
    /// </summary>
    /// <param name="automationId">Short-form automation id.</param>
    /// <param name="target">Nested public selector without Core-side filters.</param>
    /// <param name="idName">Short-form argument name.</param>
    /// <param name="objectName">Object argument name.</param>
    /// <returns>The wire-compatible selector.</returns>
    public static Selector RequireWireSide(string? automationId, Selector? target, string idName, string objectName)
    {
        var selector = RequireSide(automationId, target, idName, objectName);
        if (selector.Has is not null || selector.HasText is not null || selector.Child is not null || selector.Descendant is not null)
        {
            throw new GraftException(
                GraftErrorCodes.SelectorInvalid,
                "Selectors with has, hasText, child, or descendant filters cannot be used as screenshot annotation targets."
            );
        }

        return selector;
    }

    /// <summary>
    /// Builds a JSON summary object containing the specified criteria of <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Resolved selector.</param>
    /// <returns>A JSON object describing the selector.</returns>
    public static JsonObject ToSummary(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var summary = new JsonObject();
        if (!string.IsNullOrWhiteSpace(selector.AutomationId))
        {
            summary["automationId"] = selector.AutomationId;
        }

        if (!string.IsNullOrWhiteSpace(selector.Name))
        {
            summary["name"] = selector.Name;
        }

        if (!string.IsNullOrWhiteSpace(selector.ControlType))
        {
            summary["controlType"] = selector.ControlType;
        }

        if (!string.IsNullOrWhiteSpace(selector.NearAutomationId))
        {
            summary["nearAutomationId"] = selector.NearAutomationId;
        }

        if (selector.Nth is { } nth)
        {
            summary["nth"] = nth;
        }

        if (selector.Has is { } has)
        {
            summary["has"] = ToSummary(has);
        }

        if (!string.IsNullOrWhiteSpace(selector.HasText))
        {
            summary["hasText"] = selector.HasText;
        }

        if (selector.Child is { } child)
        {
            summary["child"] = ToSummary(child);
        }

        if (selector.Descendant is { } descendant)
        {
            summary["descendant"] = ToSummary(descendant);
        }

        return summary;
    }

    /// <summary>
    /// Adds the resolved target summary to <paramref name="payload"/>, retaining <paramref name="idProperty"/> only when known.
    /// </summary>
    /// <param name="payload">Tool response payload object.</param>
    /// <param name="selector">Resolved selector.</param>
    /// <param name="idProperty">Property name for the backward-compatible automation id field.</param>
    /// <param name="targetProperty">Property name for the structured target summary object.</param>
    /// <returns>The updated <paramref name="payload"/>.</returns>
    public static JsonObject ApplyTarget(JsonObject payload, Selector selector, string idProperty = "automationId", string targetProperty = "target")
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(selector);

        if (!string.IsNullOrWhiteSpace(selector.AutomationId))
        {
            payload[idProperty] = selector.AutomationId;
        }

        payload[targetProperty] = ToSummary(selector);
        return payload;
    }

    private static Selector RequireObject(Selector target)
    {
        ValidateObject(target, depth: 0);
        return target;
    }

    private static void ValidateObject(Selector target, int depth)
    {
        if (depth > Selector.MaxNestingDepth)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, $"Selector nesting depth exceeds maximum of {Selector.MaxNestingDepth}.");
        }

        if (target.Nth is < 0)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector nth must be >= 0.");
        }

        var hasString =
            !string.IsNullOrWhiteSpace(target.AutomationId)
            || !string.IsNullOrWhiteSpace(target.Name)
            || !string.IsNullOrWhiteSpace(target.ControlType)
            || !string.IsNullOrWhiteSpace(target.NearAutomationId);
        if (!hasString)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector must set automationId, name, controlType, or nearAutomationId.");
        }

        if (target.HasText is not null && string.IsNullOrWhiteSpace(target.HasText))
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector hasText must be non-empty when specified.");
        }

        if (target.Child is not null && target.Descendant is not null)
        {
            throw new GraftException(GraftErrorCodes.SelectorInvalid, "Selector cannot set both 'child' and 'descendant'.");
        }

        if (target.Has is not null)
        {
            ValidateObject(target.Has, depth + 1);
        }

        if (target.Child is not null)
        {
            ValidateObject(target.Child, depth + 1);
        }

        if (target.Descendant is not null)
        {
            ValidateObject(target.Descendant, depth + 1);
        }
    }
}
