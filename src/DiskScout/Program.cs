using System.CommandLine;
using DiskScout;

// Enable ANSI escape codes on Windows
EnableVirtualTerminal();

var pathOption = new Option<string?>(
    ["--path", "-p"],
    "Path to scan (default: current drive)");

var depthOption = new Option<int>(
    ["--depth", "-d"],
    () => 50,
    "Maximum scan depth");

var minSizeOption = new Option<string>(
    ["--min-size", "-m"],
    () => "1MB",
    "Minimum size to display (e.g., 500KB, 10MB, 1GB)");

var topFilesOption = new Option<int>(
    ["--top-files", "-t"],
    () => 20,
    "Number of largest files to show");

// Kept (hidden) so `--suggest false` keeps working; --no-suggest is the documented switch.
var suggestOption = new Option<bool>(
    ["--suggest", "-s"],
    () => true,
    "Show cleanup suggestions")
{
    IsHidden = true
};

var noSuggestOption = new Option<bool>(
    "--no-suggest",
    "Hide space wasters and cleanup suggestions");

var noInteractiveOption = new Option<bool>(
    "--no-interactive",
    "Disable interactive drill-down mode");

var noColorOption = new Option<bool>(
    "--no-color",
    "Disable color output");

var outputOption = new Option<string?>(
    ["--output", "-o"],
    "Export results to file (use .json or .csv extension)");

var excludeOption = new Option<string?>(
    ["--exclude", "-e"],
    "Comma-separated directory names to skip (e.g., node_modules,.git)");

var rootCommand = new RootCommand("Disk Usage Analyzer - Find what's eating your disk space")
{
    pathOption, depthOption, minSizeOption, topFilesOption,
    suggestOption, noSuggestOption, noInteractiveOption, noColorOption, outputOption, excludeOption
};

rootCommand.SetHandler(async (context) =>
{
    var parse = context.ParseResult;
    var options = new AppOptions(
        Path: parse.GetValueForOption(pathOption),
        Depth: parse.GetValueForOption(depthOption),
        MinSize: parse.GetValueForOption(minSizeOption) ?? "1MB",
        TopFiles: parse.GetValueForOption(topFilesOption),
        Suggest: parse.GetValueForOption(suggestOption) && !parse.GetValueForOption(noSuggestOption),
        NoInteractive: parse.GetValueForOption(noInteractiveOption),
        NoColor: parse.GetValueForOption(noColorOption),
        OutputFile: parse.GetValueForOption(outputOption),
        Exclude: parse.GetValueForOption(excludeOption));

    // Don't use context.GetCancellationToken(): it swallows every Ctrl+C. See ScanCancellation.
    using var cancellation = new ScanCancellation();
    Console.CancelKeyPress += (_, e) => e.Cancel = cancellation.TryCancelScan();

    context.ExitCode = await App.RunAsync(options, ConsoleIO.Standard, cancellation);
});

return await rootCommand.InvokeAsync(args);


static void EnableVirtualTerminal()
{
    if (!OperatingSystem.IsWindows()) return;

    try
    {
        // .NET 8 on Windows Terminal / modern conhost supports ANSI by default.
        // Write a test escape sequence to verify.
        Console.Write("\x1b[0m");
    }
    catch
    {
        // Silently ignore - colors just won't work
    }
}
