using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using DiskScout.Report;

namespace DiskScout;

public enum ExportFormat { None, Json, Csv }

/// <param name="TreeLevels">Folder levels below the scanned folder in the JSON tree.</param>
/// <param name="MinSize">Smaller children are added up into their parent's otherSize instead of listed.</param>
public sealed record ExportOptions(int TreeLevels = 3, long MinSize = 1024 * 1024);

public static class Exporter
{
    /// <summary>The settings the JSON report is written with; use them to read one back.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        // The default encoder on purpose: it writes every non-ASCII letter as a \u escape, so the
        // report is plain ASCII. Windows writes stdout in the console's code page (437 by default),
        // which has no Cyrillic, and Windows PowerShell decodes a program's output with it too:
        // only ASCII survives both. (The MCP tools write their own UTF-8, with readable text.)
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static void Export(ExportFormat format, TextWriter writer, ScanReport report, ExportOptions? options = null, Comparison? comparison = null)
    {
        switch (format)
        {
            case ExportFormat.Json:
                writer.Write(JsonSerializer.Serialize(BuildJson(report, options ?? new()) with { Comparison = ToJson(comparison) }, JsonOptions));
                break;
            case ExportFormat.Csv:
                ExportCsv(writer, report.Root, report.Analysis);
                break;
        }
    }

    /// <summary>Exports a tree without the scan details (no scan, drive or coverage sections).</summary>
    public static void Export(ExportFormat format, TextWriter writer, TreeNode root, AnalysisResult analysis)
    {
        switch (format)
        {
            case ExportFormat.Json:
                writer.Write(JsonSerializer.Serialize(BuildJson(root, analysis, scan: null, new()), JsonOptions));
                break;
            case ExportFormat.Csv:
                ExportCsv(writer, root, analysis);
                break;
        }
    }

    public static JsonReport BuildJson(ScanReport report, ExportOptions options) =>
        BuildJson(report.Root, report.Analysis, report, options);

    private static JsonReport BuildJson(TreeNode root, AnalysisResult analysis, ScanReport? scan, ExportOptions options) => new()
    {
        SchemaVersion = JsonReport.CurrentSchemaVersion,
        Tool = new JsonTool("diskscout", ToolVersion),
        Scan = scan == null ? null : new JsonScan
        {
            Path = scan.Path,
            StartedAt = scan.StartedAt,
            DurationMs = (long)scan.Duration.TotalMilliseconds,
            Complete = scan.Complete,
            Elevated = scan.Coverage.Elevated,
            Depth = scan.Settings.Depth,
            Excluded = scan.Settings.Exclude?.ToList() ?? [],
            DirectoriesScanned = scan.DirectoriesScanned,
            NotWrittenSince = Utc(scan.Settings.Filter?.NotWrittenSince),
            Categories = scan.Settings.Filter?.Categories?.ToList(),
            MoveTo = scan.Settings.MoveTo,
        },
        Drive = scan?.Drive is { } d ? new JsonDrive(d.Name, d.Format, d.TotalBytes, d.FreeBytes, d.UsedBytes) : null,
        Coverage = scan == null ? null : new JsonCoverage
        {
            ScannedBytes = scan.Coverage.ScannedBytes,
            UsedBytes = scan.Coverage.UsedBytes,
            UnaccountedBytes = scan.Coverage.UnaccountedBytes,
            CloudOnlyBytes = scan.Coverage.CloudOnlyBytes,
            SharesBlocks = scan.Coverage.SharesBlocks,
            UnreadableCount = scan.Coverage.UnreadableFolders.Count,
            Unreadable = [.. scan.Coverage.UnreadableFolders],
        },
        Path = root.FullPath,
        TotalSize = root.TotalSize,
        FileCount = root.FileCount,
        DirectoryCount = root.DirectoryCount,
        Tree = ToJsonTree(root, options.TreeLevels, options.MinSize),
        TopDirectories = root.Children
            .Where(c => c.IsDirectory)
            .Take(50)
            .Select(c => new JsonEntry { Path = c.FullPath, Size = c.TotalSize })
            .ToList(),
        LargestFiles = analysis.LargestFiles
            .Select(f => new JsonEntry { Path = f.Path, Size = f.Size })
            .ToList(),
        FileTypes = analysis.FileTypeDistribution
            .Take(30)
            .Select(kv => new JsonFileType { Extension = kv.Key, Size = kv.Value })
            .ToList(),
        SpaceWasters = analysis.SpaceWasters.Select(ToJson).ToList(),
        Suggestions = analysis.Suggestions.Select(ToJson).ToList(),
    };

