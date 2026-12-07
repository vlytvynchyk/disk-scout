namespace DiskScout.Tests;

public class ColorPolicyTests
{
    private static ConsoleIO Terminal(bool outputRedirected = false) =>
        new(new StringWriter(), new StringWriter(), new StringReader(""),
            IsOutputRedirected: outputRedirected, IsErrorRedirected: false, IsInputRedirected: false);

    private static Func<string, string?> Env(params (string Name, string Value)[] vars) =>
        name => vars.FirstOrDefault(v => v.Name == name).Value;

    [Fact]
    public void Terminal_WithNothingSet_UsesColor() =>
        Assert.True(ColorPolicy.UseColor(false, Terminal(), Env()));

    [Fact]
    public void NoColorOption_TurnsColorOff() =>
        Assert.False(ColorPolicy.UseColor(true, Terminal(), Env()));

    [Fact]
    public void NoColorVariable_TurnsColorOff() =>
        Assert.False(ColorPolicy.UseColor(false, Terminal(), Env(("NO_COLOR", "1"))));

    [Fact]
    public void EmptyNoColorVariable_IsIgnored() =>
        Assert.True(ColorPolicy.UseColor(false, Terminal(), Env(("NO_COLOR", ""))));

    [Fact]
    public void RedirectedOutput_TurnsColorOff() =>
        Assert.False(ColorPolicy.UseColor(false, Terminal(outputRedirected: true), Env()));

    [Fact]
    public void DumbTerminal_TurnsColorOff() =>
        Assert.False(ColorPolicy.UseColor(false, Terminal(), Env(("TERM", "dumb"))));
}
