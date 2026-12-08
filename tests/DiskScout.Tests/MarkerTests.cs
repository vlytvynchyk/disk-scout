namespace DiskScout.Tests;

public class MarkerTests
{
    [Theory]
    [InlineData("pyvenv.cfg", FolderMarkers.PyVenvCfg)]
    [InlineData("CACHEDIR.TAG", FolderMarkers.CacheDirTag)]
    [InlineData("App.csproj", FolderMarkers.DotNetProject)]
    [InlineData("Lib.FSPROJ", FolderMarkers.DotNetProject)]
    [InlineData("Old.vbproj", FolderMarkers.DotNetProject)]
    [InlineData("Cargo.toml", FolderMarkers.CargoToml)]
    [InlineData("package.json", FolderMarkers.PackageJson)]
    [InlineData("build.gradle", FolderMarkers.GradleBuild)]
    [InlineData("build.gradle.kts", FolderMarkers.GradleBuild)]
    [InlineData(".git", FolderMarkers.GitFile)]
    [InlineData("cachedir.tag", FolderMarkers.None)] // the spec names it in capitals
    [InlineData("package-lock.json", FolderMarkers.None)]
    [InlineData("App.csproj.user", FolderMarkers.None)]
    [InlineData("readme.md", FolderMarkers.None)]
    public void FromFileName(string name, FolderMarkers marker)
    {
        Assert.Equal(marker, FolderMarkerNames.FromFileName(name));
    }

    [Fact]
    public void AddMarkers_Accumulates()
    {
        var node = new TreeNode();

        node.AddMarkers(FolderMarkers.CargoToml);
        node.AddMarkers(FolderMarkers.None);
        node.AddMarkers(FolderMarkers.PackageJson);

        Assert.Equal(FolderMarkers.CargoToml | FolderMarkers.PackageJson, node.Markers);
    }

    [Fact]
    public void ComputeTotals_SetsParents()
    {
        var file = new TreeNode { Name = "a.iso", FullPath = "/r/a/a.iso", OwnSize = 1, TotalSize = 1 };
        var a = new TreeNode { Name = "a", FullPath = "/r/a", IsDirectory = true, Children = [file] };
        var root = new TreeNode { Name = "r", FullPath = "/r", IsDirectory = true, Children = [a] };

        root.ComputeTotals();

        Assert.Null(root.Parent);
        Assert.Same(root, a.Parent);
        Assert.Same(a, file.Parent);
    }

    [Fact]
    public async Task Scan_RecordsMarkersOfEachFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "diskscout-markers-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            void Touch(params string[] parts)
            {
                var path = Path.Combine([dir, .. parts]);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "x");
            }
            Touch("app", "App.csproj");
            Touch("app", "bin", "App.dll");
            Touch("venv-a3", "pyvenv.cfg");
            Touch("worktree", ".git");
            Touch("deep", "level1", "Cargo.toml"); // below --depth 1: no node, so no markers

            var root = await new Scanner(new ScanOptions(MaxDepth: 1)).ScanAsync(dir);
            TreeNode Child(string name) => root.Children.Single(c => c.Name == name);

            Assert.Equal(FolderMarkers.DotNetProject, Child("app").Markers);
            Assert.Equal(FolderMarkers.PyVenvCfg, Child("venv-a3").Markers);
            Assert.Equal(FolderMarkers.GitFile, Child("worktree").Markers);
            Assert.Equal(FolderMarkers.None, Child("deep").Markers);
            Assert.Same(root, Child("app").Parent);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static TreeNode Dir(string path, FolderMarkers markers, params TreeNode[] children) => new()
    {
        Name = path[(path.LastIndexOf('/') + 1)..],
        FullPath = path,
        IsDirectory = true,
        OwnSize = 60_000_000,
        Markers = markers,
        Children = [.. children],
    };

    private static List<SpaceWaster> Analyze(TreeNode root)
    {
        root.ComputeTotals();
        return new SpaceAnalyzer().Analyze(root).SpaceWasters;
    }

    [Fact]
    public void DotNetBuildOutput_NeedsAProjectFileNextToIt()
    {
        var wasters = Analyze(Dir("/src", FolderMarkers.None,
            Dir("/src/App", FolderMarkers.DotNetProject,
                Dir("/src/App/bin", FolderMarkers.None),
                Dir("/src/App/obj", FolderMarkers.None)),
            Dir("/src/tools", FolderMarkers.None,
                Dir("/src/tools/bin", FolderMarkers.None)))); // look-alike: no project here

        Assert.Equal(["/src/App/bin", "/src/App/obj"],
            wasters.Where(w => w.Category == ".NET Build Output").Select(w => w.Path).Order());
    }

    [Fact]
    public void RustBuildOutput_NeedsCargoTomlNextToIt()
    {
        var wasters = Analyze(Dir("/src", FolderMarkers.None,
            Dir("/src/crate", FolderMarkers.CargoToml,
                Dir("/src/crate/target", FolderMarkers.None)),
            Dir("/src/web", FolderMarkers.PackageJson,
                Dir("/src/web/target", FolderMarkers.None)))); // look-alike: not a Rust project

        Assert.Equal("/src/crate/target", Assert.Single(wasters, w => w.Category == "Rust Build Output").Path);
    }

    [Fact]
    public void DotNetBuildOutput_ScannedFolderItself_HasNoParentToAsk()
    {
        Assert.Empty(Analyze(Dir("/src/App/bin", FolderMarkers.None)));
    }
}
