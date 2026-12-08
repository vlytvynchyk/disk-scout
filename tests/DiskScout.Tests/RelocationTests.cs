using System.Text.Json;
using DiskScout.Rules;

namespace DiskScout.Tests;

public class RelocationTests : IDisposable
{
    private const long MB = 1024 * 1024;
    private const long GB = 1024 * MB;
    private static readonly string Target = OperatingSystem.IsWindows() ? @"D:\packages" : "/mnt/data/packages";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "diskscout-move-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Apply_AddsStepsToSuggestionsWhoseRuleCanMove()
    {
        var result = Relocate(Dir("/r", 0,
            Dir("C:/Users/u/AppData/Local/npm-cache", 2 * GB),
            Dir("C:/Users/u/.nuget/packages", 3 * GB),
            Dir("C:/src/app/node_modules", 1 * GB),
            Dir("C:/Users/u/.cargo/registry", 1 * GB)));

        var npm = Suggestion(result, "npm-cache");
        Assert.Contains(OperatingSystem.IsWindows() ? "setx npm_config_cache" : "export npm_config_cache=", npm.Relocate);
        Assert.Contains(Relocation.Folder(Target, "npm"), npm.Relocate);
        Assert.StartsWith(OperatingSystem.IsWindows() ? "Run in PowerShell: npm cache clean --force" : "Run in terminal: npm cache clean --force", npm.Relocate);
        Assert.DoesNotContain("setx", npm.Command); // the cleanup command is unchanged

        var nuget = Suggestion(result, "nuget-packages");
        Assert.Contains(OperatingSystem.IsWindows() ? "robocopy" : "cp -a", nuget.Relocate);
        Assert.Contains("NUGET_PACKAGES", nuget.Relocate);
        Assert.DoesNotContain("--clear", nuget.Relocate); // moved, not cleared

        Assert.Null(Suggestion(result, "node-modules").Relocate);
        Assert.Null(Suggestion(result, "cargo-cache").Relocate); // CARGO_HOME holds the binaries too
    }

    [Fact]
    public void Apply_LeavesOutLocationsAlreadyUnderTheTarget()
    {
        var onTarget = Relocation.Folder(Target, "ms-playwright");
        var result = Relocate(Dir("/r", 0,
            Dir("C:/Users/u/AppData/Local/ms-playwright", 1 * GB),
            Dir(onTarget, 1 * GB)));

        var steps = Suggestion(result, "playwright-browsers").Relocate;
        Assert.Contains("C:/Users/u/AppData/Local/ms-playwright", steps);
        Assert.DoesNotContain(onTarget + "\"", steps);
        Assert.Contains("PLAYWRIGHT_BROWSERS_PATH", steps);

        var allMoved = Relocate(Dir("/r", 0, Dir(onTarget, 1 * GB)));
        Assert.Null(Suggestion(allMoved, "playwright-browsers").Relocate);
    }

    [Fact]
    public void Apply_GradleKeepsItsSettingsAndMavenItsOptions()
    {
        var result = Relocate(Dir("/r", 0,
            Dir("C:/Users/u/.gradle/caches", 1 * GB),
            Dir("C:/Users/u/.m2/repository", 1 * GB)));

        var gradle = Suggestion(result, "gradle-cache").Relocate;
        Assert.Contains("gradle --stop", gradle);
        Assert.Contains("GRADLE_USER_HOME", gradle);
        Assert.Contains("gradle.properties", gradle);

        var maven = Suggestion(result, "maven-repository").Relocate;
        Assert.Contains(OperatingSystem.IsWindows() ? "$env:MAVEN_OPTS -Dmaven.repo.local=" : "$MAVEN_OPTS -Dmaven.repo.local=", maven);
    }

    [Fact]
    public void Apply_WslAndDocker_MoveOnWindowsOnly()
    {
        var result = Relocate(Dir("/r", 0,
            Dir("C:/Users/u/AppData/Local/Docker", 10 * GB),
            Dir("C:/wsl/ubuntu", 0, File("C:/wsl/ubuntu/ext4.vhdx", 20 * GB))));

        var wsl = Suggestion(result, "wsl").Relocate;
        var docker = Suggestion(result, "docker").Relocate;
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("wsl --manage <distro> --move", wsl);
            Assert.Contains("Disk image location", docker);
        }
        else
        {
            Assert.Null(wsl);
            Assert.Null(docker);
        }
    }

    [Fact]
    public async Task App_RelativeMoveTo_IsAUsageError()
    {
        Directory.CreateDirectory(_dir);
        using var cancellation = new ScanCancellation();

        var exit = await App.RunAsync(new AppOptions(Path: _dir, NoInteractive: true, MoveTo: "packages"),
            TestIO.Redirected(_out, _err), cancellation);

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--move-to needs a full path", _err.ToString());
    }

    [Fact]
    public async Task App_MoveTo_AddsTheStepsToTextAndJson()
    {
        var npm = Path.Combine(_dir, ".npm");
        Directory.CreateDirectory(npm);
        using (var data = System.IO.File.Create(Path.Combine(npm, "cache.bin")))
            data.SetLength(60 * MB); // over the 50 MB a suggestion needs
        using var cancellation = new ScanCancellation();

        var exit = await App.RunAsync(new AppOptions(Path: _dir, NoInteractive: true, NoColor: true, MoveTo: Target),
            TestIO.Redirected(_out, _err), cancellation);
        Assert.Equal(0, exit);
        Assert.Contains("Or move it: ", _out.ToString());

        var json = new StringWriter();
        exit = await App.RunAsync(new AppOptions(Path: _dir, Format: "json", MoveTo: Target),
            TestIO.Redirected(json, _err), cancellation);
        Assert.Equal(0, exit);
        using var document = JsonDocument.Parse(json.ToString());
        Assert.Equal(Target, document.RootElement.GetProperty("scan").GetProperty("moveTo").GetString());
        var suggestion = document.RootElement.GetProperty("suggestions").EnumerateArray()
            .Single(s => s.GetProperty("ruleId").GetString() == "npm-cache");
        Assert.Contains("npm_config_cache", suggestion.GetProperty("relocate").GetString());
    }

    private sealed class NoEnvironment : IEnvironmentReader
    {
        public string? Get(string name) => null;
    }

    private static AnalysisResult Relocate(TreeNode root)
    {
        root.ComputeTotals();
        var rules = SpaceAnalyzer.CreateDefaultRules(new NoEnvironment());
        return Relocation.Apply(new SpaceAnalyzer(rules: rules).Analyze(root), Target, rules);
    }

    private static CleanupSuggestion Suggestion(AnalysisResult result, string ruleId) =>
        Assert.Single(result.Suggestions, s => s.RuleId == ruleId);

    private static TreeNode Dir(string path, long size, params TreeNode[] children) => new()
    {
        Name = path.TrimEnd('/', '\\').Split('/', '\\')[^1],
        FullPath = path,
        IsDirectory = true,
        OwnSize = size,
        Children = [.. children],
    };

    private static TreeNode File(string path, long size) => new()
    {
        Name = path.Split('/')[^1],
        FullPath = path,
        OwnSize = size,
        TotalSize = size, // ComputeTotals leaves file nodes as the scanner made them
    };
}
