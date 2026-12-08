using DiskScout.Report;

namespace DiskScout.Mcp;

// What the MCP tools return. They reuse the JSON report's types (Report/JsonReport.cs), so a
// waster or a suggestion looks the same in a tool result as in --format json.

/// <summary>A scan's state, and its summary once it is done.</summary>
/// <param name="Status">running, complete, cancelled (stopped: the numbers are partial) or failed.</param>
public sealed record ScanStatus(
    string ScanId,
    string Status,
    string Path,
    DateTimeOffset StartedAt,
    long DirectoriesScanned,
    string? CurrentFolder = null,
    string? Error = null,
    ScanSummary? Summary = null);

public sealed record ScanSummary(
    long TotalSize,
    int Files,
    int Directories,
    long DurationMs,
    JsonDrive? Drive,
    JsonCoverage? Coverage,
    KindTotals Totals,
    List<CategoryTotal> Categories,
    List<JsonEntry> LargestFolders,
    List<JsonEntry> LargestFiles);

/// <summary>Space-waster bytes per kind: only reclaimable is safe to delete as it is.</summary>
public sealed record KindTotals(long Reclaimable, long Review, long Info);

public sealed record CategoryTotal(string Category, string RuleId, WasterKind Kind, long Size, int Locations);

/// <param name="Total">Locations that passed the filters; <c>Wasters</c> holds the largest of them, up to the limit.</param>
public sealed record WastersResult(int Total, List<JsonSpaceWaster> Wasters, List<JsonSuggestion> Suggestions);

public sealed record ExplainResult
{
    public string Path { get; init; } = "";
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public int Files { get; init; }
    public int Directories { get; init; }
    public DateTimeOffset? NewestWrite { get; init; }
    public bool Denied { get; init; }
    public bool Link { get; init; }
    public bool Truncated { get; init; }

    /// <summary>The space waster this path is, or is inside; null when no rule claims it.</summary>
    public ExplainMatch? Match { get; init; }

    /// <summary>Why it is (or isn't) reported, in a sentence.</summary>
    public string Note { get; init; } = "";

    /// <summary>For a folder no rule claims: the space wasters inside it, per category.</summary>
    public List<CategoryTotal> WastersInside { get; init; } = [];
}

/// <param name="Path">The matched location: the path asked about, or a folder it is inside.</param>
public sealed record ExplainMatch(
    string Category,
    string RuleId,
    WasterKind Kind,
    string Path,
    long Size,
    string Description,
    JsonSuggestion? Suggestion);

/// <summary>What a rescan of one folder found, against the scan before it.</summary>
public sealed record RescanResult(
    string ScanId,
    string Path,
    long SizeBefore,
    long SizeAfter,
    long SizeChange,
    JsonDriveChange? Drive);

public sealed record RelocationStep(
    string Category,
    string RuleId,
    WasterKind Kind,
    long Size,
    List<string> Paths,
    string Steps);
