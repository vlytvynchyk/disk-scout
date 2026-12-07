namespace DiskScout.Tests;

internal static class TestIO
{
    /// <summary>Captures output; stdin reads from <paramref name="input"/>. Every stream counts as redirected.</summary>
    public static ConsoleIO Redirected(StringWriter output, StringWriter? error = null, string input = "") =>
        new(output, error ?? new StringWriter(), new StringReader(input),
            IsOutputRedirected: true, IsErrorRedirected: true, IsInputRedirected: true);
}
