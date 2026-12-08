using System.Runtime.InteropServices;
using System.Text;
using DiskScout.Mcp;

namespace DiskScout.Tests;

public class PathNamesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "diskscout long folder name " + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void LongForm_LeavesOrdinaryPathsAlone()
    {
        Assert.Equal("C:/work/app", PathNames.LongForm("C:/work/app"));
        Assert.Equal("/home/u/x~y", PathNames.LongForm("/home/u/x~y"));
    }

    [Fact]
    public async Task ScanByShortName_GivesLongNamesThroughout()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllBytes(Path.Combine(_dir, "sub", "data.bin"), new byte[1000]);
        var shortPath = ShortName(_dir);
        if (shortPath == null || !shortPath.Contains('~'))
            return; // no 8.3 names here (Linux, macOS, a Dev Drive, or turned off)

        var longPath = PathNames.LongForm(Path.GetFullPath(_dir));
        Assert.Equal(longPath, PathNames.LongForm(shortPath));

        var report = await ScanRunner.RunAsync(shortPath, new ScanSettings());
        Assert.Equal(longPath, report.Path);
        Assert.Equal(longPath, report.Root.FullPath);
        Assert.StartsWith(longPath + Path.DirectorySeparatorChar, Assert.Single(report.Root.Children).FullPath);

        // The MCP tools find a path by either name.
        var store = new ScanStore();
        store.Add(report);
        var tools = new DiskScoutTools(store);
        Assert.Equal(1000, tools.Children(Path.Combine(shortPath, "sub")).Size);
    }

    private static string? ShortName(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var buffer = new StringBuilder(path.Length + 260);
        return GetShortPathName(path, buffer, (uint)buffer.Capacity) > 0 ? buffer.ToString() : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetShortPathNameW")]
#pragma warning disable SYSLIB1054
    private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint bufferLength);
#pragma warning restore SYSLIB1054
}
