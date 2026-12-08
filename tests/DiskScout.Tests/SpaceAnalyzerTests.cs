namespace DiskScout.Tests;

public class SpaceAnalyzerTests
{
    [Fact]
    public void Analyze_DetectsNodeModules()
    {
        var root = new TreeNode
        {
            Name = "project",
            FullPath = "/project",
            IsDirectory = true,
            Children =
            [
                new TreeNode
                {
                    Name = "node_modules",
                    FullPath = "/project/node_modules",
                    IsDirectory = true,
                    TotalSize = 500_000_000
                }
            ]
        };
        root.ComputeTotals();

        var analyzer = new SpaceAnalyzer();
        var result = analyzer.Analyze(root);

        Assert.Contains(result.SpaceWasters, w => w.Category == "node_modules");
    }

    [Fact]
    public void Analyze_DetectsPythonVenv()
    {
        var root = new TreeNode
        {
            Name = "project",
            FullPath = "/project",
            IsDirectory = true,
            Children =
            [
                new TreeNode
                {
                    Name = ".venv",
                    FullPath = "/project/.venv",
                    IsDirectory = true,
                    Markers = FolderMarkers.PyVenvCfg,
                    TotalSize = 200_000_000
                }
            ]
        };
        root.ComputeTotals();

        var analyzer = new SpaceAnalyzer();
        var result = analyzer.Analyze(root);

        Assert.Contains(result.SpaceWasters, w => w.Category == "Python Virtual Envs");
    }

    [Fact]
    public void Analyze_TracksLargestFiles()
    {
        var root = new TreeNode
        {
            Name = "root",
            FullPath = "/root",
            IsDirectory = true,
            Children =
            [
                new TreeNode { Name = "big.zip", FullPath = "/root/big.zip", TotalSize = 1_000_000_000 },
                new TreeNode { Name = "small.txt", FullPath = "/root/small.txt", TotalSize = 100 },
                new TreeNode { Name = "medium.iso", FullPath = "/root/medium.iso", TotalSize = 500_000_000 }
            ]
        };
        root.ComputeTotals();

        var analyzer = new SpaceAnalyzer(topFilesCount: 2);
        var result = analyzer.Analyze(root);

        Assert.Equal(2, result.LargestFiles.Count);
        Assert.Equal("big.zip", Path.GetFileName(result.LargestFiles[0].Path));
        Assert.Equal("medium.iso", Path.GetFileName(result.LargestFiles[1].Path));
    }

    [Fact]
    public void Analyze_FileTypeDistribution_FromRoot()
    {
        var root = new TreeNode
        {
            Name = "root",
            FullPath = "/root",
            IsDirectory = true,
            FilesByExtension = new(StringComparer.OrdinalIgnoreCase)
            {
                [".dll"] = 5_000_000_000,
                [".txt"] = 1_000_000
            }
        };

        var analyzer = new SpaceAnalyzer();
        var result = analyzer.Analyze(root);

        Assert.True(result.FileTypeDistribution.Count >= 2);
        Assert.True(result.FileTypeDistribution.First().Value >= result.FileTypeDistribution.Last().Value);
    }

    [Fact]
    public void Analyze_GeneratesSuggestions_AboveThreshold()
    {
        var nodeModules = new TreeNode
        {
            Name = "node_modules",
            FullPath = "/project/node_modules",
            IsDirectory = true,
            OwnSize = 500_000_000
        };
        var root = new TreeNode
        {
            Name = "project",
            FullPath = "/project",
            IsDirectory = true,
            Children = [nodeModules]
        };
        root.ComputeTotals();

        var analyzer = new SpaceAnalyzer();
        var result = analyzer.Analyze(root);

        Assert.Contains(result.Suggestions, s => s.Category == "node_modules");
        Assert.All(result.Suggestions, s => Assert.True(s.PotentialSavings >= 50 * 1024 * 1024));
    }

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Local\Packages\CanonicalGroupLimited.Ubuntu_79rhkp1fndgsc\LocalState")]
    [InlineData(@"D:\WSL\Debian")] // wsl --import / custom install location
    public void Analyze_DetectsWslDisk_WhereverItLives(string folder)
    {
        var root = DirNode(folder, FileNode(folder + @"\ext4.vhdx", 120 * GB));

        var result = AnalyzeTree(root);

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("WSL", waster.Category);
        Assert.Equal(120 * GB, waster.Size);
        Assert.Contains(result.Suggestions, s => s.Category == "WSL" && s.Command.Contains("compact vdisk"));
    }

