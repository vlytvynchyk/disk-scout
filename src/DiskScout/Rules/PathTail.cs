namespace DiskScout.Rules;

/// <summary>
/// Recognises a location by the last segments of its path ("pip/Cache", ".m2/repository"),
/// so a rule finds it under any user profile and on any OS without consulting the environment.
/// </summary>
internal static class PathTail
{
    /// <summary>
    /// True when <paramref name="path"/> ends with one of <paramref name="tails"/>: whole segments only,
    /// case-insensitive, with '\' and '/' treated alike. A trailing separator on the path is ignored.
    /// </summary>
    public static bool EndsWithAny(string path, string[] tails)
    {
        foreach (var tail in tails)
        {
            if (EndsWith(path, tail))
                return true;
        }
        return false;
    }

    private static bool EndsWith(string path, string tail)
    {
        int p = path.Length - 1;
        while (p >= 0 && IsSeparator(path[p])) p--;

        for (int t = tail.Length - 1; t >= 0; t--, p--)
        {
            if (p < 0) return false;

            char a = path[p], b = tail[t];
            bool same = IsSeparator(a)
                ? IsSeparator(b)
                : char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
            if (!same) return false;
        }

        // The tail must start a segment: "x/notpip/Cache" does not end with "pip/Cache".
        return p < 0 || IsSeparator(path[p]);
    }

    private static bool IsSeparator(char c) => c is '/' or '\\';
}
