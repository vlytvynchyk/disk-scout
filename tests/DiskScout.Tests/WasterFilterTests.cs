using DiskScout.Rules;

namespace DiskScout.Tests;

public class WasterFilterTests
{
    private static TreeNode Dir(string path, long size, params TreeNode[] children) => new()
    {
        Name = path[(path.LastIndexOf('/') + 1)..],
        FullPath = path,
        IsDirectory = true,
        OwnSize = size,
        Children = [.. children],
    };

    private static TreeNode CreateTree()
    {
        var root = Dir("/home/u", 0,
            Dir("/home/u/app/node_modules", 300_000_000),
            Dir("/home/u/lib/__pycache__", 80_000_000),
            Dir("/home/u/.nuget/packages", 200_000_000));
        root.ComputeTotals();
        return root;
    }

    [Theory]
    [InlineData("node-modules")]
    [InlineData("node_modules")]
    [InlineData("NODE-MODULES")]
    public void IncludesRule_MatchesIdOrCategoryIgnoringCase(string name)
    {
        var filter = new WasterFilter(Categories: [name]);

        Assert.True(filter.IncludesRule(new NodeModulesRule()));
        Assert.False(filter.IncludesRule(new PythonCacheRule()));
    }

    [Fact]
    public void IncludesRule_WithoutCategories_TakesEveryRule()
    {
        Assert.True(new WasterFilter().IncludesRule(new PythonCacheRule()));
        Assert.True(new WasterFilter().IsEmpty);
    }

    [Fact]
    public void Unknown_ListsNamesNoRuleHas()
    {
        var unknown = WasterFilter.Unknown(["nuget-packages", "Python Cache", "nuget", "bin"], SpaceAnalyzer.DefaultRules);

        Assert.Equal(["nuget", "bin"], unknown);
    }

    [Fact]
    public void Analyze_Categories_KeepsOnlyThoseWastersAndSuggestions()
    {
        var filter = new WasterFilter(Categories: ["nuget-packages", "Python Cache"]);

        var result = new SpaceAnalyzer(filter: filter).Analyze(CreateTree());

        Assert.Equal(["NuGet Packages", "Python Cache"], result.SpaceWasters.Select(w => w.Category).Order());
        Assert.Equal(["NuGet Packages", "Python Cache"], result.Suggestions.Select(s => s.Category).Order());
    }

    private static string RenderWasters(int limit, int locations)
    {
        var output = new StringWriter();
        var renderer = new Renderer(new RenderOptions(NoColor: true, WastersLimit: limit), TestIO.Redirected(output));
        var wasters = Enumerable.Range(1, locations)
            .Select(i => new SpaceWaster("node_modules", $"/p{i:00}/node_modules", 1_000_000 * i, "deps"))
            .ToList();
        renderer.RenderSpaceWasters(wasters);
        return output.ToString();
    }

    [Fact]
    public void RenderSpaceWasters_Default_ListsFiveAndPointsToTheOption()
    {
        var output = RenderWasters(limit: 5, locations: 8);

        Assert.Equal(5, output.Split('\n').Count(l => l.Contains("/node_modules")));
        Assert.Contains("... and 3 more (--wasters-limit all lists them)", output);
    }

    [Fact]
    public void RenderSpaceWasters_LimitAll_ListsEveryLocation()
    {
        var output = RenderWasters(limit: int.MaxValue, locations: 8);

        Assert.Equal(8, output.Split('\n').Count(l => l.Contains("/node_modules")));
        Assert.DoesNotContain("more", output);
    }

    [Fact]
    public void RenderSpaceWasters_LimitZero_ShowsOnlyCategoryTotals()
    {
        var output = RenderWasters(limit: 0, locations: 3);

        Assert.Contains("node_modules  (", output);
        Assert.Equal(0, output.Split('\n').Count(l => l.Contains("/node_modules")));
        Assert.Contains("... and 3 more", output);
    }
}
