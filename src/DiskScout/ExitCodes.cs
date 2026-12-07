namespace DiskScout;

/// <summary>Process exit codes. Scripts and agents can rely on these.</summary>
public static class ExitCodes
{
    /// <summary>The scan ran (a scan stopped with Ctrl+C also counts: it shows partial results).</summary>
    public const int Success = 0;

    /// <summary>Something went wrong at run time, such as a path that doesn't exist.</summary>
    public const int Error = 1;

    /// <summary>The command line is wrong: an unknown option or a value that can't be used.</summary>
    public const int UsageError = 2;
}
