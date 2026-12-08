namespace DiskScout.Tests;

public class CarveOutTests
{
    private const long MB = 1024 * 1024;
    private static readonly DateTime Old = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Recent = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Matches folders called <paramref name="name"/>; carves out children called <paramref name="carve"/>.</summary>
    private sealed class FolderRule(string category, string name, params string[] carve) : ISpaceWasterRule
    {
        public string Category => category;
        public bool Matches(TreeNode node) => node.Name == name;
        public bool IsCarvedOut(TreeNode child) => carve.Contains(child.Name);
        public string GetDescription(TreeNode node) => category;
        public CleanupSuggestion CreateSuggestion(long totalSize) => new(category, category, totalSize, "");
    }

    private sealed class IsoRule : ISpaceWasterRule
    {
        public string Category => "Disk Images";
        public RuleTarget Target => RuleTarget.File;
        public bool Matches(TreeNode node) => node.Name.EndsWith(".iso");
        public string GetDescription(TreeNode node) => Category;
        public CleanupSuggestion CreateSuggestion(long totalSize) => new(Category, Category, totalSize, "");
    }

    private static readonly ISpaceWasterRule[] Rules =
    [
        new FolderRule("Temp Files", "Temp", "keep", "gone"),
        new FolderRule("Keep Data", "keep"),
        new IsoRule(),
    ];

    private static TreeNode Dir(string path, long size, DateTime? written, params TreeNode[] children) => new()
    {
        Name = path[(path.LastIndexOf('/') + 1)..],
        FullPath = path,
        IsDirectory = true,
        OwnSize = size,
        OwnNewestWrite = written,
        Children = [.. children],
    };

    private static TreeNode IsoFile(string path, long size) => new()
    {
        Name = path[(path.LastIndexOf('/') + 1)..],
        FullPath = path,
        OwnSize = size,
        TotalSize = size,
    };

    private static AnalysisResult Analyze(TreeNode root, WasterFilter? filter = null)
    {
        root.ComputeTotals();
        return new SpaceAnalyzer(rules: Rules, filter: filter).Analyze(root);
    }

    [Fact]
    public void CarvedOutChild_IsLeftOutOfTheMatchAndCheckedOnItsOwn()
    {
        var result = Analyze(Dir("/u/Temp", 100 * MB, Old,
            Dir("/u/Temp/keep", 300 * MB, Recent),
            Dir("/u/Temp/other", 50 * MB, Old)));

        var temp = Assert.Single(result.SpaceWasters, w => w.Category == "Temp Files");
        Assert.Equal(150 * MB, temp.Size); // 450 MB less the 300 MB carved out
        var keep = Assert.Single(result.SpaceWasters, w => w.Category == "Keep Data");
        Assert.Equal(300 * MB, keep.Size);
        Assert.Equal(150 * MB, result.Suggestions.Single(s => s.Category == "Temp Files").PotentialSavings);
    }

    [Fact]
    public void CarvedOutChild_DoesNotMakeTheMatchLookRecent()
    {
        var result = Analyze(
            Dir("/u/Temp", 100 * MB, Old, Dir("/u/Temp/keep", 300 * MB, Recent)),
            new WasterFilter(NotWrittenSince: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)));

        var temp = Assert.Single(result.SpaceWasters, w => w.Category == "Temp Files");
        Assert.Equal(Old, temp.NewestWrite);
        Assert.DoesNotContain(result.SpaceWasters, w => w.Category == "Keep Data"); // recent: filtered out
    }

    [Fact]
    public void EverythingCarvedOut_ReportsNoEmptyMatch()
    {
        var result = Analyze(Dir("/u/Temp", 0, Old, Dir("/u/Temp/keep", 300 * MB, Recent)));

        Assert.DoesNotContain(result.SpaceWasters, w => w.Category == "Temp Files");
        Assert.Single(result.SpaceWasters, w => w.Category == "Keep Data");
    }

    [Fact]
    public void CarvedOutChild_FilesInsideAreCheckedByFileRules()
    {
        var result = Analyze(Dir("/u/Temp", 10 * MB, Old,
            Dir("/u/Temp/gone", 0, Old, IsoFile("/u/Temp/gone/win.iso", 200 * MB)),
            Dir("/u/Temp/other", 0, Old, IsoFile("/u/Temp/other/linux.iso", 150 * MB))));

        // Only the carved-out folder's image is reported apart; the other one belongs to Temp.
        Assert.Equal("/u/Temp/gone/win.iso", Assert.Single(result.SpaceWasters, w => w.Category == "Disk Images").Path);
        Assert.Equal(160 * MB, Assert.Single(result.SpaceWasters, w => w.Category == "Temp Files").Size);
    }

    [Fact]
    public void CarveOuts_ApplyOnlyToTheMatchedFolder()
    {
        // "keep" outside Temp isn't carved out of anything; it is just matched by its own rule.
        var result = Analyze(Dir("/u", 0, Old,
            Dir("/u/keep", 20 * MB, Old),
            Dir("/u/Temp", 30 * MB, Old)));

        Assert.Equal(30 * MB, Assert.Single(result.SpaceWasters, w => w.Category == "Temp Files").Size);
        Assert.Equal(20 * MB, Assert.Single(result.SpaceWasters, w => w.Category == "Keep Data").Size);
    }
}
