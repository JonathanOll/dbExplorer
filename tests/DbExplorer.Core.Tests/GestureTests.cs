using DbExplorer.Core.Shortcuts;

namespace DbExplorer.Core.Tests;

public class GestureTests
{
    [Theory]
    [InlineData("shift+alt+a", "Shift+Alt+A")]
    [InlineData("Ctrl+OemQuestion", "Ctrl+OemQuestion")]
    [InlineData("alt+shift+ctrl+f5", "Ctrl+Shift+Alt+F5")]
    [InlineData("Win+Ctrl+D0", "Ctrl+Win+D0")]
    public void Parse_RoundTrips_CanonicalOrder(string text, string expected)
    {
        Assert.True(Gesture.TryParse(text, out var gesture));
        Assert.Equal(expected, gesture.ToString());
        Assert.Equal(gesture, Gesture.Parse(expected));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+?")]
    public void Parse_Rejects(string text)
    {
        Assert.False(Gesture.TryParse(text, out _));
        Assert.Throws<FormatException>(() => Gesture.Parse(text));
    }

    [Fact]
    public void Parse_Null_IsRejected() => Assert.False(Gesture.TryParse(null, out _));

    [Fact]
    public void Equality_IgnoresKeyCase()
    {
        var a = new Gesture("OemQuestion", GestureModifiers.Ctrl);
        var b = new Gesture("oemquestion", GestureModifiers.Ctrl);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, new Gesture("OemQuestion", GestureModifiers.Alt));
    }

    [Theory]
    [InlineData("F5")]
    [InlineData("Shift+F5")]
    [InlineData("Ctrl+Enter")]
    [InlineData("Alt+Up")]
    [InlineData("Ctrl+Shift+Tab")]
    [InlineData("Ctrl+D0")]
    [InlineData("Ctrl+NumPad0")]
    public void Validate_Allows(string text)
    {
        var check = GestureRules.Validate(Gesture.Parse(text));
        Assert.True(check.IsAllowed);
        Assert.Null(check.Message);
    }

    [Theory]
    [InlineData("A", GestureProblem.NeedsCtrlOrAlt)]
    [InlineData("Shift+A", GestureProblem.NeedsCtrlOrAlt)]
    [InlineData("Enter", GestureProblem.NeedsCtrlOrAlt)]
    [InlineData("Shift+Tab", GestureProblem.NeedsCtrlOrAlt)]
    [InlineData("D1", GestureProblem.NeedsCtrlOrAlt)]
    [InlineData("Alt+NumPad5", GestureProblem.AltNumpadDigit)]
    [InlineData("Ctrl", GestureProblem.NoKey)]
    [InlineData("Ctrl+Shift", GestureProblem.NoKey)]
    public void Validate_Rejects(string text, GestureProblem expected)
    {
        var check = GestureRules.Validate(Gesture.Parse(text));
        Assert.False(check.IsAllowed);
        Assert.Equal(expected, check.Problem);
        Assert.False(string.IsNullOrEmpty(check.Message));
    }

    [Fact]
    public void Validate_Messages_AreExact()
    {
        Assert.Equal("Press a key together with Ctrl or Alt.", GestureRules.Validate(Gesture.Parse("Ctrl")).Message);
        Assert.Equal("Use Ctrl or Alt with this key, or an F key.", GestureRules.Validate(Gesture.Parse("A")).Message);
        Assert.Equal("Alt with a numpad digit types a character code.", GestureRules.Validate(Gesture.Parse("Alt+NumPad5")).Message);
        Assert.Equal("On some keyboards (AZERTY for one) this combination types a character.", GestureRules.Validate(Gesture.Parse("Ctrl+Alt+E")).Message);
    }

    [Theory]
    [InlineData("Ctrl+Alt+E", true)]
    [InlineData("Ctrl+Alt+D2", true)]
    [InlineData("Ctrl+Alt+OemPlus", true)]
    [InlineData("Ctrl+Shift+Alt+L", true)]
    [InlineData("Ctrl+Alt+Up", false)]
    [InlineData("Ctrl+Alt+PageDown", false)]
    [InlineData("Ctrl+Alt+F5", false)]
    [InlineData("Shift+Alt+A", false)]
    public void Validate_WarnsOnCtrlAlt_LetterDigitSymbol(string text, bool warns)
    {
        var check = GestureRules.Validate(Gesture.Parse(text));
        Assert.True(check.IsAllowed);
        Assert.Equal(warns, check.AltGrWarning);
    }

    [Theory]
    [InlineData("F1", KeyKind.Function)]
    [InlineData("F24", KeyKind.Function)]
    [InlineData("LeftCtrl", KeyKind.Modifier)]
    [InlineData("RWin", KeyKind.Modifier)]
    [InlineData("A", KeyKind.Character)]
    [InlineData("D9", KeyKind.Character)]
    [InlineData("NumPad3", KeyKind.Character)]
    [InlineData("Add", KeyKind.Character)]
    [InlineData("Space", KeyKind.Character)]
    [InlineData("OemTilde", KeyKind.Character)]
    [InlineData("Enter", KeyKind.Named)]
    [InlineData("PageUp", KeyKind.Named)]
    [InlineData("Escape", KeyKind.Named)]
    [InlineData("F25", KeyKind.Named)]
    public void KindOf_Classifies(string key, KeyKind expected) => Assert.Equal(expected, GestureRules.KindOf(key));
}
