using System.Security.AccessControl;
using System.Security.Principal;

namespace DiskScout.Tests;

public class CoverageTests
{
    private static readonly DriveSnapshot Drive = new("C:\\", "NTFS", TotalBytes: 1000, FreeBytes: 80);

    [Fact]
    public void Compute_DriveRoot_ReportsGapBetweenUsedAndScanned()
    {
        var c = Coverage.Compute(710, ["C:\\System Volume Information"], Drive, isDriveRoot: true, elevated: false);

        Assert.Equal(920, c.UsedBytes);
        Assert.Equal(210, c.UnaccountedBytes);
        Assert.False(c.IsComplete);
    }

    [Fact]
    public void Compute_Subfolder_HasNoGap()
    {
        var c = Coverage.Compute(710, [], Drive, isDriveRoot: false, elevated: false);

        Assert.Null(c.UsedBytes);
        Assert.Null(c.UnaccountedBytes);
        Assert.True(c.IsComplete);
    }

    [Fact]
    public void Compute_NoDrive_HasNoGap()
    {
        var c = Coverage.Compute(710, [], drive: null, isDriveRoot: true, elevated: false);

        Assert.Null(c.UnaccountedBytes);
    }

    [Fact]
    public void IsDriveRoot_RootAndSubfolder()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        Assert.True(Coverage.IsDriveRoot(root));
        Assert.False(Coverage.IsDriveRoot(Path.GetTempPath()));
    }

    [Fact]
    public void Render_Gap_AndUnreadableFolders_WithAdminHint()
    {
        var output = Render(new CoverageReport(710L << 30, 920L << 30, 210L << 30,
            ["C:\\a", "C:\\b", "C:\\c", "C:\\d", "C:\\e"], Elevated: false));

        Assert.Contains("Scanned 710.00 GB of 920.00 GB used", output);
        Assert.Contains("210.00 GB is not in this scan", output);
        Assert.Contains("5 folders couldn't be read", output);
        Assert.Contains("C:\\a, C:\\b, C:\\c and 2 more", output);
        Assert.Contains(OperatingSystem.IsWindows() ? "Run as Administrator" : "Run with sudo", output);
    }

    [Fact]
    public void Render_Elevated_HasNoAdminHint()
    {
        var output = Render(new CoverageReport(10, null, null, ["C:\\a"], Elevated: true));

        Assert.Contains("1 folder couldn't be read", output);
        Assert.DoesNotContain("Administrator", output);
        Assert.DoesNotContain("sudo", output);
    }

    [Fact]
    public void Render_ScannedMoreThanUsed_ExplainsSharedSpace()
    {
        var output = Render(new CoverageReport(200, 196, -4, [], Elevated: false));

        Assert.Contains("more than the", output);
        Assert.Contains("block-cloned", output);
        Assert.DoesNotContain("not in this scan", output);
    }

    [Fact]
    public void Render_CompleteSubfolderScan_PrintsNothing()
    {
        Assert.Equal("", Render(new CoverageReport(10, null, null, [], Elevated: false)));
    }

    [Fact]
    public void RenderTree_NamesUnreadableChildren()
    {
        var root = new TreeNode
        {
            Name = "C:\\", FullPath = "C:\\", IsDirectory = true,
            Children =
            [
                new TreeNode { Name = "big", FullPath = "C:\\big", IsDirectory = true, OwnSize = 50_000_000 },
                new TreeNode { Name = "System Volume Information", FullPath = "C:\\System Volume Information", IsDirectory = true, AccessDenied = true },
            ]
        };
        root.ComputeTotals();
        var output = new StringWriter();

        new Renderer(new RenderOptions(NoColor: true), TestIO.Redirected(output)).RenderTree(root);

        Assert.Contains("Couldn't read (size unknown): System Volume Information/", output.ToString());
    }

    [Fact]
    public async Task Scan_DeniedFolder_IsMarkedAndListed()
    {
        if (!OperatingSystem.IsWindows()) return; // the deny ACL below is Windows-only

        var dir = Path.Combine(Path.GetTempPath(), "diskscout-denied-" + Guid.NewGuid().ToString("N")[..8]);
        var locked = Path.Combine(dir, "locked");
        Directory.CreateDirectory(locked);
        File.WriteAllBytes(Path.Combine(locked, "secret.bin"), new byte[1000]);
        File.WriteAllBytes(Path.Combine(dir, "open.bin"), new byte[10]);

        var info = new DirectoryInfo(locked);
        var security = info.GetAccessControl();
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        security.AddAccessRule(deny);
        info.SetAccessControl(security);
        try
        {
            foreach (var depth in new[] { 50, 0 }) // a full scan, and a summarized one (--depth 0)
            {
                var scanner = new Scanner(new ScanOptions(MaxDepth: depth));
                var root = await scanner.ScanAsync(dir);

                var node = Assert.Single(root.Children, c => c.Name == "locked");
                Assert.True(node.AccessDenied, $"depth {depth}");
                Assert.Equal(10, root.TotalSize);
                Assert.Equal([locked], scanner.UnreadableFolders);
            }
        }
        finally
        {
            security.RemoveAccessRule(deny);
            info.SetAccessControl(security);
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData(FileAttributes.Archive, false)]
    [InlineData(FileAttributes.Archive | FileAttributes.ReparsePoint | FileAttributes.SparseFile, false)] // hydrated
    [InlineData(FileAttributes.Archive | FileAttributes.Offline, true)]
    [InlineData(FileAttributes.Archive | FileAttributes.ReparsePoint | (FileAttributes)0x00400000, true)] // recall on data access
    public void IsCloudOnly_RecognisesPlaceholders(FileAttributes attributes, bool expected)
    {
        Assert.Equal(expected, Scanner.IsCloudOnly(attributes));
    }

    [Fact]
    public async Task Scan_CloudOnlyFile_IsCountedApart()
    {
        if (!OperatingSystem.IsWindows()) return; // FILE_ATTRIBUTE_OFFLINE can only be set on Windows

        var dir = Path.Combine(Path.GetTempPath(), "diskscout-cloud-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        var placeholder = Path.Combine(dir, "sub", "online-only.bin");
        File.WriteAllBytes(placeholder, new byte[5000]);
        File.WriteAllBytes(Path.Combine(dir, "local.bin"), new byte[100]);
        File.SetAttributes(placeholder, FileAttributes.Archive | FileAttributes.Offline);
        try
        {
            var root = await new Scanner().ScanAsync(dir);

            Assert.Equal(100, root.TotalSize);
            Assert.Equal(5000, root.CloudOnlySize);
            Assert.Equal(2, root.FileCount);
            Assert.Equal(100, root.FilesByExtension[".bin"]); // the placeholder isn't in the file types either
        }
        finally
        {
            File.SetAttributes(placeholder, FileAttributes.Normal);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Render_CloudOnlyAndReFS_Notes()
    {
        var output = Render(new CoverageReport(10, null, null, [], Elevated: false,
            CloudOnlyBytes: 3L << 30, DriveFormat: "ReFS"));

        Assert.Contains("Not counted: 3.00 GB of cloud-only files", output);
        Assert.Contains("block-cloned copies share disk space", output);
    }

    [Fact]
    public void Render_NTFS_HasNoBlockCloningNote()
    {
        var output = Render(new CoverageReport(10, null, null, [], Elevated: false, DriveFormat: "NTFS"));

        Assert.Equal("", output);
    }

    private static string Render(CoverageReport coverage)
    {
        var output = new StringWriter();
        new Renderer(new RenderOptions(NoColor: true), TestIO.Redirected(output)).RenderCoverage(coverage);
        return output.ToString();
    }
}
