using System.Text.Json;
using System.Text.Json.Nodes;
using Codemap.Core;

namespace Codemap.Cli;

/// <summary>
/// Minimal Model Context Protocol server over stdio (newline-delimited JSON-RPC 2.0).
/// Exposes a single read-only tool, <c>pack_codebase</c>.
/// </summary>
public static class McpServer
{
    private const string DefaultProtocolVersion = "2024-11-05";

    public static async Task<int> RunAsync(TextReader input, TextWriter output, CancellationToken cancellationToken)
    {
        while (true)
        {
            var line = await input.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                return 0;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonNode? message;
            try
            {
                message = JsonNode.Parse(line);
            }
            catch (JsonException)
            {
                await WriteAsync(output, Error(null, -32700, "Parse error"));
                continue;
            }

            var response = await HandleAsync(message as JsonObject, cancellationToken);
            if (response is not null)
            {
                await WriteAsync(output, response);
            }
        }
    }

    internal static async Task<JsonObject?> HandleAsync(JsonObject? request, CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Error(null, -32600, "Invalid request");
        }

        var id = request["id"];
        var method = request["method"] is JsonValue methodValue && methodValue.TryGetValue<string>(out var name) ? name : null;
        var parameters = request["params"] as JsonObject;

        // Notifications carry no id and get no response (for example notifications/initialized).
        if (id is null)
        {
            return null;
        }

        return method switch
        {
            "initialize" => Result(id, new JsonObject
            {
                ["protocolVersion"] = ReadString(parameters, "protocolVersion") ?? DefaultProtocolVersion,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                ["serverInfo"] = new JsonObject
                {
                    ["name"] = "codemap",
                    ["version"] = typeof(McpServer).Assembly.GetName().Version?.ToString() ?? "0.0.0"
                }
            }),
            "ping" => Result(id, new JsonObject()),
            "tools/list" => Result(id, new JsonObject { ["tools"] = new JsonArray(PackCodebaseTool()) }),
            "tools/call" => await CallToolAsync(id, parameters, cancellationToken),
            _ => Error(id, -32601, $"Method not found: {method}")
        };
    }

    private static async Task<JsonObject> CallToolAsync(JsonNode id, JsonObject? parameters, CancellationToken cancellationToken)
    {
        if (ReadString(parameters, "name") != "pack_codebase")
        {
            return Error(id, -32602, $"Unknown tool: {ReadString(parameters, "name")}");
        }

        var arguments = parameters?["arguments"] as JsonObject ?? new JsonObject();
        try
        {
            var directory = Path.GetFullPath(ReadString(arguments, "directory") ?? ".", Directory.GetCurrentDirectory());
            var options = new PackOptions
            {
                RootDirectory = directory,
                Format = ParseFormat(ReadString(arguments, "format")),
                IncludePatterns = SplitPatterns(ReadString(arguments, "include")) is { Count: > 0 } include ? include : ["**/*"],
                ExcludePatterns = SplitPatterns(ReadString(arguments, "exclude")),
                IncludeFileSummary = true,
                IncludeDirectoryStructure = true,
                RemoveComments = ReadBool(arguments, "removeComments"),
                RemoveEmptyLines = ReadBool(arguments, "removeEmptyLines"),
                TruncateBase64 = ReadBool(arguments, "truncateBase64"),
                InstructionPath = ReadString(arguments, "instructionPath"),
                HeaderText = ReadString(arguments, "headerText")
            };

            var result = await new CodePacker().PackAsync(options, cancellationToken);
            return Result(id, new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result.Content }),
                ["isError"] = false
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or JsonException)
        {
            return Result(id, new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = exception.Message }),
                ["isError"] = true
            });
        }
    }

    private static JsonObject PackCodebaseTool() => new()
    {
        ["name"] = "pack_codebase",
        ["description"] = "Pack a local directory into a single AI-friendly document (markdown, xml, plain, or json).",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["directory"] = Property("string", "Directory to pack. Defaults to the server working directory."),
                ["include"] = Property("string", "Comma-separated include patterns, for example \"src,**/*.cs\"."),
                ["exclude"] = Property("string", "Comma-separated exclude patterns."),
                ["format"] = Property("string", "Output format: markdown, xml, plain, or json."),
                ["removeComments"] = Property("boolean", "Remove common source comments."),
                ["removeEmptyLines"] = Property("boolean", "Remove blank lines."),
                ["truncateBase64"] = Property("boolean", "Replace long base64 runs with a placeholder."),
                ["instructionPath"] = Property("string", "Path to a custom instruction file to prepend."),
                ["headerText"] = Property("string", "Header text placed at the top of the output.")
            }
        }
    };

    private static JsonObject Property(string type, string description) => new()
    {
        ["type"] = type,
        ["description"] = description
    };

    private static JsonObject Result(JsonNode id, JsonObject result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id.DeepClone(),
        ["result"] = result
    };

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message }
    };

    private static async Task WriteAsync(TextWriter output, JsonObject message)
    {
        await output.WriteLineAsync(message.ToJsonString());
        await output.FlushAsync();
    }

    private static string? ReadString(JsonObject? obj, string name) =>
        obj?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool ReadBool(JsonObject? obj, string name) =>
        obj?[name] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    private static IReadOnlyList<string> SplitPatterns(string? value) => value is null
        ? []
        : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static OutputFormat ParseFormat(string? value) => value?.ToLowerInvariant() switch
    {
        "xml" => OutputFormat.Xml,
        "plain" or "txt" => OutputFormat.Plain,
        "json" => OutputFormat.Json,
        _ => OutputFormat.Markdown
    };
}
