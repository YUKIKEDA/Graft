using Graft.Protocol;

namespace Graft.Core;

/// <summary>
/// Validates and merges caller-supplied launch environment variables without leaking values.
/// </summary>
internal static class LaunchEnvironment
{
    internal static bool IsReservedGraftVariable(string key) =>
        key.Equals(GraftEnvironmentNames.Enable, StringComparison.OrdinalIgnoreCase)
        || key.Equals(GraftEnvironmentNames.PipeName, StringComparison.OrdinalIgnoreCase)
        || key.Equals(GraftEnvironmentNames.ConnectToken, StringComparison.OrdinalIgnoreCase);

    internal static void ValidateKey(string key, string context)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"{context} contains an empty or whitespace-only key.");
        }

        if (IsReservedGraftVariable(key))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"{context} must not override reserved Graft variable '{key}'.");
        }
    }

    internal static void AddUniqueEntry(Dictionary<string, string> target, string key, string value, string context)
    {
        if (value is null)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"{context}['{key}'] must be a non-null string.");
        }

        if (!target.TryAdd(key, value))
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"{context} contains duplicate key '{key}' (environment variable names are case-insensitive)."
            );
        }
    }

    internal static Dictionary<string, string>? ValidateAndCopy(IReadOnlyDictionary<string, string>? environment, string context)
    {
        if (environment is null)
        {
            return null;
        }

        var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in environment)
        {
            ValidateKey(key, context);
            AddUniqueEntry(copy, key, value, context);
        }

        return copy;
    }

    internal static Dictionary<string, string>? Merge(
        IReadOnlyDictionary<string, string>? baseEnvironment,
        IReadOnlyDictionary<string, string>? overrideEnvironment,
        string baseContext,
        string overrideContext
    )
    {
        var validatedBase = ValidateAndCopy(baseEnvironment, baseContext);
        var validatedOverride = ValidateAndCopy(overrideEnvironment, overrideContext);
        if (validatedBase is null && validatedOverride is null)
        {
            return null;
        }

        var merged = validatedBase ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (validatedOverride is not null)
        {
            foreach (var (key, value) in validatedOverride)
            {
                // Replace the existing key casing so the higher-precedence layer wins cleanly.
                _ = merged.Remove(key);
                merged[key] = value;
            }
        }

        return merged;
    }
}
