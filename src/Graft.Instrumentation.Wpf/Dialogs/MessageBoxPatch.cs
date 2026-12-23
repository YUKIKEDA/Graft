using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Windows;
using Graft.Instrumentation.Dialogs;
using Graft.Protocol.Messages;
using HarmonyLib;

namespace Graft.Instrumentation.Wpf.Dialogs;

/// <summary>
/// Harmony prefix on <c>MessageBox.Show</c> overloads that consumes <see cref="MessageBoxArm"/>.
/// </summary>
internal static class MessageBoxPatch
{
    private const string HarmonyId = "Graft.Instrumentation.Wpf.MessageBox";
    private static readonly object Gate = new();
    private static bool _applied;

    /// <summary>
    /// Applies MessageBox.Show prefixes once per process, rolling back partial patches if patching throws.
    /// </summary>
    public static void Apply()
    {
        Harmony? harmony = null;
        HarmonyPatchOnce.Run(
            Gate,
            ref _applied,
            apply: () =>
            {
                harmony = new Harmony(HarmonyId);
                var methods = typeof(MessageBox)
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name == nameof(MessageBox.Show) && m.ReturnType == typeof(MessageBoxResult))
                    .ToArray();
                if (methods.Length == 0)
                {
                    throw new InvalidOperationException("Could not locate System.Windows.MessageBox.Show overloads for MessageBox seam.");
                }

                var prefix = new HarmonyMethod(typeof(MessageBoxPatch).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic)!);
                foreach (var method in methods)
                {
                    harmony.Patch(method, prefix: prefix);
                }
            },
            rollback: () => harmony?.UnpatchAll(HarmonyId)
        );
    }

    /// <summary>
    /// Extracts the captured text, caption, button, and icon from a <c>MessageBox.Show</c> overload invocation.
    /// </summary>
    internal static MessageBoxCapture ExtractCapture(ParameterInfo[] parameters, object?[] args)
    {
        var text = string.Empty;
        string? caption = null;
        string? button = null;
        string? icon = null;

        for (var i = 0; i < parameters.Length && i < args.Length; i++)
        {
            var param = parameters[i];
            var value = args[i];
            switch (param.Name)
            {
                case "messageBoxText" when value is string textValue:
                    text = textValue;
                    break;
                case "caption" when value is string captionValue:
                    caption = captionValue;
                    break;
                case "button" when value is MessageBoxButton buttonValue:
                    button = buttonValue.ToString();
                    break;
                case "icon" when value is MessageBoxImage iconValue:
                    icon = iconValue.ToString();
                    break;
            }
        }

        return new MessageBoxCapture
        {
            Text = text,
            Caption = caption,
            Button = button,
            Icon = icon,
        };
    }

    /// <summary>
    /// Harmony prefix: when a MessageBox arm is pending, capture its arguments and stub the result without re-parsing strings.
    /// </summary>
    /// <param name="__originalMethod">Intercepted <see cref="MessageBox.Show(string)"/> overload.</param>
    /// <param name="__args">Arguments passed to <c>MessageBox.Show</c>.</param>
    /// <param name="__result">Stubbed <see cref="MessageBoxResult"/> when skipping the original.</param>
    /// <returns>
    /// <see langword="false"/> to skip the original when an arm was consumed; otherwise
    /// <see langword="true"/> to show the real MessageBox.
    /// </returns>
    [SuppressMessage(
        "Style",
        "SA1313:Parameter names should begin with lower-case letter",
        Justification = "Harmony injects __originalMethod / __args / __result by conventional name."
    )]
    private static bool Prefix(MethodBase __originalMethod, object?[] __args, ref MessageBoxResult __result)
    {
        if (!MessageBoxArm.TryConsumeResult(out var armResult))
        {
            return true;
        }

        MessageBoxArm.RecordCapture(ExtractCapture(__originalMethod.GetParameters(), __args));
        __result = ToMessageBoxResult(armResult);
        return false;
    }

    private static MessageBoxResult ToMessageBoxResult(MessageBoxArmResult armResult) =>
        armResult switch
        {
            MessageBoxArmResult.None => MessageBoxResult.None,
            MessageBoxArmResult.OK => MessageBoxResult.OK,
            MessageBoxArmResult.Cancel => MessageBoxResult.Cancel,
            MessageBoxArmResult.Yes => MessageBoxResult.Yes,
            MessageBoxArmResult.No => MessageBoxResult.No,
            _ => throw new InvalidOperationException($"Unsupported MessageBoxArmResult value: {armResult}."),
        };
}
