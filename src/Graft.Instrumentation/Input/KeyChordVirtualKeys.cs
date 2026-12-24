using Graft.Protocol;

namespace Graft.Instrumentation.Input;

#if GRAFT_TEST

/// <summary>
/// Maps <see cref="KeyChord"/> tokens to Win32 virtual-key codes.
/// </summary>
internal static class KeyChordVirtualKeys
{
    /// <summary>
    /// Resolves modifiers and key VKs for <paramref name="chord"/>.
    /// </summary>
    /// <param name="chord">Normalized chord.</param>
    /// <returns>Modifier VKs (press order), key VK, and whether the key is extended.</returns>
    public static (byte[] Modifiers, byte Key, bool Extended) Resolve(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);

        var mods = ResolveModifiers(chord.Modifiers);
        var (key, extended) = ResolveKey(chord.Key);
        return (mods, key, extended);
    }

    /// <summary>
    /// Resolves canonical modifier names (<c>Control</c>, <c>Shift</c>, <c>Alt</c>) to Win32 virtual-key codes.
    /// </summary>
    /// <param name="modifiers">Canonical modifier names in press order.</param>
    /// <returns>Modifier virtual-key codes in press order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="modifiers"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when an entry is not a supported canonical modifier.</exception>
    public static byte[] ResolveModifiers(IReadOnlyList<string> modifiers)
    {
        ArgumentNullException.ThrowIfNull(modifiers);
        if (modifiers.Count == 0)
        {
            return Array.Empty<byte>();
        }

        var mods = new byte[modifiers.Count];
        for (var i = 0; i < modifiers.Count; i++)
        {
            mods[i] = modifiers[i] switch
            {
                "Control" => NativeMethods.VkControl,
                "Alt" => NativeMethods.VkMenu,
                "Shift" => NativeMethods.VkShift,
                _ => throw new ArgumentException($"Unsupported modifier '{modifiers[i]}'.", nameof(modifiers)),
            };
        }

        return mods;
    }

    private static (byte Vk, bool Extended) ResolveKey(string key) =>
        key switch
        {
            { Length: 1 } when key[0] is >= 'A' and <= 'Z' => ((byte)key[0], false),
            { Length: 1 } when key[0] is >= '0' and <= '9' => ((byte)key[0], false),
            "Enter" => (NativeMethods.VkReturn, false),
            "Tab" => (NativeMethods.VkTab, false),
            "Escape" => (NativeMethods.VkEscape, false),
            "Backspace" => (NativeMethods.VkBack, false),
            "Delete" => (NativeMethods.VkDelete, true),
            "Insert" => (NativeMethods.VkInsert, true),
            "Home" => (NativeMethods.VkHome, true),
            "End" => (NativeMethods.VkEnd, true),
            "PageUp" => (NativeMethods.VkPrior, true),
            "PageDown" => (NativeMethods.VkNext, true),
            "Space" => (NativeMethods.VkSpace, false),
            "ArrowLeft" => (NativeMethods.VkLeft, true),
            "ArrowUp" => (NativeMethods.VkUp, true),
            "ArrowRight" => (NativeMethods.VkRight, true),
            "ArrowDown" => (NativeMethods.VkDown, true),
            "F1" => (NativeMethods.VkF1, false),
            "F2" => (NativeMethods.VkF2, false),
            "F3" => (NativeMethods.VkF3, false),
            "F4" => (NativeMethods.VkF4, false),
            "F5" => (NativeMethods.VkF5, false),
            "F6" => (NativeMethods.VkF6, false),
            "F7" => (NativeMethods.VkF7, false),
            "F8" => (NativeMethods.VkF8, false),
            "F9" => (NativeMethods.VkF9, false),
            "F10" => (NativeMethods.VkF10, false),
            "F11" => (NativeMethods.VkF11, false),
            "F12" => (NativeMethods.VkF12, false),
            "NumPad0" => (NativeMethods.VkNumPad0, false),
            "NumPad1" => (NativeMethods.VkNumPad1, false),
            "NumPad2" => (NativeMethods.VkNumPad2, false),
            "NumPad3" => (NativeMethods.VkNumPad3, false),
            "NumPad4" => (NativeMethods.VkNumPad4, false),
            "NumPad5" => (NativeMethods.VkNumPad5, false),
            "NumPad6" => (NativeMethods.VkNumPad6, false),
            "NumPad7" => (NativeMethods.VkNumPad7, false),
            "NumPad8" => (NativeMethods.VkNumPad8, false),
            "NumPad9" => (NativeMethods.VkNumPad9, false),
            "NumPadAdd" => (NativeMethods.VkNumPadAdd, false),
            "NumPadSubtract" => (NativeMethods.VkNumPadSubtract, false),
            "NumPadDecimal" => (NativeMethods.VkNumPadDecimal, false),
            "NumPadEnter" => (NativeMethods.VkReturn, true),
            _ => throw new ArgumentException($"Unsupported key '{key}'.", nameof(key)),
        };
}

#endif
