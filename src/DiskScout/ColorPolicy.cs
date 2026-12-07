namespace DiskScout;

/// <summary>Decides whether the report may contain ANSI colour codes.</summary>
public static class ColorPolicy
{
    /// <summary>
    /// Colour is used only when nothing asks for plain text: no <c>--no-color</c>, no <c>NO_COLOR</c>
    /// (https://no-color.org: any non-empty value), stdout is a terminal rather than a file or a pipe,
    /// and the terminal isn't <c>TERM=dumb</c>.
    /// </summary>
    public static bool UseColor(bool noColorOption, ConsoleIO io, Func<string, string?>? getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;

        if (noColorOption) return false;
        if (!string.IsNullOrEmpty(getEnv("NO_COLOR"))) return false;
        if (io.IsOutputRedirected) return false;
        if (string.Equals(getEnv("TERM"), "dumb", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