    /// <summary>
    /// The node and, while <paramref name="levels"/> lasts, its children of at least
    /// <paramref name="minSize"/> (unreadable folders always, since their size is unknown). The rest
    /// is summed into otherSize/otherCount. At the last level, children are left out.
    /// </summary>
    public static JsonSpaceWaster ToJson(SpaceWaster w) => new()
    {
        Category = w.Category,
        RuleId = w.RuleId,
        Kind = w.Kind,
        Path = w.Path,
        Size = w.Size,
        NewestWrite = Utc(w.NewestWrite),
        Description = w.Description,
    };

    public static JsonSuggestion ToJson(CleanupSuggestion s) => new()
    {
        Category = s.Category,
        RuleId = s.RuleId,
        Kind = s.Kind,
        Action = s.Action,
        PotentialSavings = s.PotentialSavings,
        Command = s.Command,
        RequiresAdmin = s.RequiresAdmin,
        Relocate = s.Relocate,
    };

    public static JsonTreeNode ToJsonTree(TreeNode node, int levels, long minSize)
    {
        List<JsonTreeNode>? children = null;
        long otherSize = 0;
        int otherCount = 0;

        if (node.IsDirectory && levels > 0 && node.Children.Count > 0)
        {
            children = [];
            long listed = 0;
            foreach (var child in node.Children)
            {
                if (child.TotalSize >= minSize || child.AccessDenied)
                {
                    children.Add(ToJsonTree(child, levels - 1, minSize));
                    listed += child.TotalSize;
                }
                else
                {
                    otherCount++;
                }
            }
            otherSize = node.TotalSize - listed;
        }

        return new JsonTreeNode
        {
            Name = node.Name,
            Path = node.FullPath,
            Size = node.TotalSize,
            NewestWrite = Utc(node.NewestWrite),
            File = !node.IsDirectory,
            Files = node.IsDirectory ? node.FileCount : 0,
            Dirs = node.DirectoryCount,
            Denied = node.AccessDenied,
            Link = node.IsSymlink,
            Truncated = node.Truncated,
            OtherSize = otherSize,
            OtherCount = otherCount,
            Children = children,
        };
    }

    private static JsonComparison? ToJson(Comparison? c) => c == null ? null : new JsonComparison
    {
        BeforeStartedAt = c.BeforeStartedAt,
        Drive = c.Drive is { } d ? new JsonDriveChange(d.Name, d.FreeBefore, d.FreeAfter, d.Change) : null,
        TotalBefore = c.TotalBefore,
        TotalAfter = c.TotalAfter,
        TotalChange = c.TotalChange,
        Changes = c.BiggestChanges()
            .Select(n => new JsonPathChange(n.Path, n.Before, n.After, n.Change, n.Status))
            .ToList(),
        Categories = c.Categories
            .Select(k => new JsonCategoryChange(k.Category, k.RuleId, k.Before, k.After, k.Change, k.LocationsBefore, k.LocationsAfter))
            .ToList(),
    };

    private static DateTimeOffset? Utc(DateTime? utc) =>
        utc is DateTime t ? new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)) : null;

    public static string ToolVersion { get; } =
        typeof(Exporter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(Exporter).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    private static void ExportCsv(TextWriter writer, TreeNode root, AnalysisResult analysis)
    {
        writer.WriteLine("Type,Path,Size,Category");

        foreach (var child in root.Children.Where(c => c.IsDirectory).Take(100))
        {
            writer.WriteLine($"directory,{CsvEscape(child.FullPath)},{child.TotalSize},");
        }

        foreach (var file in analysis.LargestFiles)
        {
            writer.WriteLine($"file,{CsvEscape(file.Path)},{file.Size},");
        }

        foreach (var waster in analysis.SpaceWasters)
        {
            writer.WriteLine($"waster,{CsvEscape(waster.Path)},{waster.Size},{CsvEscape(waster.Category)}");
        }
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}
