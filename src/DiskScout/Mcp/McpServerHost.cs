using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DiskScout.Mcp;

/// <summary>
/// <c>diskscout mcp</c>: an MCP server on stdin and stdout. stdout carries only the protocol;
/// errors go to stderr. It runs until the client closes stdin, or Ctrl+C.
/// </summary>
public static class McpServerHost
{
    public const string Instructions =
        "DiskScout finds what uses disk space. Start with scan on a drive or folder; a whole drive takes a minute or more, so poll scan_status " +
        "until it is complete. Then use children to look around the tree (no new scan), wasters for cleanup candidates and their commands, " +
        "explain for why a path is or isn't reported, and rescan after the user cleaned something up to see what it freed. " +
        "relocation_plan shows how to move caches, WSL and Docker to another drive. " +
        "Every tool only reads: commands in results are text for the user to review and run. A waster's kind says what deleting it means: " +
        "reclaimable (downloads or rebuilds on demand), review (may lose something: decide location by location), " +
        "info (context only: deleting it isn't how to get the space back).";

    /// <summary>
    /// How tool results are written: the report's JSON style (camelCase, enums as strings, no
    /// nulls), plus the reflection resolver the SDK needs to describe and marshal the tools.
    /// Unlike the CLI's report, text is written as it is (Cyrillic paths, ' &lt; &gt; &amp;), not as
    /// \u escapes an agent has to decode: the SDK writes the protocol as UTF-8 itself, whatever
    /// the console's code page.
    /// </summary>
    public static JsonSerializerOptions ToolJsonOptions { get; } = new(Exporter.JsonOptions)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The server's tools: each <see cref="McpServerToolAttribute"/> method of <see cref="DiskScoutTools"/>.</summary>
    public static McpServerPrimitiveCollection<McpServerTool> CreateTools(DiskScoutTools tools)
    {
        var options = new McpServerToolCreateOptions { SerializerOptions = ToolJsonOptions };
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var method in typeof(DiskScoutTools).GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.GetCustomAttribute<McpServerToolAttribute>() != null)
                collection.Add(McpServerTool.Create(method, tools, options));
        }
        return collection;
    }

    public static async Task<int> RunAsync(ConsoleIO io, CancellationToken ct)
    {
        try
        {
            var options = new McpServerOptions
            {
                ServerInfo = new Implementation { Name = "diskscout", Version = Exporter.ToolVersion },
                ServerInstructions = Instructions,
                ToolCollection = CreateTools(new DiskScoutTools(new ScanStore())),
            };

            await using var transport = new StdioServerTransport(options, loggerFactory: null);
            await using var server = McpServer.Create(transport, options);
            await server.RunAsync(ct);
            return ExitCodes.Success;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return ExitCodes.Success;
        }
        catch (Exception e)
        {
            io.Err.WriteLine($"Error: the MCP server stopped: {e.Message}");
            return ExitCodes.Error;
        }
    }
}
