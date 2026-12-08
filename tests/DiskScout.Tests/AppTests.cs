namespace DiskScout.Tests;

public class AppTests : IDisposable
{
    private readonly string _tempDir;
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public AppTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "diskscout-app-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(_tempDir, "sub"));
        File.WriteAllBytes(Path.Combine(_tempDir, "sub", "data.bin"), new byte[2 * 1024 * 1024]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
        foreach (var file in _cleanup)
            try { File.Delete(file); } catch { }
    }

    private async Task<int> RunAsync(AppOptions options, string input = "")
    {
        using var cancellation = new ScanCancellation();
        return await App.RunAsync(options, TestIO.Redirected(_out, _err, input), cancellation);
    }

    [Fact]
    public async Task Run_ScansAndPrintsReport()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, NoInteractive: true, NoColor: true));

        Assert.Equal(0, exit);
        var output = _out.ToString();
        Assert.Contains($"Disk Usage Analysis: {_tempDir}", output);
        Assert.Contains("sub/", output);
        Assert.Equal("", _err.ToString());
    }

    [Fact]
    public async Task Run_RedirectedOutput_HasNoEscapeCodesOrCarriageReturns()
    {
        // No --no-color: redirected output alone must keep the report plain.
        var exit = await RunAsync(new AppOptions(Path: _tempDir, NoInteractive: true));

        Assert.Equal(0, exit);
        Assert.False(_out.ToString().Contains('\x1b'), "ANSI escape code in stdout");
        Assert.False(_out.ToString().Replace(Environment.NewLine, "\n").Contains('\r'), "carriage return in stdout");
        Assert.Equal("", _err.ToString()); // stderr is redirected too, so no progress frames
    }

    [Fact]
    public async Task Run_WithoutTerminal_SkipsDrillDownPrompt()
    {
        // No --no-interactive: redirected streams alone must turn the prompt off.
        var exit = await RunAsync(new AppOptions(Path: _tempDir, NoColor: true), input: "1");

        Assert.Equal(0, exit);
        Assert.DoesNotContain("Enter number to drill", _out.ToString());
    }

    [Fact]
    public async Task Run_AtTerminal_OffersDrillDown()
    {
        var terminal = new ConsoleIO(_out, _err, new StringReader("q"),
            IsOutputRedirected: false, IsErrorRedirected: true, IsInputRedirected: false);
        using var cancellation = new ScanCancellation();

        var exit = await App.RunAsync(new AppOptions(Path: _tempDir, NoColor: true), terminal, cancellation);

        Assert.Equal(0, exit);
        Assert.Contains("Enter number to drill", _out.ToString());
    }

    [Fact]
    public async Task Run_MissingPath_ExitsOneWithErrorOnStderr()
    {
        var missing = Path.Combine(_tempDir, "missing");

        var exit = await RunAsync(new AppOptions(Path: missing, NoInteractive: true, NoColor: true));

        Assert.Equal(1, exit);
        Assert.Contains("does not exist", _err.ToString());
        Assert.DoesNotContain("does not exist", _out.ToString());
    }

    [Theory]
    [InlineData("10XB")]
    [InlineData("-1MB")]
    [InlineData("abc")]
    public async Task Run_BadMinSize_ExitsTwoBeforeScanning(string minSize)
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, MinSize: minSize, NoInteractive: true));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--min-size", _err.ToString());
        Assert.Equal("", _out.ToString()); // nothing was scanned
    }

    [Fact]
    public async Task Run_NegativeDepth_ExitsTwo()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, Depth: -1, NoInteractive: true));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--depth", _err.ToString());
    }

    [Fact]
    public async Task Run_NegativeTopFiles_ExitsTwo()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, TopFiles: -5, NoInteractive: true));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--top-files", _err.ToString());
    }

    [Fact]
    public async Task Run_ExportsJson()
    {
        var file = Path.Combine(_tempDir, "report.json");

        var exit = await RunAsync(new AppOptions(Path: _tempDir, NoInteractive: true, NoColor: true, OutputFile: file));

        Assert.Equal(0, exit);
        Assert.Contains("\"totalSize\"", File.ReadAllText(file));
        Assert.Contains("Results exported to", _out.ToString());
    }

    [Fact]
    public async Task Run_FormatJson_WritesOnlyJsonToStdout()
    {
        // No --no-interactive, and a "terminal" on every stream: JSON mode must still not prompt.
        var terminal = new ConsoleIO(_out, _err, new StringReader("1"),
            IsOutputRedirected: false, IsErrorRedirected: true, IsInputRedirected: false);
        using var cancellation = new ScanCancellation();

        var exit = await App.RunAsync(new AppOptions(Path: _tempDir, Format: "json"), terminal, cancellation);

        Assert.Equal(0, exit);
        using var doc = System.Text.Json.JsonDocument.Parse(_out.ToString()); // nothing but the document
        Assert.Equal(_tempDir, doc.RootElement.GetProperty("path").GetString());
        Assert.Equal(2 * 1024 * 1024, doc.RootElement.GetProperty("totalSize").GetInt64());
        Assert.Equal("", _err.ToString());
    }

    [Fact]
    public async Task Run_FormatJsonWithOutputFile_WritesBothAndNotesOnStderr()
    {
        var file = Path.Combine(_tempDir, "report.json");

        var exit = await RunAsync(new AppOptions(Path: _tempDir, Format: "json", OutputFile: file));

        Assert.Equal(0, exit);
        using var stdout = System.Text.Json.JsonDocument.Parse(_out.ToString());
        using var exported = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        Assert.Contains("Results exported to", _err.ToString());
    }

    [Fact]
    public async Task Run_UnknownFormat_ExitsTwo()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, Format: "xml"));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--format", _err.ToString());
    }

    [Fact]
    public async Task Run_LevelsZero_ExitsTwo()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, Levels: 0));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--levels", _err.ToString());
    }

    [Theory]
    [InlineData(null, true)] // JSON defaults to 3 levels
    [InlineData(1, false)]
    public async Task Run_FormatJson_LevelsSetsTreeDepth(int? levels, bool hasGrandchildren)
    {
        Directory.CreateDirectory(Path.Combine(_tempDir, "sub", "inner"));
        File.WriteAllBytes(Path.Combine(_tempDir, "sub", "inner", "more.bin"), new byte[2 * 1024 * 1024]);

        var exit = await RunAsync(new AppOptions(Path: _tempDir, Format: "json", Levels: levels));

        Assert.Equal(0, exit);
        using var doc = System.Text.Json.JsonDocument.Parse(_out.ToString());
        var sub = doc.RootElement.GetProperty("tree").GetProperty("children")[0];
        Assert.Equal("sub", sub.GetProperty("name").GetString());
        Assert.Equal(hasGrandchildren, sub.TryGetProperty("children", out _));
    }

    [Fact]
    public async Task Run_Levels_ShowsNestedFoldersInText()
    {
        Directory.CreateDirectory(Path.Combine(_tempDir, "sub", "inner"));
        File.WriteAllBytes(Path.Combine(_tempDir, "sub", "inner", "more.bin"), new byte[2 * 1024 * 1024]);

        var exit = await RunAsync(new AppOptions(Path: _tempDir, NoColor: true, Levels: 2));

        Assert.Equal(0, exit);
        Assert.Contains("    inner/", _out.ToString());
    }

    [Theory]
    [InlineData("90")]
    [InlineData("3 months")]
    public async Task Run_BadOlderThan_ExitsTwo(string olderThan)
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, OlderThan: olderThan));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--older-than", _err.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Fact]
    public async Task Run_FormatJson_HasNewestWriteAndTheCutoff()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, Format: "json", OlderThan: "30d"));

        Assert.Equal(0, exit);
        using var doc = System.Text.Json.JsonDocument.Parse(_out.ToString());
        var cutoff = doc.RootElement.GetProperty("scan").GetProperty("notWrittenSince").GetDateTimeOffset();
        Assert.InRange(cutoff, DateTimeOffset.UtcNow.AddDays(-31), DateTimeOffset.UtcNow.AddDays(-29));
        var newest = doc.RootElement.GetProperty("tree").GetProperty("newestWrite").GetDateTimeOffset();
        Assert.InRange(newest, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1)); // the file was just written
    }

    [Fact]
    public async Task Run_UnknownCategory_ExitsTwoAndListsRuleIds()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, Category: "nuget-packages,nuget"));

        Assert.Equal(ExitCodes.UsageError, exit);
        var error = _err.ToString();
        Assert.Contains("'nuget'", error);
        Assert.DoesNotContain("'nuget-packages'", error);
        Assert.Contains("node-modules", error); // the list of valid ids
        Assert.Equal("", _out.ToString());
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("some")]
    [InlineData("2.5")]
    public async Task Run_BadWastersLimit_ExitsTwo(string limit)
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, WastersLimit: limit));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--wasters-limit", _err.ToString());
    }

    [Fact]
    public async Task Run_FormatJson_RecordsTheCategories()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, Format: "json", Category: "node-modules, docker", WastersLimit: "all"));

        Assert.Equal(0, exit);
        using var doc = System.Text.Json.JsonDocument.Parse(_out.ToString());
        var categories = doc.RootElement.GetProperty("scan").GetProperty("categories");
        Assert.Equal(["node-modules", "docker"], categories.EnumerateArray().Select(c => c.GetString()));
    }

    /// <summary>A file outside the scanned folder, deleted with the test's folder.</summary>
    private string SavedReportPath()
    {
        var saved = _tempDir + "-before.json";
        _cleanup.Add(saved);
        return saved;
    }

    private readonly List<string> _cleanup = [];

    [Fact]
    public async Task Run_Compare_ShowsWhatChangedSinceTheSavedReport()
    {
        var saved = SavedReportPath();
        Assert.Equal(0, await RunAsync(new AppOptions(Path: _tempDir, Format: "json", OutputFile: saved)));
        File.Delete(Path.Combine(_tempDir, "sub", "data.bin"));
        _out.GetStringBuilder().Clear();

        // No --path: the saved report says what to scan.
        var exit = await RunAsync(new AppOptions(Compare: saved, Format: "json"));

        Assert.Equal(0, exit);
        using var doc = System.Text.Json.JsonDocument.Parse(_out.ToString());
        var comparison = doc.RootElement.GetProperty("comparison");
        Assert.Equal(-2 * 1024 * 1024, comparison.GetProperty("totalChange").GetInt64());
        var change = comparison.GetProperty("changes")[0];
        Assert.Equal(Path.Combine(_tempDir, "sub"), change.GetProperty("path").GetString());
        Assert.Equal("changed", change.GetProperty("status").GetString());
        Assert.True(comparison.TryGetProperty("drive", out _));
    }

    [Fact]
    public async Task Run_Compare_PrintsChangesInText()
    {
        var saved = SavedReportPath();
        Assert.Equal(0, await RunAsync(new AppOptions(Path: _tempDir, NoInteractive: true, OutputFile: saved)));
        File.Delete(Path.Combine(_tempDir, "sub", "data.bin"));
        _out.GetStringBuilder().Clear();

        var exit = await RunAsync(new AppOptions(Path: _tempDir, NoColor: true, Compare: saved));

        Assert.Equal(0, exit);
        Assert.Contains("Changes since the scan of", _out.ToString());
        Assert.Contains("-2.0 MB    sub", _out.ToString());
    }

    [Fact]
    public async Task Run_CompareMissingFile_ExitsOne()
    {
        var exit = await RunAsync(new AppOptions(Path: _tempDir, Compare: Path.Combine(_tempDir, "nope.json")));

        Assert.Equal(ExitCodes.Error, exit);
        Assert.Contains("does not exist", _err.ToString());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"path\": \"C:\\\\x\", \"totalSize\": 1}")] // a version 1 report
    public async Task Run_CompareWithUnusableReport_ExitsTwo(string content)
    {
        var saved = SavedReportPath();
        File.WriteAllText(saved, content);

        var exit = await RunAsync(new AppOptions(Path: _tempDir, Compare: saved));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("--compare", _err.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Fact]
    public async Task Run_CompareOfAnotherFolder_ExitsTwo()
    {
        var saved = SavedReportPath();
        Assert.Equal(0, await RunAsync(new AppOptions(Path: Path.Combine(_tempDir, "sub"), Format: "json", OutputFile: saved)));

        var exit = await RunAsync(new AppOptions(Path: _tempDir, Compare: saved));

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("same folder", _err.ToString());
    }

    [Fact]
    public void ScanCancellation_StopsOnlyARunningScan()
    {
        using var cancellation = new ScanCancellation();

        Assert.False(cancellation.TryCancelScan()); // not scanning: Ctrl+C ends the process

        cancellation.Scanning = true;
        Assert.True(cancellation.TryCancelScan()); // first press stops the scan
        Assert.True(cancellation.Token.IsCancellationRequested);

        Assert.False(cancellation.TryCancelScan()); // second press ends the process
    }
}
