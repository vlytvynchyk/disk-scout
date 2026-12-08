namespace DiskScout.Tests;

public class RendererTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1.0 MB")]
    [InlineData(1073741824, "1.00 GB")]
    [InlineData(1099511627776, "1.00 TB")]
    [InlineData(-1, "???")]
    public void FormatSize_FormatsCorrectly(long bytes, string expected)
    {
        Assert.Equal(expected, Renderer.FormatSize(bytes));
    }

    [Fact]
    public void FormatSize_LargeGigabytes()
    {
        long size = (long)(5.5 * 1024 * 1024 * 1024);
        Assert.Equal("5.50 GB", Renderer.FormatSize(size));
    }

    private readonly StringWriter _out = new();
    private readonly ConsoleIO _io;

    public RendererTests() => _io = TestIO.Redirected(_out);

    private string CaptureConsole(Action action)
    {
        action();
        return _out.ToString();
    }

    private static TreeNode CreateTestTree()
    {
        var root = new TreeNode
        {
            Name = "C:\\test",
            FullPath = "C:\\test",
            IsDirectory = true,
            OwnSize = 1000,
            OwnFileCount = 2,
            Children =
            [
                new TreeNode
                {
                    Name = "large-dir",
                    FullPath = "C:\\test\\large-dir",
                    IsDirectory = true,
                    OwnSize = 500_000_000,
                    OwnFileCount = 10
                },
                new TreeNode
                {
                    Name = "small-dir",
                    FullPath = "C:\\test\\small-dir",
                    IsDirectory = true,
                    OwnSize = 5_000_000,
                    OwnFileCount = 5
                }
            ]
        };
        root.ComputeTotals();
        root.SortBySize();
        return root;
    }

    [Fact]
    public void RenderTree_ShowsDirectoryNames()
    {
        var root = CreateTestTree();
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderTree(root));

        Assert.Contains("large-dir/", output);
        Assert.Contains("small-dir/", output);
    }

    [Fact]
    public void RenderTree_ShowsSizes()
    {
        var root = CreateTestTree();
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderTree(root));

        Assert.Contains("MB", output);
    }

    [Fact]
    public void RenderTree_ShowsPercentages()
    {
        var root = CreateTestTree();
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderTree(root));

        Assert.Contains("%", output);
    }

    [Fact]
    public void RenderTree_RespectsMinimumSize()
    {
        var root = CreateTestTree();
        // Set min size to 100MB - should hide small-dir
        var renderer = new Renderer(new RenderOptions(MinimumSize: 100_000_000, NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderTree(root));

        Assert.Contains("large-dir/", output);
        Assert.DoesNotContain("small-dir/", output);
    }

    [Fact]
    public void RenderHeader_ShowsTotalAndPath()
    {
        var root = CreateTestTree();
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderHeader("C:\\test", root));

        Assert.Contains("C:\\test", output);
        Assert.Contains("Disk Usage Analysis", output);
        Assert.Contains("directories", output);
    }

    [Fact]
    public void RenderLargestFiles_ShowsFileInfo()
    {
        var files = new List<LargestFile>
        {
            new("C:\\test\\big.zip", 2L * 1024 * 1024 * 1024),
            new("C:\\test\\med.iso", 500_000_000)
        };

        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        var output = CaptureConsole(() => renderer.RenderLargestFiles(files));

        Assert.Contains("big.zip", output);
        Assert.Contains("med.iso", output);
        Assert.Contains("GB", output);
    }

    [Fact]
    public void RenderFileTypeDistribution_ShowsExtensions()
    {
        var dist = new Dictionary<string, long>
        {
            [".dll"] = 5_000_000_000,
            [".txt"] = 1_000_000
        };

        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        var output = CaptureConsole(() => renderer.RenderFileTypeDistribution(dist));

        Assert.Contains(".dll", output);
        Assert.Contains(".txt", output);
    }

    [Fact]
    public void RenderSpaceWasters_GroupsByCategory()
    {
        var wasters = new List<SpaceWaster>
        {
            new("node_modules", "C:\\a\\node_modules", 500_000_000, "deps"),
            new("node_modules", "C:\\b\\node_modules", 300_000_000, "deps"),
            new(".NET Build Output", "C:\\c\\bin", 200_000_000, "build")
        };

        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        var output = CaptureConsole(() => renderer.RenderSpaceWasters(wasters));

        Assert.Contains("node_modules", output);
        Assert.Contains(".NET Build Output", output);
        Assert.Contains("2 locations", output);
    }

    [Fact]
    public void RenderSpaceWasters_SingleLocation_IsSingular()
    {
        var wasters = new List<SpaceWaster>
        {
            new("Hibernation File", "C:\\hiberfil.sys", 27L * 1024 * 1024 * 1024, "hibernation")
        };

        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        var output = CaptureConsole(() => renderer.RenderSpaceWasters(wasters));

        Assert.Contains("across 1 location)", output);
    }

    [Fact]
    public void RenderSuggestions_ShowsCommands()
    {
        var suggestions = new List<CleanupSuggestion>
        {
            new("node_modules", "Delete them", 500_000_000, "npx npkill")
        };

        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        var output = CaptureConsole(() => renderer.RenderSuggestions(suggestions));

        Assert.Contains("Delete them", output);
        Assert.Contains("npx npkill", output);
        Assert.Contains("Potential savings", output);
    }

    [Fact]
    public void RenderTree_EmptyChildren_ShowsMessage()
    {
        var root = new TreeNode
        {
            Name = "empty",
            FullPath = "C:\\empty",
            IsDirectory = true
        };
        root.ComputeTotals();

        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        var output = CaptureConsole(() => renderer.RenderTree(root));

        Assert.Contains("No items above minimum size threshold", output);
    }

    [Fact]
    public void RenderHeader_OneFileAndOneDirectory_AreSingular()
    {
        var root = new TreeNode
        {
            Name = "C:\\one", FullPath = "C:\\one", IsDirectory = true,
            Children = [new TreeNode { Name = "sub", FullPath = "C:\\one\\sub", IsDirectory = true, OwnSize = 10, OwnFileCount = 1 }]
        };
        root.ComputeTotals();
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderHeader("C:\\one", root));

        Assert.Contains("|  1 file  |  1 directory", output);
    }

    [Theory]
    [InlineData(0, "files")]
    [InlineData(1, "file")]
    [InlineData(1234, "files")]
    public void Count_PicksSingularOrPlural(long count, string word)
    {
        // The number uses the current culture's group separator, so build the expectation the same way.
        Assert.Equal($"{count:N0} {word}", Renderer.Count(count, "file", "files"));
    }

    [Fact]
    public void RenderTree_TruncatedFolder_ExplainsWhyNothingIsListed()
    {
        var node = new TreeNode { Name = "deep", FullPath = @"C:\deep", IsDirectory = true, OwnSize = 5_000_000, Truncated = true };
        node.ComputeTotals();
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderTree(node));

        Assert.Contains("--depth", output);
        Assert.DoesNotContain("No items above minimum size threshold", output);
    }

    [Fact]
    public void RenderProgress_RedirectedStderr_WritesNothing()
    {
        var err = new StringWriter();
        var renderer = new Renderer(new RenderOptions(), TestIO.Redirected(_out, err));

        renderer.RenderProgress(10, @"C:\some\folder");
        renderer.ClearProgress();

        Assert.Equal("", err.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Fact]
    public void RenderProgress_TerminalStderr_GoesToStderrOnly()
    {
        var err = new StringWriter();
        var io = new ConsoleIO(_out, err, new StringReader(""),
            IsOutputRedirected: true, IsErrorRedirected: false, IsInputRedirected: true);
        var renderer = new Renderer(new RenderOptions(NoColor: true), io);

        renderer.RenderProgress(10, @"C:\some\folder");
        renderer.ClearProgress();

        Assert.Contains("Scanning... 10 directories", err.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Fact]
    public void Render_NoColor_WritesNoEscapeCodes()
    {
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        var root = CreateTestTree();

        renderer.RenderHeader(@"C:\test", root);
        renderer.RenderTree(root);

        Assert.False(_out.ToString().Contains('\x1b'), "ANSI escape code in the output");
    }
    private static TreeNode CreateDeepTree()
    {
        static TreeNode Dir(string path, long own = 0, params TreeNode[] children) => new()
        {
            Name = path[(path.LastIndexOf('/') + 1)..], FullPath = path, IsDirectory = true, OwnSize = own, Children = [.. children],
        };

        var root = Dir("R", 0,
            Dir("R/Users", 0,
                Dir("R/Users/me", 0,
                    Dir("R/Users/me/AppData", 300_000_000),
                    Dir("R/Users/me/tiny", 10)),
                new TreeNode { Name = "locked", FullPath = "R/Users/locked", IsDirectory = true, AccessDenied = true }),
            Dir("R/Windows", 200_000_000));
        root.ComputeTotals();
        root.SortBySize();
        return root;
    }

    private static string NameColumn(string output, string name) =>
        output.Split('\n').Single(l => l.TrimEnd().EndsWith(name));

    [Fact]
    public void RenderTree_OneLevel_ShowsOnlyChildren()
    {
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderTree(CreateDeepTree()));

        Assert.Contains("Users/", output);
        Assert.DoesNotContain("me/", output);
    }

    [Fact]
    public void RenderTree_ThreeLevels_IndentsEachLevel()
    {
        var renderer = new Renderer(new RenderOptions(NoColor: true, Levels: 3), _io);

        var output = CaptureConsole(() => renderer.RenderTree(CreateDeepTree()));

        var users = NameColumn(output, "Users/");
        var me = NameColumn(output, "me/");
        var appData = NameColumn(output, "AppData/");
        Assert.StartsWith("  [ 1]", users); // only level 1 rows have drill-down numbers
        Assert.StartsWith("      ", me);
        Assert.Equal(users.IndexOf("Users/") + 2, me.IndexOf("me/"));
        Assert.Equal(me.IndexOf("me/") + 2, appData.IndexOf("AppData/"));
        Assert.Contains("100.0%", appData); // percent of its parent
        Assert.DoesNotContain("tiny/", output); // under --min-size
    }

    [Fact]
    public void RenderTree_TwoLevels_StopsAtTheSecondLevel()
    {
        var renderer = new Renderer(new RenderOptions(NoColor: true, Levels: 2), _io);

        var output = CaptureConsole(() => renderer.RenderTree(CreateDeepTree()));

        Assert.Contains("me/", output);
        Assert.DoesNotContain("AppData/", output);
    }

    [Fact]
    public void RenderTree_DeeperLevels_NameUnreadableFolders()
    {
        var renderer = new Renderer(new RenderOptions(NoColor: true, Levels: 2), _io);

        var output = CaptureConsole(() => renderer.RenderTree(CreateDeepTree()));

        var locked = NameColumn(output, "locked/ (access denied)");
        Assert.Contains("?", locked);
        Assert.Equal(NameColumn(output, "me/").IndexOf("me/"), locked.IndexOf("locked/"));
    }

    [Fact]
    public void RenderTree_DeeperLevels_ShowAtMostTenRowsAndTheRest()
    {
        var children = Enumerable.Range(0, 15)
            .Select(i => new TreeNode { Name = $"dir{i:00}", FullPath = $"R/big/dir{i:00}", IsDirectory = true, OwnSize = 2_000_000 + i })
            .ToList();
        var big = new TreeNode { Name = "big", FullPath = "R/big", IsDirectory = true, Children = children };
        var root = new TreeNode { Name = "R", FullPath = "R", IsDirectory = true, Children = [big] };
        root.ComputeTotals();
        root.SortBySize();
        var renderer = new Renderer(new RenderOptions(NoColor: true, Levels: 2), _io);

        var output = CaptureConsole(() => renderer.RenderTree(root));

        Assert.Equal(10, output.Split('\n').Count(l => l.Contains("dir") && l.TrimEnd().EndsWith("/")));
        Assert.Contains("[5 more items]", output);
    }
    [Fact]
    public void RenderSuggestions_TotalsByKindAndLabelsEachKind()
    {
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);
        List<CleanupSuggestion> suggestions =
        [
            new("node_modules", "Delete node_modules", 3L * 1024 * 1024 * 1024, "npx npkill"),
            new("NuGet Cache", "Clear the NuGet cache", 1L * 1024 * 1024 * 1024, "dotnet nuget locals all --clear"),
            new("Python Virtual Envs", "Remove unused venvs", 2L * 1024 * 1024 * 1024, "") { Kind = WasterKind.Review },
            new("Docker", "Prune and compact Docker", 50L * 1024 * 1024 * 1024, "docker system prune") { Kind = WasterKind.Info },
        ];

        var output = CaptureConsole(() => renderer.RenderSuggestions(suggestions));

        Assert.Contains("Safe to reclaim: 4.00 GB  |  Needs review: 2.00 GB  |  Shown for context: 50.00 GB", output);
        Assert.Contains("3. (needs review) Remove unused venvs", output);
        Assert.Contains("4. (for context) Prune and compact Docker", output);
        Assert.Contains("Size: 50.00 GB", output);
        Assert.DoesNotContain("Potential savings: 50.00 GB", output);
    }

    [Fact]
    public void RenderSuggestions_OnlyReclaimable_ShowsOneTotal()
    {
        var renderer = new Renderer(new RenderOptions(NoColor: true), _io);

        var output = CaptureConsole(() => renderer.RenderSuggestions([new("node_modules", "Delete node_modules", 100 * 1024 * 1024, "npx npkill")]));

        Assert.Contains("    Safe to reclaim: 100.0 MB" + Environment.NewLine, output);
        Assert.DoesNotContain("(needs review)", output);
    }
}
