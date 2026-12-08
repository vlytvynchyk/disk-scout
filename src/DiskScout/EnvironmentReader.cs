using System.Text.RegularExpressions;

namespace DiskScout;

/// <summary>
/// Reads environment variables for the rules that a variable can move (package caches). Rules get
/// it once, when <see cref="SpaceAnalyzer.CreateDefaultRules"/> builds them; tests pass a fake.
/// </summary>
public interface IEnvironmentReader
{
    string? Get(string name);
}

/// <summary>
/// This process's environment and, on Windows, the user's and the machine's saved variables, so a
/// variable set with setx counts even in a terminal opened before it was set.
/// </summary>
public sealed class SystemEnvironment : IEnvironmentReader
{
    public static SystemEnvironment Instance { get; } = new();

    public string? Get(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value) && OperatingSystem.IsWindows())
        {
            value = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
            if (string.IsNullOrWhiteSpace(value))
                value = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
        }
        return string.IsNullOrWhiteSpace(value) ? null : Environment.ExpandEnvironmentVariables(value);
    }
}

/// <summary>A folder that an environment variable moved a cache to.</summary>
public sealed record RelocatedPath(string Path, string Variable);

/// <summary>
/// The exact folders that environment variables point caches to. An addition to path tails, never
/// a replacement: a cache in its default place is still found by its tail.
/// </summary>
public static class RelocatedPaths
{
    /// <summary>The folder each variable names.</summary>
    public static IEnumerable<RelocatedPath> Of(IEnvironmentReader environment, params string[] variables) =>
        variables.SelectMany(v => Usable(environment.Get(v), v));

    /// <summary>Subfolders of the folder a variable names, e.g. CARGO_HOME/registry.</summary>
    public static IEnumerable<RelocatedPath> Under(IEnvironmentReader environment, string variable, params string[] subfolders) =>
        Usable(environment.Get(variable), variable)
            .SelectMany(home => subfolders.Select(sub => home with { Path = $"{home.Path}/{sub}" }));

    /// <summary>The first folder of a list variable such as GOPATH, plus subfolders.</summary>
    public static IEnumerable<RelocatedPath> UnderFirst(IEnvironmentReader environment, string variable, params string[] subfolders)
    {
        var first = environment.Get(variable)?.Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return Usable(first, variable).SelectMany(home => subfolders.Select(sub => home with { Path = $"{home.Path}/{sub}" }));
    }

    /// <summary>The folder a -Dname=path option in a variable such as MAVEN_OPTS names.</summary>
    public static IEnumerable<RelocatedPath> FromJavaProperty(IEnvironmentReader environment, string variable, string property)
    {
        var options = environment.Get(variable);
        if (options == null) return [];

        var match = Regex.Match(options, $@"-D{Regex.Escape(property)}=(?:""(?<path>[^""]+)""|(?<path>\S+))");
        return match.Success ? Usable(match.Groups["path"].Value, variable) : [];
    }

    public static bool Contains(IReadOnlyList<RelocatedPath> paths, string fullPath) => Find(paths, fullPath) != null;

    public static RelocatedPath? Find(IReadOnlyList<RelocatedPath> paths, string fullPath)
    {
        if (paths.Count == 0) return null;
        var normalized = Normalize(fullPath);
        return paths.FirstOrDefault(p => p.Path.Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    // Only absolute folders count, and never a drive or file system root: a variable set to D:\ must
    // not make a whole drive a cache. (PLAYWRIGHT_BROWSERS_PATH=0, for one, is not a folder.)
    private static IEnumerable<RelocatedPath> Usable(string? value, string variable)
    {
        if (string.IsNullOrWhiteSpace(value)) yield break;

        var path = value.Trim().Trim('"');
        if (!IsAbsolute(path)) yield break;

        var normalized = Normalize(path);
        if (normalized.Length == 0 || normalized.EndsWith(':')) yield break;

        yield return new RelocatedPath(normalized, variable);
    }

    // Decided by the text, not the OS, so tests can use either kind of path anywhere:
    // C:\x or C:/x, \\server\share, or /x.
    private static bool IsAbsolute(string path) =>
        path.StartsWith('/') || path.StartsWith(@"\\") ||
        (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\');

    private static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
}
