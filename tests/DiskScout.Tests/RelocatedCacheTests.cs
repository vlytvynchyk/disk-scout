using DiskScout.Rules;

namespace DiskScout.Tests;

public class RelocatedCacheTests
{
    private const long GB = 1024L * 1024 * 1024;

    private sealed class FakeEnvironment(params (string Name, string Value)[] variables) : IEnvironmentReader
    {
        public string? Get(string name) =>
            variables.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
    }

    // The variables the user set when moving the caches to a Dev Drive.
    private static readonly FakeEnvironment Moved = new(
        ("NUGET_PACKAGES", @"D:\packages\nuget"),
        ("NUGET_HTTP_CACHE_PATH", @"D:\packages\nuget-http\"),
        ("npm_config_cache", @"D:\packages\npm"),
        ("PIP_CACHE_DIR", @"D:\packages\pip"),
        ("UV_CACHE_DIR", "D:/packages/uv"),
        ("GRADLE_USER_HOME", @"D:\packages\gradle"),
        ("MAVEN_OPTS", @"-Xmx2g -Dmaven.repo.local=D:\packages\maven -Dfoo=bar"),
        ("CARGO_HOME", "/home/u/dev/cargo"),
        ("GOMODCACHE", "/home/u/dev/gomod"),
        ("YARN_CACHE_FOLDER", @"D:\packages\yarn"),
        ("PLAYWRIGHT_BROWSERS_PATH", @"D:\packages\playwright"),
        ("CYPRESS_CACHE_FOLDER", @"D:\packages\cypress"));

    [Theory]
    [InlineData(@"D:\packages\nuget", "NuGet Packages", "NUGET_PACKAGES")]
    [InlineData(@"D:\packages\nuget-http", "NuGet HTTP Cache", "NUGET_HTTP_CACHE_PATH")]
    [InlineData(@"D:\packages\npm", "npm Cache", "npm_config_cache")]
    [InlineData(@"D:\packages\pip", "pip Cache", "PIP_CACHE_DIR")]
    [InlineData(@"D:\packages\uv", "uv Cache", "UV_CACHE_DIR")]
    [InlineData(@"D:\packages\gradle\caches", "Gradle Cache", "GRADLE_USER_HOME")]
    [InlineData(@"D:\packages\gradle\wrapper\dists", "Gradle Cache", "GRADLE_USER_HOME")]
    [InlineData(@"D:\packages\maven", "Maven Repository", "MAVEN_OPTS")]
    [InlineData("/home/u/dev/cargo/registry", "Cargo Cache", "CARGO_HOME")]
    [InlineData("/home/u/dev/cargo/git", "Cargo Cache", "CARGO_HOME")]
    [InlineData("/home/u/dev/gomod", "Go Cache", "GOMODCACHE")]
    [InlineData(@"D:\packages\yarn", "Yarn Cache", "YARN_CACHE_FOLDER")]
    [InlineData(@"D:\packages\playwright", "Playwright Browsers", "PLAYWRIGHT_BROWSERS_PATH")]
    [InlineData(@"D:\packages\cypress", "Cypress Cache", "CYPRESS_CACHE_FOLDER")]
    public void MovedCaches_AreFoundAtTheirVariablesFolder(string path, string category, string variable)
    {
        var waster = Assert.Single(Analyze(Moved, Dir(path, 3 * GB)).SpaceWasters);

        Assert.Equal(category, waster.Category);
        Assert.Contains($"moved with {variable}", waster.Description);
    }

    [Theory]
    [InlineData(@"d:\Packages\NuGet")] // Windows paths ignore case
    [InlineData("D:/packages/nuget/")]
    public void MovedCaches_MatchWhateverTheSlashesAndCase(string path)
    {
        Assert.Equal("NuGet Packages", Assert.Single(Analyze(Moved, Dir(path, 3 * GB)).SpaceWasters).Category);
    }

    [Theory]
    [InlineData(@"D:\packages")]                 // the parent of moved caches
    [InlineData(@"D:\packages\nuget\microsoft.extensions.logging")] // inside one: the cache claims it, not the folder alone
    [InlineData(@"D:\packages\gradle")]          // GRADLE_USER_HOME itself holds settings, not only caches
    [InlineData(@"D:\packages\npm-old")]
    [InlineData(@"E:\packages\nuget")]
    public void FoldersThatAreNotTheMovedCache_DontMatch(string path)
    {
        Assert.Empty(Analyze(Moved, Dir(path, 3 * GB)).SpaceWasters);
    }

    [Fact]
    public void WithoutTheVariables_MovedCachesAreNotFound()
    {
        Assert.Empty(Analyze(new FakeEnvironment(), Dir(@"D:\packages\nuget", 3 * GB)).SpaceWasters);
    }

    [Fact]
    public void DefaultLocations_AreStillFound_WhenVariablesPointElsewhere()
    {
        var result = Analyze(Moved, Dir("/r", 0,
            Dir("C:/Users/u/.nuget/packages", 2 * GB),
            Dir("C:/Users/u/AppData/Local/npm-cache", 1 * GB)));

        Assert.Equal(["NuGet Packages", "npm Cache"], result.SpaceWasters.Select(w => w.Category).Order(StringComparer.Ordinal));
        Assert.All(result.SpaceWasters, w => Assert.DoesNotContain("moved with", w.Description));
    }

    [Theory]
    [InlineData(@"D:\")]       // a whole drive is never a cache
    [InlineData("D:")]
    [InlineData("/")]
    [InlineData("0")]          // PLAYWRIGHT_BROWSERS_PATH=0 keeps browsers in node_modules
    [InlineData("cache")]      // relative
    [InlineData("   ")]
    public void UnusableValues_AreIgnored(string value)
    {
        var environment = new FakeEnvironment(("npm_config_cache", value), ("PLAYWRIGHT_BROWSERS_PATH", value));

        Assert.Empty(RelocatedPaths.Of(environment, "npm_config_cache", "PLAYWRIGHT_BROWSERS_PATH"));
    }

    [Theory]
    [InlineData(@"-Dmaven.repo.local=D:\m2", "D:/m2")]
    [InlineData(@"-Xmx1g -Dmaven.repo.local=""D:\My Repo"" -Dx=y", "D:/My Repo")]
    [InlineData("-Dmaven.repo.local.other=/x", null)]
    [InlineData("-Xmx1g", null)]
    public void MavenRepository_ComesFromMavenOpts(string mavenOpts, string? expected)
    {
        var found = RelocatedPaths.FromJavaProperty(new FakeEnvironment(("MAVEN_OPTS", mavenOpts)), "MAVEN_OPTS", "maven.repo.local");

        Assert.Equal(expected, found.SingleOrDefault()?.Path);
    }

    [Fact]
    public void GoModules_FollowTheFirstGopathFolder()
    {
        var environment = new FakeEnvironment(("GOPATH", $"/home/u/gopath{Path.PathSeparator}/opt/go"));

        Assert.Equal(["/home/u/gopath/pkg/mod"], RelocatedPaths.UnderFirst(environment, "GOPATH", "pkg/mod").Select(p => p.Path));
    }

    [Fact]
    public void Suggestions_ThatDeleteHomePaths_NameTheMovedFolders()
    {
        var gradle = PackageCacheRule.All.Single(r => r.Category == "Gradle Cache").ForEnvironment(Moved);
        var npm = PackageCacheRule.All.Single(r => r.Category == "npm Cache").ForEnvironment(Moved);

        var gradleCommand = gradle.CreateSuggestion(GB).Command;
        Assert.Contains("GRADLE_USER_HOME moved this cache", gradleCommand);
        Assert.Contains(OperatingSystem.IsWindows() ? @"D:\packages\gradle\caches" : "D:/packages/gradle/caches", gradleCommand);
        // npm cache clean follows npm_config_cache by itself.
        Assert.DoesNotContain("moved", npm.CreateSuggestion(GB).Command);
    }

    [Fact]
    public void DefaultRules_KeepTheirIds_WhateverTheEnvironment()
    {
        Assert.Equal(
            SpaceAnalyzer.CreateDefaultRules(new FakeEnvironment()).Select(r => r.Id),
            SpaceAnalyzer.CreateDefaultRules(Moved).Select(r => r.Id));
    }

    private static AnalysisResult Analyze(IEnvironmentReader environment, TreeNode root)
    {
        root.ComputeTotals();
        return new SpaceAnalyzer(rules: SpaceAnalyzer.CreateDefaultRules(environment)).Analyze(root);
    }

    private static TreeNode Dir(string path, long size, params TreeNode[] children) => new()
    {
        Name = path.TrimEnd('/', '\\').Split('/', '\\')[^1],
        FullPath = path,
        IsDirectory = true,
        OwnSize = size,
        Children = [.. children],
    };
}
