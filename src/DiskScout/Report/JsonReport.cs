using System.Text.Json.Serialization;

namespace DiskScout.Report;

// The JSON report (--format json, --output *.json). Version 2 adds to version 1 and keeps every
// version 1 field as it was: path, totalSize, fileCount, directoryCount, topDirectories,
// largestFiles, fileTypes, spaceWasters, suggestions. Property names are camelCase on the wire.
// A version 1 report has no schemaVersion at all.

public sealed record JsonReport
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; init; }
    public JsonTool? Tool { get; init; }
    public JsonScan? Scan { get; init; }
    public JsonDrive? Drive { get; init; }
    public JsonCoverage? Coverage { get; init; }

    public string Path { get; init; } = "";
    public long TotalSize { get; init; }
    public int FileCount { get; init; }
    public int DirectoryCount { get; init; }

    /// <summary>The scanned folder and its subfolders and large files, down to the report's levels.</summary>
    public JsonTreeNode? Tree { get; init; }

    public List<JsonEntry> TopDirectories { get; init; } = [];
    public List<JsonEntry> LargestFiles { get; init; } = [];
    public List<JsonFileType> FileTypes { get; init; } = [];

    /// <summary>Every location found, not only the largest ones.</summary>
    public List<JsonSpaceWaster> SpaceWasters { get; init; } = [];
    public List<JsonSuggestion> Suggestions { get; init; } = [];

    /// <summary>With --compare: what changed since the saved report.</summary>
    public JsonComparison? Comparison { get; init; }
}

public sealed record JsonComparison
{
    /// <summary>When the saved scan started.</summary>
    public DateTimeOffset? BeforeStartedAt { get; init; }

    /// <summary>Free space on the drive in both scans; missing when the saved report has none for this drive.</summary>
    public JsonDriveChange? Drive { get; init; }

    public long TotalBefore { get; init; }
    public long TotalAfter { get; init; }
    public long TotalChange { get; init; }

    /// <summary>Folders and files of the saved tree (and new ones next to them) that changed by at least --min-size, largest change first.</summary>
    public List<JsonPathChange> Changes { get; init; } = [];

    /// <summary>Space-waster categories whose size or number of locations changed.</summary>
    public List<JsonCategoryChange> Categories { get; init; } = [];
}

public sealed record JsonDriveChange(string Name, long FreeBefore, long FreeAfter, long FreeChange);

public sealed record JsonPathChange(string Path, long Before, long After, long Change, ChangeStatus Status);

public sealed record JsonCategoryChange(string Category, string? RuleId, long Before, long After, long Change, int LocationsBefore, int LocationsAfter);

public sealed record JsonTool(string Name, string Version);

public sealed record JsonScan
{
    public string Path { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public long DurationMs { get; init; }

    /// <summary>False when the scan was stopped (Ctrl+C): the numbers are partial.</summary>
    public bool Complete { get; init; }

    /// <summary>Ran as Administrator (or root), so protected folders could be read.</summary>
    public bool Elevated { get; init; }

    public int Depth { get; init; }
    public List<string> Excluded { get; init; } = [];
    public long DirectoriesScanned { get; init; }

    /// <summary>From --older-than: only wasters with no write since this time are listed.</summary>
    public DateTimeOffset? NotWrittenSince { get; init; }

    /// <summary>From --category: only these rules' wasters are listed.</summary>
    public List<string>? Categories { get; init; }

    /// <summary>From --move-to: the folder the suggestions' relocate steps move to.</summary>
    public string? MoveTo { get; init; }
}

public sealed record JsonDrive(string Name, string Format, long TotalBytes, long FreeBytes, long UsedBytes);

public sealed record JsonCoverage
{
    public long ScannedBytes { get; init; }

    /// <summary>Only for a scan of a whole drive: the drive's used space.</summary>
    public long? UsedBytes { get; init; }

    /// <summary>Only for a scan of a whole drive: used space the scan didn't count (negative when shared blocks are counted twice).</summary>
    public long? UnaccountedBytes { get; init; }

    /// <summary>Reported size of cloud-only placeholders, which are not in any total.</summary>
    public long CloudOnlyBytes { get; init; }

    /// <summary>The file system shares blocks between copies (ReFS block cloning): sizes are logical.</summary>
    public bool SharesBlocks { get; init; }

    public int UnreadableCount { get; init; }

    /// <summary>Folders that couldn't be read, shallowest first. Their contents are in no total.</summary>
    public List<string> Unreadable { get; init; } = [];
}

public sealed record JsonTreeNode
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public long Size { get; init; }

    /// <summary>The newest last-write time of anything in it (UTC); missing when it holds nothing.</summary>
    public DateTimeOffset? NewestWrite { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool File { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Files { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Dirs { get; init; }

    /// <summary>The folder couldn't be read; its size is unknown, not zero.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Denied { get; init; }

    /// <summary>A symbolic link or junction: listed, not followed, not counted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Link { get; init; }

    /// <summary>The folder is at --depth: its size is complete, but its contents have no nodes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Truncated { get; init; }

    /// <summary>Children smaller than the report's minimum size, or below its levels, added up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long OtherSize { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int OtherCount { get; init; }

    public List<JsonTreeNode>? Children { get; init; }
}

public sealed record JsonEntry
{
    public string Path { get; init; } = "";
    public long Size { get; init; }
}

public sealed record JsonFileType
{
    public string Extension { get; init; } = "";
    public long Size { get; init; }
}

public sealed record JsonSpaceWaster
{
    public string Category { get; init; } = "";
    public string? RuleId { get; init; }
    public WasterKind Kind { get; init; }
    public string Path { get; init; } = "";
    public long Size { get; init; }
    public DateTimeOffset? NewestWrite { get; init; }
    public string? Description { get; init; }
}

public sealed record JsonSuggestion
{
    public string Category { get; init; } = "";
    public string? RuleId { get; init; }
    public WasterKind Kind { get; init; }
    public string Action { get; init; } = "";
    public long PotentialSavings { get; init; }
    public string Command { get; init; } = "";
    public bool RequiresAdmin { get; init; }

    /// <summary>With --move-to: steps that move the locations there instead of deleting them.</summary>
    public string? Relocate { get; init; }
}
