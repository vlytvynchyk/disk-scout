namespace DiskScout.Rules;

/// <summary>
/// --move-to: steps that move a cache, WSL or Docker to another drive instead of deleting it. Each
/// rule that supports it builds its steps with these helpers (<see cref="ISpaceWasterRule.RelocationHint"/>);
/// <see cref="Apply"/> adds them to the suggestions.
/// </summary>
public static class Relocation
{
    private const string Next = "\n         ";

    private static bool Windows => OperatingSystem.IsWindows();

    private static string Prefix => Windows ? "Run in PowerShell: " : "Run in terminal: ";

    /// <summary>A folder under the target, e.g. D:\packages + npm.</summary>
    public static string Folder(string target, string name) => Windows
        ? $@"{target.TrimEnd('\\', '/')}\{name.Replace('/', '\\')}"
        : $"{target.TrimEnd('/')}/{name}";

    /// <summary>For caches their tool clears: empty the current location, then point the variable at the new one.</summary>
    public static string ClearThenSet(string clearCommand, string variable, string target, string name) =>
        Prefix + clearCommand + "   (empties the current location)" + Next +
        SetVariable(variable, Folder(target, name)) + Next +
        "Programs started before this use the old location until they restart.";

    /// <summary>For caches deleted by path: point the variable at the new folder, then delete the old ones.</summary>
    public static string SetThenDelete(string variable, string target, string name, IReadOnlyList<string> paths, string? after = null) =>
        SetFirst(variable, Folder(target, name)) +
        Then("Then delete the old folder: " + Delete(paths)) +
        (after == null ? "" : Then(after));

    /// <summary>
    /// Makes a variable permanent for the user: setx on Windows (variables, unlike go env -w or
    /// tool settings, are what DiskScout follows on the next scan), the shell profile elsewhere.
    /// </summary>
    public static string SetVariable(string variable, string value) => Windows
        ? $"setx {variable} \"{value}\""
        : $"Add to your shell profile (~/.bashrc, ~/.zshrc): export {variable}=\"{value}\"";

    /// <summary><see cref="SetVariable"/> as the first step: a command on Windows, an instruction elsewhere.</summary>
    public static string SetFirst(string variable, string value) =>
        (Windows ? Prefix : "") + SetVariable(variable, value);

    /// <summary>A further step, on its own indented line.</summary>
    public static string Then(string step) => Next + step;

    public static string Delete(IReadOnlyList<string> paths) => Windows
        ? "Remove-Item -Recurse -Force " + string.Join(", ", paths.Select(p => $"\"{p}\""))
        : "rm -rf " + string.Join(" ", paths.Select(p => $"\"{p}\""));

    public static string Run(string command) => Prefix + command;

    /// <summary>
    /// Adds the steps to move each suggestion's locations to <paramref name="target"/>, for the rules
    /// that support it. Locations already under the target are left out.
    /// </summary>
    public static AnalysisResult Apply(AnalysisResult analysis, string target, IReadOnlyList<ISpaceWasterRule>? rules = null)
    {
        var byId = (rules ?? SpaceAnalyzer.DefaultRules)
            .GroupBy(r => r.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var suggestions = analysis.Suggestions.Select(s =>
        {
            if (!byId.TryGetValue(s.RuleId, out var rule)) return s;

            var paths = analysis.SpaceWasters
                .Where(w => w.RuleId == s.RuleId && !IsUnder(w.Path, target))
                .Select(w => w.Path)
                .ToList();
            if (paths.Count == 0) return s;

            return rule.RelocationHint(target, paths) is { } steps ? s with { Relocate = steps } : s;
        }).ToList();

        return analysis with { Suggestions = suggestions };
    }

    private static bool IsUnder(string path, string folder)
    {
        static string Normalize(string p) => p.Replace('\\', '/').TrimEnd('/');
        var (p, f) = (Normalize(path), Normalize(folder));
        var comparison = Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return p.Equals(f, comparison) || p.StartsWith(f + "/", comparison);
    }
}
