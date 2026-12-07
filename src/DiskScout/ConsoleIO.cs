namespace DiskScout;

/// <summary>
/// The streams DiskScout reads and writes, and whether each one is redirected (a file or a pipe
/// rather than a terminal). The app goes through this instead of <see cref="Console"/> so tests can
/// capture output and pretend to be a terminal or not.
/// </summary>
public sealed record ConsoleIO(
    TextWriter Out,
    TextWriter Err,
    TextReader In,
    bool IsOutputRedirected,
    bool IsErrorRedirected,
    bool IsInputRedirected)
{
    /// <summary>The process's own console streams.</summary>
    public static ConsoleIO Standard => new(
        Console.Out, Console.Error, Console.In,
        Console.IsOutputRedirected, Console.IsErrorRedirected, Console.IsInputRedirected);
}
