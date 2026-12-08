using System.Text.Json;
using DiskScout.Report;

namespace DiskScout;

/// <summary>The command-line options, as parsed by <c>Program.cs</c>.</summary>
public sealed record AppOptions(
    string? Path = null,
    int Depth = 50,
    string MinSize = "1MB",
    int TopFiles = 20,
    bool Suggest = true,
    bool NoInteractive = false,
    bool NoColor = false,
    string? OutputFile = null,
    string? Exclude = null,
    string Format = "text",
    int? Levels = null,
    string? OlderThan = null,
    string? Category = null,
    string? WastersLimit = null,
    string? Compare = null,
    string? MoveTo = null);

/// <summary>One run of DiskScout: scan, analyze, print, export, then the interactive drill-down.</summary>
public static class App
{
    public static async Task<int> RunAsync(AppOptions options, ConsoleIO io, ScanCancellation cancellation)
    {
        // Values the parser accepts but the scan can't use: stop before scanning, not after.
        if (!SizeParser.TryParse(options.MinSize, out var minSize))
            return UsageError(io, $"--min-size '{options.MinSize}' is not a size. Use a number with an optional unit: 500KB, 10MB, 1.5GB.");
        if (options.Depth < 0)
            return UsageError(io, $"--depth must be 0 or more (got {options.Depth}).");
        if (options.TopFiles < 0)
            return UsageError(io, $"--top-files must be 0 or more (got {options.TopFiles}).");
        if (options.Levels < 1)
            return UsageError(io, $"--levels must be 1 or more (got {options.Levels}).");
        DateTime? notWrittenSince = null;
        if (options.OlderThan != null)
        {
            if (!AgeParser.TryParseCutoff(options.OlderThan, DateTime.UtcNow, out var cutoff))
                return UsageError(io, $"--older-than '{options.OlderThan}' is not an age. Use a whole number and a unit: 90d, 12w, 6m, 1y.");
            notWrittenSince = cutoff;
        }
        var categories = SplitList(options.Category);
        if (categories != null)
        {
            var unknown = WasterFilter.Unknown(categories, SpaceAnalyzer.DefaultRules);
            if (unknown.Count > 0)
                return UsageError(io, $"--category: no rule is called {string.Join(", ", unknown.Select(u => $"'{u}'"))}. " +
                    $"Use a rule id: {string.Join(", ", SpaceAnalyzer.DefaultRules.Select(r => r.Id).Distinct())}.");
        }
        var wastersLimit = 5;
        if (options.WastersLimit != null)
        {
            if (options.WastersLimit.Equals("all", StringComparison.OrdinalIgnoreCase))
                wastersLimit = int.MaxValue;
            else if (!int.TryParse(options.WastersLimit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out wastersLimit))
                return UsageError(io, $"--wasters-limit must be a number of 0 or more, or 'all' (got '{options.WastersLimit}').");
        }

        if (options.MoveTo != null && !Path.IsPathFullyQualified(options.MoveTo))
            return UsageError(io, $"--move-to needs a full path, e.g. {(OperatingSystem.IsWindows() ? @"D:\packages" : "/mnt/data/packages")} (got '{options.MoveTo}').");

        var json = options.Format.Equals("json", StringComparison.OrdinalIgnoreCase);
        if (!json && !options.Format.Equals("text", StringComparison.OrdinalIgnoreCase))
            return UsageError(io, $"--format must be text or json (got '{options.Format}').");

        var exportFormat = ExportFormat.None;
        if (!string.IsNullOrEmpty(options.OutputFile))
        {
            exportFormat = Path.GetExtension(options.OutputFile).ToLowerInvariant() switch
            {
                ".json" => ExportFormat.Json,
                ".csv" => ExportFormat.Csv,
                _ => ExportFormat.Json
            };
        }

        JsonReport? before = null;
        if (options.Compare != null)
        {
            if (!File.Exists(options.Compare))
            {
                io.Err.WriteLine($"Error: --compare file '{options.Compare}' does not exist.");
                return ExitCodes.Error;
            }
            try
            {
                before = JsonSerializer.Deserialize<JsonReport>(File.ReadAllText(options.Compare), Exporter.JsonOptions);
            }
            catch (JsonException e)
            {
                return UsageError(io, $"--compare file '{options.Compare}' is not a DiskScout JSON report: {e.Message}");
            }
            if (before is not { SchemaVersion: >= 2, Tree: not null })
                return UsageError(io, $"--compare needs a JSON report with schemaVersion 2, saved by this version of DiskScout or a later one with --output before.json or --format json; '{options.Compare}' isn't one.");
        }

        // Determine what to scan
        var scanPaths = new List<string>();
        if (string.IsNullOrEmpty(options.Path) && before != null)
        {
            // --compare without --path scans the folder the saved report is of.
            if (!Directory.Exists(before.Path))
            {
                io.Err.WriteLine($"Error: Path '{before.Path}' of the --compare report does not exist.");
                return ExitCodes.Error;
            }
            scanPaths.Add(before.Path);
        }
        else if (!string.IsNullOrEmpty(options.Path))
        {
            if (!Directory.Exists(options.Path))
            {
                io.Err.WriteLine($"Error: Path '{options.Path}' does not exist.");
                return ExitCodes.Error;
            }
            scanPaths.Add(Path.GetFullPath(options.Path));
        }
        else
        {
            // Default to current drive
            var currentDrive = Path.GetPathRoot(Environment.CurrentDirectory);
            if (currentDrive != null)
                scanPaths.Add(currentDrive);
            else
                scanPaths.AddRange(Scanner.GetFixedDrives());
        }

        if (before != null && !ReportComparer.SamePath(before.Path, scanPaths[0]))
            return UsageError(io, $"--compare: the report is of '{before.Path}', not '{scanPaths[0]}'. Compare two scans of the same folder, or leave out --path.");

        var exclude = SplitList(options.Exclude);
        var settings = new ScanSettings(options.Depth, exclude, options.TopFiles, new WasterFilter(notWrittenSince, categories), options.MoveTo);

        // The drill-down needs a person at a terminal: with stdin or stdout redirected (a script,
        // an agent, a pipe) it would only print a prompt that nobody answers.
        // JSON output is for programs, so it never prompts.
        var interactive = !json && !options.NoInteractive && !io.IsInputRedirected && !io.IsOutputRedirected;

        var useColor = ColorPolicy.UseColor(options.NoColor, io);
        var renderer = new Renderer(new RenderOptions(options.Depth, minSize, NoColor: !useColor, Levels: options.Levels ?? 1, NotWrittenSince: notWrittenSince, WastersLimit: wastersLimit), io);
        var exportOptions = new ExportOptions(TreeLevels: options.Levels ?? 3, MinSize: minSize);

        // With --format json, stdout carries the JSON document and nothing else; notes go to stderr.
        var notes = json ? io.Err : io.Out;
        var reports = new List<ScanReport>();
        var comparisons = new List<Comparison?>();

        foreach (var scanPath in scanPaths)
        {
            if (!json)
            {
                io.Out.WriteLine();
                io.Out.WriteLine($"  Scanning {scanPath} ...");
            }

            var lastUpdate = DateTime.UtcNow;
            void OnProgress(long count, string currentDir)
            {
                var now = DateTime.UtcNow;
                if ((now - lastUpdate).TotalMilliseconds > 100)
                {
                    lastUpdate = now;
                    renderer.RenderProgress(count, currentDir);
                }
            }

            var report = await ScanRunner.RunAsync(scanPath, settings, cancellation.Token,
                OnProgress, scanning => cancellation.Scanning = scanning);
            var root = report.Root;
            var cancelled = !report.Complete;

            renderer.ClearProgress();
            reports.Add(report);
            var comparison = before != null ? ReportComparer.Build(before, report, minSize) : null;
            comparisons.Add(comparison);

            if (json)
            {
                if (cancelled)
                    io.Err.WriteLine("Scan cancelled - the JSON holds partial results.");
            }
            else
            {
                io.Out.WriteLine($"  Scanned {Renderer.Count(report.DirectoriesScanned, "directory", "directories")}.");
                if (cancelled)
                    io.Out.WriteLine("  Scan cancelled - showing partial results.");

                RenderText(renderer, report, options.Suggest, comparison, options.Compare);
            }

            if (exportFormat != ExportFormat.None && !string.IsNullOrEmpty(options.OutputFile))
            {
                using (var writer = new StreamWriter(options.OutputFile))
                    Exporter.Export(exportFormat, writer, report, exportOptions, comparison);
                notes.WriteLine($"  Results exported to {options.OutputFile}");
            }

            // A cancelled scan ends the run: no drill-down into partial data, no further drives.
            if (cancelled) break;

            if (interactive)
                DrillDown(root, renderer, io);
        }

        if (json)
            WriteJson(io.Out, reports, comparisons, exportOptions);

        return ExitCodes.Success;
    }

