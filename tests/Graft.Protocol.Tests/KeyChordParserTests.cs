using Graft.Protocol;

namespace Graft.Protocol.Tests;

public sealed class KeyChordParserTests
{
    /// <summary>
    /// Parses single keys and modifier chords into canonical tokens.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - None
    ///
    /// Steps:
    /// - KeyChordParser.Parse for representative chords
    ///
    /// Expected:
    /// - Modifiers and key are canonical (Control/Alt/Shift; A–Z; named keys)
    /// </remarks>
    [Theory]
    [InlineData("Enter", "", "Enter")]
    [InlineData("delete", "", "Delete")]
    [InlineData("insert", "", "Insert")]
    [InlineData("Home", "", "Home")]
    [InlineData("end", "", "End")]
    [InlineData("PageUp", "", "PageUp")]
    [InlineData("pagedown", "", "PageDown")]
    [InlineData("Control+Home", "Control", "Home")]
    [InlineData("Shift+PageDown", "Shift", "PageDown")]
    [InlineData("F1", "", "F1")]
    [InlineData("f5", "", "F5")]
    [InlineData("NumPad0", "", "NumPad0")]
    [InlineData("NumPadEnter", "", "NumPadEnter")]
    [InlineData("Control+F12", "Control", "F12")]
    [InlineData("Control+A", "Control", "A")]
    [InlineData("control+a", "Control", "A")]
    [InlineData("Shift+Tab", "Shift", "Tab")]
    [InlineData("Control+Shift+ArrowUp", "Control,Shift", "ArrowUp")]
    [InlineData("Alt+3", "Alt", "3")]
    public void Parse_ValidChords_ReturnsCanonical(string input, string modsCsv, string key)
    {
        var chord = KeyChordParser.Parse(input);
        var expectedMods = string.IsNullOrEmpty(modsCsv) ? Array.Empty<string>() : modsCsv.Split(',');
        Assert.Equal(expectedMods, chord.Modifiers);
        Assert.Equal(key, chord.Key);
    }

    /// <summary>
    /// Rejects empty, unknown, multi-key, and modifier-only chords.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - None
    ///
    /// Steps:
    /// - KeyChordParser.Parse on invalid inputs
    ///
    /// Expected:
    /// - ArgumentException
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Control")]
    [InlineData("Control+A+Delete")]
    [InlineData("Win+A")]
    [InlineData("Meta+A")]
    [InlineData("Control+")]
    [InlineData("+A")]
    public void Parse_InvalidChords_Throws(string input)
    {
        Assert.Throws<ArgumentException>(() => KeyChordParser.Parse(input));
    }

    /// <summary>
    /// NormalizeModifiers returns an empty list for null or empty inputs and canonicalizes Control/Ctrl, Shift, and Alt case-insensitively.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Null, empty, and mixed-case modifier lists including the Ctrl alias and surrounding whitespace
    ///
    /// Steps:
    /// - Call KeyChordParser.NormalizeModifiers for each input
    ///
    /// Expected:
    /// - Null and empty return an empty list
    /// - Valid lists preserve order and normalize aliases to Control, Shift, and Alt
    /// </remarks>
    [Fact]
    public void NormalizeModifiers_ValidInputs_ReturnsCanonicalOrder()
    {
        Assert.Empty(KeyChordParser.NormalizeModifiers(null));
        Assert.Empty(KeyChordParser.NormalizeModifiers(Array.Empty<string>()));
        Assert.Equal(["Control"], KeyChordParser.NormalizeModifiers(["ctrl"]));
        Assert.Equal(["Control", "Shift", "Alt"], KeyChordParser.NormalizeModifiers([" Ctrl ", "SHIFT", "alt"]));
        Assert.Equal(["Alt", "Control"], KeyChordParser.NormalizeModifiers(["Alt", "control"]));
    }

    /// <summary>
    /// NormalizeModifiers rejects null or whitespace entries, unknown tokens including Win/Meta, and canonical duplicates.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Modifier arrays with blank entries, unknown tokens (Win, Meta, Super), and duplicates (Ctrl + Control, Shift + shift)
    ///
    /// Steps:
    /// - Call KeyChordParser.NormalizeModifiers on each invalid list
    ///
    /// Expected:
    /// - Every invalid list throws ArgumentException
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Win")]
    [InlineData("Meta")]
    [InlineData("AltGr")]
    [InlineData("Ctrl", "Control")]
    [InlineData("Control", "ctrl")]
    [InlineData("Shift", "shift")]
    [InlineData("Alt", "ALT")]
    public void NormalizeModifiers_InvalidInputs_ThrowsArgumentException(params string[] modifiers)
    {
        Assert.Throws<ArgumentException>(() => KeyChordParser.NormalizeModifiers(modifiers));
    }

    /// <summary>
    /// NormalizeModifiers rejects a null element inside the modifier list.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Modifier list containing a null entry alongside Control
    ///
    /// Steps:
    /// - Call KeyChordParser.NormalizeModifiers
    ///
    /// Expected:
    /// - Throws ArgumentException
    /// </remarks>
    [Fact]
    public void NormalizeModifiers_NullElement_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => KeyChordParser.NormalizeModifiers(["Control", null!]));
    }

    /// <summary>
    /// MouseButtons and DragPointOrigins expose expected canonical values and perform strict ordinal validation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MouseButtons and DragPointOrigins static tables
    ///
    /// Steps:
    /// - Inspect All collections and call IsValid on valid, wrong-case, unknown, empty, and null strings
    ///
    /// Expected:
    /// - MouseButtons.All equals [left, right, middle] and DragPointOrigins.All equals [center, topLeft, ratio]
    /// - IsValid returns true only for exact canonical lowercase/camelCase tokens
    /// </remarks>
    [Fact]
    public void MouseButtonsAndDragPointOrigins_ValidateCanonicalTokensOnly()
    {
        Assert.Equal([MouseButtons.Left, MouseButtons.Right, MouseButtons.Middle], MouseButtons.All);
        Assert.True(MouseButtons.IsValid(MouseButtons.Left));
        Assert.True(MouseButtons.IsValid(MouseButtons.Right));
        Assert.True(MouseButtons.IsValid(MouseButtons.Middle));
        Assert.False(MouseButtons.IsValid("Left"));
        Assert.False(MouseButtons.IsValid("Middle"));
        Assert.False(MouseButtons.IsValid("xbutton1"));
        Assert.False(MouseButtons.IsValid(string.Empty));
        Assert.False(MouseButtons.IsValid(null));

        Assert.Equal([DragPointOrigins.Center, DragPointOrigins.TopLeft, DragPointOrigins.Ratio], DragPointOrigins.All);
        Assert.True(DragPointOrigins.IsValid(DragPointOrigins.Center));
        Assert.True(DragPointOrigins.IsValid(DragPointOrigins.TopLeft));
        Assert.True(DragPointOrigins.IsValid(DragPointOrigins.Ratio));
        Assert.False(DragPointOrigins.IsValid("TopLeft"));
        Assert.False(DragPointOrigins.IsValid("bottomRight"));
        Assert.False(DragPointOrigins.IsValid(string.Empty));
        Assert.False(DragPointOrigins.IsValid(null));
    }
}
