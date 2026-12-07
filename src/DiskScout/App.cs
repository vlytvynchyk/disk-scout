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
    string? Exclude = null);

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

        // Determine what to scan
        var scanPaths = new List<string>();
        if (!string.IsNullOrEmpty(options.Path))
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

        HashSet<string>? excludeNames = null;
        if (!string.IsNullOrEmpty(options.Exclude))
        {
            excludeNames = new HashSet<string>(
                options.Exclude.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.OrdinalIgnoreCase);
        }

        // The drill-down needs a person at a terminal: with stdin or stdout redirected (a script,
        // an agent, a pipe) it would only print a prompt that nobody answers.
        var interactive = !options.NoInteractive && !io.IsInputRedirected && !io.IsOutputRedirected;

        var useColor = ColorPolicy.UseColor(options.NoColor, io);
        var renderer = new Renderer(new RenderOptions(options.Depth, minSize, NoColor: !useColor), io);

        foreach (var scanPath in scanPaths)
        {
            io.Out.WriteLine();
            io.Out.WriteLine($"  Scanning {scanPath} ...");

            var scanner = new Scanner(new ScanOptions(options.Depth, ExcludeNames: excludeNames));
            var lastUpdate = DateTime.UtcNow;

            scanner.Progress += (count, currentDir) =>
            {
                var now = DateTime.UtcNow;
                if ((now - lastUpdate).TotalMilliseconds > 100)
                {
                    lastUpdate = now;
                    renderer.RenderProgress(count, currentDir);
                }
            };

            cancellation.Scanning = true;
            var root = await scanner.ScanAsync(scanPath, cancellation.Token);
            cancellation.Scanning = false;
            var cancelled = cancellation.IsCancellationRequested;

            renderer.ClearProgress();
            io.Out.WriteLine($"  Scanned {Renderer.Count(scanner.DirectoriesScanned, "directory", "directories")}.");
            if (cancelled)
                io.Out.WriteLine("  Scan cancelled - showing partial results.");

            var analyzer = new SpaceAnalyzer(options.TopFiles);
            var result = analyzer.Analyze(root);

            var coverage = Coverage.Compute(
                root.TotalSize,
                scanner.UnreadableFolders,
                DriveSnapshot.TryCapture(scanPath),
                // With --exclude the gap would mostly be the excluded folders: don't claim it.
                isDriveRoot: Coverage.IsDriveRoot(scanPath) && excludeNames == null,
                elevated: Environment.IsPrivilegedProcess,
                cloudOnlyBytes: root.CloudOnlySize);

            renderer.RenderHeader(scanPath, root, coverage);
            renderer.RenderTree(root);

            if (result.FileTypeDistribution.Count > 0)
                renderer.RenderFileTypeDistribution(result.FileTypeDistribution);

            if (result.LargestFiles.Count > 0)
                renderer.RenderLargestFiles(result.LargestFiles);

            if (options.Suggest)
            {
                renderer.RenderSpaceWasters(result.SpaceWasters);
                renderer.RenderSuggestions(result.Suggestions);
            }

            if (exportFormat != ExportFormat.None && !string.IsNullOrEmpty(options.OutputFile))
            {
                using (var writer = new StreamWriter(options.OutputFile))
                    Exporter.Export(exportFormat, writer, root, result);
                io.Out.WriteLine($"  Results exported to {options.OutputFile}");
            }

            // A cancelled scan ends the run: no drill-down into partial data, no further drives.
            if (cancelled) break;

            if (interactive)
                DrillDown(root, renderer, io);
        }

        return ExitCodes.Success;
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