    private static void RenderText(Renderer renderer, ScanReport report, bool suggest, Comparison? comparison, string? compareFile)
    {
        var result = report.Analysis;

        renderer.RenderHeader(report.Path, report.Root, report.Coverage);
        if (comparison != null)
            renderer.RenderComparison(comparison, compareFile!, report.Coverage.SharesBlocks);
        renderer.RenderTree(report.Root);

        if (result.FileTypeDistribution.Count > 0)
            renderer.RenderFileTypeDistribution(result.FileTypeDistribution);

        if (result.LargestFiles.Count > 0)
            renderer.RenderLargestFiles(result.LargestFiles);

        if (suggest)
        {
            renderer.RenderSpaceWasters(result.SpaceWasters);
            renderer.RenderSuggestions(result.Suggestions);
        }
    }

    /// <summary>One document for one scan; a JSON array when several drives were scanned.</summary>
    private static void WriteJson(TextWriter output, List<ScanReport> reports, List<Comparison?> comparisons, ExportOptions exportOptions)
    {
        if (reports.Count == 1)
        {
            Exporter.Export(ExportFormat.Json, output, reports[0], exportOptions, comparisons[0]);
        }
        else
        {
            output.Write('[');
            for (int i = 0; i < reports.Count; i++)
            {
                if (i > 0) output.Write(',');
                Exporter.Export(ExportFormat.Json, output, reports[i], exportOptions, comparisons[i]);
            }
            output.Write(']');
        }
        output.WriteLine();
    }

    /// <summary>A comma-separated option value as a list; null when it names nothing.</summary>
    private static string[]? SplitList(string? value)
    {
        var items = value?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return items is { Length: > 0 } ? items : null;
    }

    private static int UsageError(ConsoleIO io, string message)
    {
        io.Err.WriteLine($"Error: {message}");
        return ExitCodes.UsageError;
    }

    private static void DrillDown(TreeNode root, Renderer renderer, ConsoleIO io)
    {
        var navigationStack = new Stack<TreeNode>();
        var current = root;

        while (true)
        {
            int choice = renderer.PromptDrillDown(current);

            if (choice == -2) break; // quit

            if (choice == -1) // back
            {
                if (navigationStack.Count == 0)
                    break;

                current = navigationStack.Pop();
                io.Out.WriteLine();
                renderer.RenderHeader(current.FullPath, current);
                renderer.RenderTree(current);
                continue;
            }

            if (choice >= 0 && choice < current.Children.Count)
            {
                var selected = current.Children[choice];
                if (selected.IsDirectory)
                {
                    navigationStack.Push(current);
                    current = selected;
                    io.Out.WriteLine();
                    renderer.RenderHeader(current.FullPath, current);
                    renderer.RenderTree(current);
                }
            }
        }
    }
}