    [Fact]
    public void Analyze_DockerFolder_ClaimsItsVirtualDisks()
    {
        const string docker = @"C:\Users\u\AppData\Local\Docker";
        var root = DirNode(docker,
            DirNode(docker + @"\wsl",
                DirNode(docker + @"\wsl\disk", FileNode(docker + @"\wsl\disk\docker_data.vhdx", 128 * GB)),
                DirNode(docker + @"\wsl\data", FileNode(docker + @"\wsl\data\ext4.vhdx", 10 * GB))));

        var result = AnalyzeTree(root);

        // The old-layout ext4.vhdx inside the Docker folder is Docker's, not a WSL distro's.
        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("Docker", waster.Category);
        Assert.Equal(138 * GB, waster.Size);

        var suggestion = Assert.Single(result.Suggestions);
        if (OperatingSystem.IsWindows())
            Assert.Contains("compact vdisk", suggestion.Command);
    }

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Roaming\Python\Python314\site-packages\docker")]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\resources\app\extensions\docker")]
    public void Analyze_FoldersMerelyNamedDocker_AreNotDockerData(string path)
    {
        var result = AnalyzeTree(SizedDir(path, 100_000_000));

        Assert.DoesNotContain(result.SpaceWasters, w => w.Category == "Docker");
    }

    [Fact]
    public void Analyze_WastersAndSuggestions_CarryTheRuleIdAndKind()
    {
        var result = AnalyzeTree(SizedDir(@"C:\ProgramData\Docker", 2_000_000_000));

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("docker", waster.RuleId);
        Assert.Equal(WasterKind.Info, waster.Kind);
        var suggestion = Assert.Single(result.Suggestions);
        Assert.Equal("docker", suggestion.RuleId);
        Assert.Equal(WasterKind.Info, suggestion.Kind);
        Assert.True(suggestion.RequiresAdmin);
    }

    [Theory]
    [InlineData("git-repositories", WasterKind.Info)]
    [InlineData("docker", WasterKind.Info)]
    [InlineData("wsl", WasterKind.Info)]
    [InlineData("python-virtual-envs", WasterKind.Review)]
    [InlineData("hibernation-file", WasterKind.Review)]
    [InlineData("windows-upgrade-leftovers", WasterKind.Review)]
    [InlineData("recycle-bin", WasterKind.Review)]
    [InlineData("node-modules", WasterKind.Reclaimable)]
    [InlineData("nuget-packages", WasterKind.Reclaimable)]
    [InlineData("nuget-http-cache", WasterKind.Reclaimable)]
    [InlineData("temp-files", WasterKind.Reclaimable)]
    public void DefaultRules_HaveTheirKind(string ruleId, WasterKind kind)
    {
        Assert.Equal(kind, Assert.Single(SpaceAnalyzer.DefaultRules, r => r.Id == ruleId).Kind);
    }

    [Fact]
    public void DefaultRules_HaveUniqueIds()
    {
        var ids = SpaceAnalyzer.DefaultRules.Select(r => r.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Roaming\Docker")]
    [InlineData(@"C:\ProgramData\Docker")]
    public void Analyze_DetectsDockerDataFolders(string path)
    {
        var result = AnalyzeTree(SizedDir(path, 100_000_000));

        Assert.Equal("Docker", Assert.Single(result.SpaceWasters).Category);
    }

    [Fact]
    public void Analyze_DetectsHibernationFile()
    {
        var root = DirNode(@"C:\",
            FileNode(@"C:\hiberfil.sys", 27 * GB),
            FileNode(@"C:\pagefile.sys", 4 * GB)); // the page file is not waste

        var result = AnalyzeTree(root);

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("Hibernation File", waster.Category);
        Assert.Equal(27 * GB, waster.Size);
        Assert.Contains("powercfg /h off", Assert.Single(result.Suggestions).Command);
    }

    [Fact]
    public void Analyze_DirectoryRules_IgnoreFiles()
    {
        var root = DirNode("/data",
            FileNode("/data/node_modules", 200_000_000),
            FileNode("/data/venv", 200_000_000));

        var result = AnalyzeTree(root);

        Assert.Empty(result.SpaceWasters);
    }

    [Fact]
    public void Analyze_FileRules_IgnoreDirectories()
    {
        var root = DirNode("/data",
            SizedDir("/data/hiberfil.sys", 200_000_000),
            SizedDir("/data/ext4.vhdx", 200_000_000));

        var result = AnalyzeTree(root);

        Assert.Empty(result.SpaceWasters);
    }

    [Fact]
    public void Analyze_NestedNodeModules_CountedOnce()
    {
        var root = DirNode("/project",
            SizedDir("/project/node_modules", 300_000_000,
                DirNode("/project/node_modules/pkg",
                    SizedDir("/project/node_modules/pkg/node_modules", 200_000_000))));

        var result = AnalyzeTree(root);

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("/project/node_modules", waster.Path);
        Assert.Equal(500_000_000, waster.Size);
        Assert.Equal(500_000_000, Assert.Single(result.Suggestions).PotentialSavings);
    }

    [Fact]
    public void Analyze_PycacheInsideVenv_CountsTowardTheVenvOnly()
    {
        var root = DirNode("/project",
            Venv("/project/.venv", 150_000_000,
                DirNode("/project/.venv/lib",
                    SizedDir("/project/.venv/lib/__pycache__", 60_000_000))),
            SizedDir("/project/__pycache__", 70_000_000));

        var result = AnalyzeTree(root);

        Assert.Equal("/project/.venv", Assert.Single(result.SpaceWasters, w => w.Category == "Python Virtual Envs").Path);
        Assert.Equal("/project/__pycache__", Assert.Single(result.SpaceWasters, w => w.Category == "Python Cache").Path);
    }

    [Fact]
    public void Analyze_NodeMatchingSeveralRules_ReportedOnceUnderTheFirst()
    {
        var root = DirNode("/r", SizedDir("/r/x", 100_000_000));
        root.ComputeTotals();

        var analyzer = new SpaceAnalyzer(rules: [new NameRule("First", "x"), new NameRule("Second", "x")]);
        var result = analyzer.Analyze(root);

        Assert.Equal("First", Assert.Single(result.SpaceWasters).Category);
    }

    [Fact]
    public void Analyze_DetectsWindowsUpgradeLeftovers()
    {
        var root = DirNode(@"C:\",
            SizedDir(@"C:\Windows.old", 20 * GB),
            SizedDir(@"C:\$Windows.~BT", 3 * GB),
            SizedDir(@"C:\Windows", 30 * GB));

        var result = AnalyzeTree(root);

        Assert.Equal(2, result.SpaceWasters.Count);
        Assert.All(result.SpaceWasters, w => Assert.Equal("Windows Upgrade Leftovers", w.Category));
        Assert.Equal(23 * GB, Assert.Single(result.Suggestions).PotentialSavings);
    }

    [Fact]
    public void Analyze_DetectsCrashDumps()
    {
        var root = DirNode(@"C:\",
            DirNode(@"C:\Windows",
                FileNode(@"C:\Windows\MEMORY.DMP", 2 * GB),
                SizedDir(@"C:\Windows\Minidump", 300_000_000)),
            DirNode(@"C:\Users\u\AppData\Local",
                SizedDir(@"C:\Users\u\AppData\Local\CrashDumps", 500_000_000)),
            DirNode(@"C:\src\crashpad",
                SizedDir(@"C:\src\crashpad\minidump", 100_000_000))); // source code, not dumps

        var result = AnalyzeTree(root);

        Assert.Equal(3, result.SpaceWasters.Count);
        Assert.All(result.SpaceWasters, w => Assert.Equal("Crash Dumps", w.Category));
        Assert.DoesNotContain(result.SpaceWasters, w => w.Path.Contains("crashpad"));
    }

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Local\npm-cache", "npm Cache")]
    [InlineData("/home/u/.npm", "npm Cache")]
    [InlineData(@"C:\Users\u\AppData\Local\pnpm\store", "pnpm Store")]
    [InlineData("/home/u/.local/share/pnpm/store", "pnpm Store")]
    [InlineData(@"C:\Users\u\AppData\Local\Yarn\Cache", "Yarn Cache")]
    [InlineData("/home/u/.cache/yarn", "Yarn Cache")]
    [InlineData(@"C:\Users\u\AppData\Local\pip\Cache", "pip Cache")]
    [InlineData("/home/u/.cache/pip", "pip Cache")]
    [InlineData("/Users/u/Library/Caches/pip", "pip Cache")]
    [InlineData(@"C:\Users\u\AppData\Local\uv\cache", "uv Cache")]
    [InlineData("/home/u/.cache/uv", "uv Cache")]
    [InlineData(@"C:\Users\u\.gradle\caches", "Gradle Cache")]
    [InlineData(@"C:\Users\u\.m2\repository", "Maven Repository")]
    [InlineData("/home/u/go/pkg/mod", "Go Cache")]
    [InlineData("/home/u/.cache/go-build", "Go Cache")]
    [InlineData("/home/u/.cargo/registry", "Cargo Cache")]
    [InlineData(@"C:\Users\u\AppData\Local\Cypress\Cache", "Cypress Cache")]
    [InlineData(@"C:\Users\u\AppData\Local\ms-playwright", "Playwright Browsers")]
    [InlineData(@"C:\Users\u\AppData\Local\NuGet\v3-cache", "NuGet HTTP Cache")]
    [InlineData("/home/u/.local/share/NuGet/http-cache", "NuGet HTTP Cache")]
    [InlineData(@"C:\Users\u\.nuget\packages", "NuGet Packages")]
    [InlineData("/home/u/.nuget/packages", "NuGet Packages")]
    public void Analyze_DetectsPackageCaches(string path, string category)
    {
        var result = AnalyzeTree(SizedDir(path, 500_000_000));

        Assert.Equal(category, Assert.Single(result.SpaceWasters).Category);
        Assert.Equal(category, Assert.Single(result.Suggestions).Category);
    }

    [Theory]
    [InlineData("/home/u/projects/notpip/Cache")]
    [InlineData("/home/u/projects/my.npm")]
    [InlineData("/home/u/projects/go-builder")]
    [InlineData("/home/u/.m2/repository-backup")]
    [InlineData(@"D:\src\.nuget-old\packages")] // the old rule took any path containing ".nuget"
    [InlineData(@"D:\src\legacy\packages")] // a packages.config solution's packages folder
    public void Analyze_PackageCaches_MatchWholePathSegmentsOnly(string path)
    {
        var result = AnalyzeTree(SizedDir(path, 500_000_000));

        Assert.Empty(result.SpaceWasters);
    }

    private const long GB = 1024L * 1024 * 1024;

    private static string NameOf(string fullPath) => fullPath.TrimEnd('/', '\\').Split('/', '\\')[^1];

    private static TreeNode DirNode(string fullPath, params TreeNode[] children) =>
        SizedDir(fullPath, 0, children);

    private static TreeNode SizedDir(string fullPath, long ownSize, params TreeNode[] children) => new()
    {
        Name = NameOf(fullPath),
        FullPath = fullPath,
        IsDirectory = true,
        OwnSize = ownSize,
        Children = [.. children]
    };

    private static TreeNode Venv(string fullPath, long ownSize, params TreeNode[] children)
    {
        var node = SizedDir(fullPath, ownSize, children);
        node.Markers = FolderMarkers.PyVenvCfg;
        return node;
    }

    [Theory]
    [InlineData("/project/.venv")]
    [InlineData("/work/_ab/venv-a3")] // named however its owner liked
    [InlineData("/home/u/.cache/pypoetry/virtualenvs/app-x1-py3.12")]
    public void Analyze_DetectsVenvsByPyvenvCfg(string path)
    {
        var result = AnalyzeTree(DirNode("/r", Venv(path, 150_000_000)));

        Assert.Equal(path, Assert.Single(result.SpaceWasters, w => w.Category == "Python Virtual Envs").Path);
    }

    [Fact]
    public void Analyze_FolderMerelyNamedVenv_IsNotAVenv()
    {
        var result = AnalyzeTree(DirNode("/r", SizedDir("/r/docs/venv", 150_000_000)));

        Assert.DoesNotContain(result.SpaceWasters, w => w.Category == "Python Virtual Envs");
    }

    [Fact]
    public void Analyze_ToxFolder_CountsItsVenvsOnce()
    {
        var result = AnalyzeTree(DirNode("/p",
            SizedDir("/p/.tox", 0,
                Venv("/p/.tox/py312", 100_000_000),
                Venv("/p/.tox/py313", 100_000_000))));

        var tox = Assert.Single(result.SpaceWasters, w => w.Category == "Python Virtual Envs");
        Assert.Equal("/p/.tox", tox.Path);
        Assert.Equal(200_000_000, tox.Size);
    }

    private static TreeNode Tagged(TreeNode node, FolderMarkers markers = FolderMarkers.CacheDirTag)
    {
        node.Markers |= markers;
        return node;
    }

    [Theory]
    [InlineData("/repo/.pytest_cache")]
    [InlineData("/repo/.mypy_cache")]
    [InlineData("/data/packages/some-tool-cache")]
    public void Analyze_DetectsFoldersTaggedAsCaches(string path)
    {
        var result = AnalyzeTree(DirNode("/r", Tagged(SizedDir(path, 80_000_000))));

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("Tagged Caches", waster.Category);
        Assert.Equal("tagged-caches", waster.RuleId);
    }

    [Fact]
    public void Analyze_CacheNamedFolderWithoutTag_IsNotATaggedCache()
    {
        var result = AnalyzeTree(DirNode("/r", SizedDir("/repo/.pytest_cache", 80_000_000)));

        Assert.Empty(result.SpaceWasters);
    }

    [Fact]
    public void Analyze_TaggedFolder_KeepsItsSpecificCategory()
    {
        var result = AnalyzeTree(DirNode("/r",
            Tagged(DirNode("/r/crate", Tagged(SizedDir("/r/crate/target", 80_000_000))), FolderMarkers.CargoToml),
            Tagged(SizedDir("/home/u/.cache/uv", 80_000_000))));

        Assert.Equal(["Rust Build Output", "uv Cache"], result.SpaceWasters.Select(w => w.Category).Order());
    }

    [Theory]
    [InlineData("/web/app", FolderMarkers.PackageJson, "/web/app/.next", "JavaScript Build Caches")]
    [InlineData("/web/app", FolderMarkers.PackageJson, "/web/app/.turbo", "JavaScript Build Caches")]
    [InlineData("/java/svc", FolderMarkers.GradleBuild, "/java/svc/build", "Gradle Build Output")]
    public void Analyze_DetectsBuildOutputNextToItsProjectFile(string project, FolderMarkers marker, string path, string category)
    {
        var result = AnalyzeTree(DirNode("/r", Tagged(DirNode(project, SizedDir(path, 90_000_000)), marker)));

        Assert.Equal(category, Assert.Single(result.SpaceWasters).Category);
    }

    [Theory]
    [InlineData(".nx")]
    [InlineData(".angular")]
    public void Analyze_DetectsNxAndAngularCaches(string tool)
    {
        var result = AnalyzeTree(DirNode("/r",
            Tagged(DirNode("/web/app", DirNode($"/web/app/{tool}", SizedDir($"/web/app/{tool}/cache", 90_000_000))), FolderMarkers.PackageJson)));

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("JavaScript Build Caches", waster.Category);
        Assert.Equal($"/web/app/{tool}/cache", waster.Path);
    }

    [Theory]
    [InlineData("/docs", FolderMarkers.PackageJson, "build")] // no build.gradle next to it (a Sphinx or CMake build/)
    [InlineData("/notes", FolderMarkers.None, ".next")] // no package.json next to it
    [InlineData("/web/app", FolderMarkers.PackageJson, "cache")] // a cache folder that isn't .nx's or .angular's
    public void Analyze_BuildOutputLookalikes_DontMatch(string parent, FolderMarkers markers, string name)
    {
        var result = AnalyzeTree(DirNode("/r", Tagged(DirNode(parent, SizedDir($"{parent}/{name}", 90_000_000)), markers)));

        Assert.Empty(result.SpaceWasters);
    }

    [Fact]
    public void Analyze_DetectsHugoGeneratedResources()
    {
        var result = AnalyzeTree(DirNode("/site", DirNode("/site/resources", SizedDir("/site/resources/_gen", 90_000_000))));

        Assert.Equal("Hugo Generated Resources", Assert.Single(result.SpaceWasters).Category);
    }

    [Theory]
    [InlineData("C:/ProgramData/Microsoft/Windows/Virtual Hard Disks/build-agent.vhdx", "Virtual machine disk")]
    [InlineData("D:/VMs/test/Virtual Hard Disks/test_8F2A.avhdx", "Hyper-V checkpoint (differencing disk)")]
    [InlineData("/home/u/VirtualBox VMs/ubuntu/ubuntu.vdi", "Virtual machine disk")]
    [InlineData("/var/lib/libvirt/images/debian.qcow2", "Virtual machine disk")]
    [InlineData("D:/vm/win11/win11.vmdk", "Virtual machine disk")]
    public void Analyze_DetectsVirtualMachineDisks(string path, string description)
    {
        var result = AnalyzeTree(DirNode("/r", FileNode(path, 5 * GB)));

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("Virtual Machine Disks", waster.Category);
        Assert.Equal(WasterKind.Review, waster.Kind);
        Assert.Equal(description, waster.Description);
    }

    [Fact]
    public void Analyze_WslAndDockerDisks_KeepTheirOwnCategories()
    {
        var result = AnalyzeTree(DirNode("/r",
            FileNode("D:/WSL/Ubuntu/ext4.vhdx", 20 * GB),
            FileNode("D:/DockerData/DockerDesktopWSL/disk/docker_data.vhdx", 30 * GB),
            DirNode("C:/Users/u/AppData/Local/Docker", FileNode("C:/Users/u/AppData/Local/Docker/wsl/disk/docker_data.vhdx", 40 * GB))));

        Assert.Equal(["Docker", "Docker", "WSL"], result.SpaceWasters.Select(w => w.Category).Order());
        Assert.DoesNotContain(result.SpaceWasters, w => w.Category == "Virtual Machine Disks");
    }

    [Fact]
    public void Analyze_WslSystemDistro_IsWsl()
    {
        var result = AnalyzeTree(DirNode("/r", FileNode("C:/Program Files/WSL/system.vhd", 400_000_000)));

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("WSL", waster.Category);
        Assert.Equal("WSL system distro (part of the WSL install)", waster.Description);
    }

    [Fact]
    public void Analyze_DiskImageInAnAppsPackageData_IsAppDiskImage()
    {
        var path = "C:/Users/u/AppData/Local/Packages/Claude_pzs8sxrjxfjjc/LocalCache/Roaming/Claude/vm_bundles/claudevm.bundle/rootfs.vhdx";

        var result = AnalyzeTree(DirNode("/r", FileNode(path, 9 * GB)));

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("App Disk Images", waster.Category);
        Assert.Equal(WasterKind.Info, waster.Kind);
        Assert.Equal("Disk image of the Claude app", waster.Description);
        Assert.Equal("", Assert.Single(result.Suggestions).Command);
    }

    [Theory]
    [InlineData("C:/Users/u/AppData/Local/Packages/CanonicalGroupLimited.Ubuntu_79rhkp1fndgsc/LocalState/ext4.vhdx", "WSL")] // a Store distro
    [InlineData("D:/Packages/Claude_pzs8sxrjxfjjc/disk.vhdx", "Virtual Machine Disks")] // not under AppData/Local
    [InlineData("C:/Users/u/AppData/Local/Packages/disk.vhdx", "Virtual Machine Disks")] // not inside a package folder
    [InlineData("D:/backup/system.vhd", "Virtual Machine Disks")] // not WSL's
    public void Analyze_AppAndWslDiskLookalikes(string path, string category)
    {
        Assert.Equal(category, Assert.Single(AnalyzeTree(DirNode("/r", FileNode(path, 5 * GB))).SpaceWasters).Category);
    }

    [Theory]
    [InlineData("D:/notes/disk-layout.vhdx.txt")]
    [InlineData("D:/iso/setup.vhdx.zip")]
    public void Analyze_VirtualDiskLookalikes_DontMatch(string path)
    {
        Assert.Empty(AnalyzeTree(DirNode("/r", FileNode(path, 5 * GB))).SpaceWasters);
    }

    [Theory]
    [InlineData("D:/debug/app_231204_1530.dmp", "Memory dump")]
    [InlineData("C:/Windows/MEMORY.DMP", "Kernel memory dump")]
    [InlineData("D:/support/case-123/lsass.DMP", "Memory dump")]
    public void Analyze_DetectsDumpFilesAnywhere(string path, string description)
    {
        var waster = Assert.Single(AnalyzeTree(DirNode("/r", FileNode(path, 2 * GB))).SpaceWasters);

        Assert.Equal("Crash Dumps", waster.Category);
        Assert.Equal(description, waster.Description);
    }

    [Fact]
    public void Analyze_DumpLookalikes_DontMatch()
    {
        var result = AnalyzeTree(DirNode("/r",
            FileNode("D:/data/export.dmp.gz", 2 * GB),
            SizedDir("D:/data/folder.dmp", 2 * GB))); // a folder, not a dump file

        Assert.Empty(result.SpaceWasters);
    }

    [Fact]
    public void Analyze_VisualStudioCache_LeavesOutTheInstallersOwnFolders()
    {
        const string packages = "C:/ProgramData/Microsoft/VisualStudio/Packages";
        var result = AnalyzeTree(DirNode("C:/ProgramData",
            DirNode(packages,
                SizedDir($"{packages}/_Instances", 50_000_000),
                SizedDir($"{packages}/_bootstrapper", 20_000_000),
                SizedDir($"{packages}/Microsoft.VisualStudio.Workload.ManagedDesktop,version=17.12", 3 * GB),
                SizedDir($"{packages}/Win11SDK_10.0.26100,version=10.0.26100.1", 2 * GB))));

        var waster = Assert.Single(result.SpaceWasters);
        Assert.Equal("Visual Studio Installer Cache", waster.Category);
        Assert.Equal(5 * GB, waster.Size);
        Assert.Equal(WasterKind.Review, waster.Kind);
        Assert.Contains("_Instances", Assert.Single(result.Suggestions).Command);
    }

    [Fact]
    public void Analyze_OtherPackagesFolders_AreNotTheVisualStudioCache()
    {
        var result = AnalyzeTree(DirNode("/r", SizedDir("C:/Users/u/AppData/Local/Microsoft/VisualStudio/Packages", 2 * GB)));

        Assert.Empty(result.SpaceWasters);
    }

    [Theory]
    [InlineData("C:/Users/u/AppData/Local/Android/Sdk/system-images", "Android SDK Images")]
    [InlineData("/home/u/Android/Sdk/emulator", "Android SDK Images")]
    [InlineData("/Users/u/Library/Android/sdk/system-images", "Android SDK Images")]
    [InlineData("C:/Users/u/AppData/Local/Arduino15/packages", "Arduino Cores")]
    [InlineData("/home/u/.arduino15/packages", "Arduino Cores")]
    [InlineData("C:/Users/u/AppData/Roaming/nvm", "nvm Node Versions")]
    [InlineData("/home/u/.nvm/versions", "nvm Node Versions")]
    [InlineData("C:/Users/u/AppData/Local/AzureFunctionsTools/Releases", "Azure Functions Core Tools")]
    public void Analyze_DetectsToolchains(string path, string category)
    {
        var waster = Assert.Single(AnalyzeTree(DirNode("/r", SizedDir(path, 3 * GB))).SpaceWasters);

        Assert.Equal(category, waster.Category);
        Assert.Equal(WasterKind.Review, waster.Kind);
    }

    [Theory]
    [InlineData("/home/u/src/android/sdk-samples/system-images")] // not under Android/Sdk
    [InlineData("/home/u/src/arduino-packages")]
    [InlineData("/home/u/src/nvm")] // nvm's own source, not ~/.nvm/versions
    public void Analyze_ToolchainLookalikes_DontMatch(string path)
    {
        Assert.Empty(AnalyzeTree(DirNode("/r", SizedDir(path, 3 * GB))).SpaceWasters);
    }

    [Fact]
    public void Analyze_Temp_CarvesOutClaudeCodeData()
    {
        const string temp = "C:/Users/u/AppData/Local/Temp";
        var result = AnalyzeTree(DirNode("C:/Users/u/AppData/Local",
            SizedDir(temp, 1 * GB,
                SizedDir($"{temp}/claude", 2 * GB),
                SizedDir($"{temp}/msdt-logs", 500_000_000))));

        var tempWaster = Assert.Single(result.SpaceWasters, w => w.Category == "Temp Files");
        Assert.Equal(1 * GB + 500_000_000, tempWaster.Size);
        var claude = Assert.Single(result.SpaceWasters, w => w.Category == "Claude Code Data");
        Assert.Equal($"{temp}/claude", claude.Path);
        Assert.Equal(WasterKind.Info, claude.Kind);

        var command = result.Suggestions.Single(s => s.Category == "Temp Files").Command;
        Assert.DoesNotContain("cleanmgr", command);
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("-notin 'claude'", command);
            Assert.Contains("AddDays(-7)", command);
        }
        else
        {
            Assert.Contains("! -name claude", command);
        }
        Assert.False(result.Suggestions.Single(s => s.Category == "Temp Files").RequiresAdmin);
    }

    [Theory]
    [InlineData("C:/Users/u/AppData/Local/Temp")]
    [InlineData("C:/Windows/Temp")]
    [InlineData("/tmp")]
    public void Analyze_DetectsTempFolders(string path)
    {
        Assert.Equal("Temp Files", Assert.Single(AnalyzeTree(DirNode("/r", SizedDir(path, 1 * GB))).SpaceWasters).Category);
    }

    [Fact]
    public void Analyze_ProcessTempFolder_IsTempFiles()
    {
        var temp = Path.GetTempPath().TrimEnd('/', '\\');

        Assert.Equal("Temp Files", Assert.Single(AnalyzeTree(DirNode("/r", SizedDir(temp, 1 * GB))).SpaceWasters).Category);
    }

    [Fact]
    public void Analyze_ManyFolders_StaysFast()
    {
        // Every folder is offered to every rule: a rule that asks the OS something per folder (as
        // the Temp rule once did) turns a 20-second scan into minutes.
        var folders = Enumerable.Range(0, 50_000).Select(i => SizedDir($"C:/src/project{i}", 1024)).ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();

        AnalyzeTree(DirNode("C:/src", folders));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"50,000 folders took {clock.Elapsed.TotalSeconds:F1} s");
    }

    [Theory]
    [InlineData("D:/build/Temp")] // a project's own Temp folder
    [InlineData("/home/u/tmp")]
    public void Analyze_TempLookalikes_DontMatch(string path)
    {
        Assert.Empty(AnalyzeTree(DirNode("/r", SizedDir(path, 1 * GB))).SpaceWasters);
    }

    [Fact]
    public void Analyze_ClaudeFolderOutsideTemp_IsNotClaudeCodeData()
    {
        var result = AnalyzeTree(DirNode("/home/u/src", SizedDir("/home/u/src/claude", 1 * GB)));

        Assert.Empty(result.SpaceWasters);
    }

    [Fact]
    public void Docker_Suggestion_PrunesThenLetsDockerDesktopCompact()
    {
        var command = new Rules.DockerRule().CreateSuggestion(10 * GB).Command;

        var df = command.IndexOf("docker system df");
        var prune = command.IndexOf("docker system prune -a");
        Assert.True(df >= 0 && prune > df, "docker system df, then prune");
        if (OperatingSystem.IsWindows())
        {
            var quit = command.IndexOf("quit Docker Desktop: since 4.34");
            var compact = command.IndexOf("compact vdisk");
            Assert.True(quit > prune && compact > quit, "quit (Docker Desktop compacts), and diskpart only as the fallback");
        }
    }

    [Fact]
    public void DotNetBuildOutput_Suggestion_DeletesTheFoldersAndPointsToOlderThan()
    {
        var suggestion = new Rules.DotNetBuildOutputRule().CreateSuggestion(10 * GB);

        Assert.Contains(OperatingSystem.IsWindows() ? "Remove-Item -Recurse -Force bin, obj" : "rm -rf bin obj", suggestion.Command);
        Assert.Contains("--category dotnet-build-output --older-than 3m", suggestion.Command);
        Assert.DoesNotContain(": dotnet clean", suggestion.Command);
    }

    private static TreeNode FileNode(string fullPath, long size) => new()
    {
        Name = NameOf(fullPath),
        FullPath = fullPath,
        OwnSize = size,
        TotalSize = size
    };

    private static AnalysisResult AnalyzeTree(TreeNode root)
    {
        root.ComputeTotals();
        return new SpaceAnalyzer().Analyze(root);
    }

    private sealed class NameRule(string category, string name) : ISpaceWasterRule
    {
        public string Category => category;
        public bool Matches(TreeNode node) => node.Name == name;
        public string GetDescription(TreeNode node) => category;
        public CleanupSuggestion CreateSuggestion(long totalSize) => new(category, category, totalSize, "");
    }

    [Fact]
    public void Analyze_CustomRules_OnlyAppliesProvided()
    {
        var root = new TreeNode
        {
            Name = "project",
            FullPath = "/project",
            IsDirectory = true,
            Children =
            [
                new TreeNode
                {
                    Name = "node_modules",
                    FullPath = "/project/node_modules",
                    IsDirectory = true,
                    OwnSize = 500_000_000
                },
                new TreeNode
                {
                    Name = ".venv",
                    FullPath = "/project/.venv",
                    IsDirectory = true,
                    Markers = FolderMarkers.PyVenvCfg,
                    OwnSize = 200_000_000
                }
            ]
        };
        root.ComputeTotals();

        // Only inject the venv rule — node_modules should be ignored
        var analyzer = new SpaceAnalyzer(rules: [new Rules.PythonVenvRule()]);
        var result = analyzer.Analyze(root);

        Assert.Single(result.SpaceWasters);
        Assert.Equal("Python Virtual Envs", result.SpaceWasters[0].Category);
    }

    [Fact]
    public void Analyze_SkipsAccessDeniedNodes()
    {
        var root = new TreeNode
        {
            Name = "root",
            FullPath = "/root",
            IsDirectory = true,
            Children =
            [
                new TreeNode
                {
                    Name = "restricted",
                    FullPath = "/root/restricted",
                    IsDirectory = true,
                    AccessDenied = true,
                    TotalSize = 0
                }
            ]
        };
        root.ComputeTotals();

        var analyzer = new SpaceAnalyzer();
        var result = analyzer.Analyze(root);

        Assert.Empty(result.SpaceWasters);
    }
}
