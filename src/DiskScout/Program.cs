using System.CommandLine;
using System.CommandLine.Builder;
using System.CommandLine.Parsing;
using DiskScout;
using DiskScout.Mcp;

var pathOption = new Option<string?>(
    ["--path", "-p"],
    "Path to scan (default: current drive)");

var depthOption = new Option<int>(
    ["--depth", "-d"],
    () => 50,
    "Folder levels kept in the tree; deeper folders are still counted in the totals");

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
    "Disable interactive drill-down mode (it is also skipped when input or output is redirected)");

var noColorOption = new Option<bool>(
    "--no-color",
    "Disable color output (it is also off when NO_COLOR is set or output is redirected)");

var outputOption = new Option<string?>(
    ["--output", "-o"],
    "Export results to file (use .json or .csv extension)");

var excludeOption = new Option<string?>(
    ["--exclude", "-e"],
    "Comma-separated directory names to skip (e.g., node_modules,.git)");

var formatOption = new Option<string>(
    ["--format", "-f"],
    () => "text",
    "Output on stdout: text, or json (one JSON document and nothing else; notes go to stderr)")
    .FromAmong("text", "json");

var levelsOption = new Option<int?>(
    ["--levels", "-l"],
    "Folder levels to show in the tree (default: 1 for text, 3 for JSON)");

var olderThanOption = new Option<string?>(
    ["--older-than"],
    "Report only space wasters with no write in this long: 90d, 12w, 6m, 1y");

var categoryOption = new Option<string?>(
    ["--category", "-c"],
    "Report only these space wasters: comma-separated rule ids or category names (e.g. nuget-packages,node-modules)");

var wastersLimitOption = new Option<string?>(
    ["--wasters-limit", "-w"],
    "Locations listed per space-waster category in the text report: a number, or all (default: 5; JSON lists all)");

var compareOption = new Option<string?>(
    ["--compare"],
    "Compare with a JSON report saved earlier (--output before.json): what changed and how much space came back. Without --path, scans the same folder again");

var moveToOption = new Option<string?>(
    ["--move-to"],
    "Also print how to move caches, WSL and Docker to this folder (e.g. D:\\packages on another drive) instead of deleting them. Nothing is moved");

var rootCommand = new RootCommand("Disk Usage Analyzer - Find what's eating your disk space. Scripts and AI agents: use --format json, see https://github.com/vlytvynchyk/disk-scout#for-scripts-and-ai-agents")
{
    pathOption, depthOption, minSizeOption, topFilesOption,
    suggestOption, noSuggestOption, noInteractiveOption, noColorOption, outputOption, excludeOption,
    formatOption, levelsOption, olderThanOption, categoryOption, wastersLimitOption, compareOption, moveToOption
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
        Exclude: parse.GetValueForOption(excludeOption),
        Format: parse.GetValueForOption(formatOption) ?? "text",
        Levels: parse.GetValueForOption(levelsOption),
        OlderThan: parse.GetValueForOption(olderThanOption),
        Category: parse.GetValueForOption(categoryOption),
        WastersLimit: parse.GetValueForOption(wastersLimitOption),
        Compare: parse.GetValueForOption(compareOption),
        MoveTo: parse.GetValueForOption(moveToOption));

    // Don't use context.GetCancellationToken(): it swallows every Ctrl+C. See ScanCancellation.
    using var cancellation = new ScanCancellation();
    Console.CancelKeyPress += (_, e) => e.Cancel = cancellation.TryCancelScan();

    context.ExitCode = await App.RunAsync(options, ConsoleIO.Standard, cancellation);
});

var mcpCommand = new Command("mcp",
    "Run as an MCP server on stdin and stdout, for AI agents: scan, look around the results, explain paths and rescan after a cleanup. " +
    "It never deletes anything. To add it to Claude Code: claude mcp add diskscout -- diskscout mcp");
mcpCommand.SetHandler(async (context) =>
{
    // Ctrl+C, or the client closing stdin, ends the server.
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        stop.Cancel();
    };
    context.ExitCode = await McpServerHost.RunAsync(ConsoleIO.Standard, stop.Token);
});
rootCommand.AddCommand(mcpCommand);

// UseDefaults() without its parse-error exit code of 1: a wrong command line exits with 2, like
// a bad value that App.RunAsync rejects.
var parser = new CommandLineBuilder(rootCommand)
    .UseVersionOption()
    .UseHelp()
    .UseEnvironmentVariableDirective()
    .UseParseDirective()
    .UseSuggestDirective()
    .RegisterWithDotnetSuggest()
    .UseTypoCorrections()
    .UseParseErrorReporting(ExitCodes.UsageError)
    .UseExceptionHandler()
    .CancelOnProcessTermination()
    .Build();

return await parser.InvokeAsync(args);

