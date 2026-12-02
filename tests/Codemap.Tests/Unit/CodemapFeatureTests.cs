using System.Text.Json;
using System.Text.Json.Nodes;
using Codemap.Cli;
using Codemap.Core;

namespace Codemap.Tests;

public sealed class CodemapFeatureTests
{
    private const string Base64Sample = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    [Fact]
    public async Task PackAsync_PrependsInstructionFileToEveryFormat()
    {
        using var fixture = new ScratchDirectory();
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "sample.cs"), "class Sample {}\n");
        var instructionPath = Path.Combine(fixture.Path, "instruction.md");
        await File.WriteAllTextAsync(instructionPath, "Always answer in tests.\n");

        var markdown = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, InstructionPath = instructionPath });
        var xml = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, InstructionPath = instructionPath, Format = OutputFormat.Xml });
        var json = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, InstructionPath = instructionPath, Format = OutputFormat.Json });

        markdown.Content.ShouldContain("## Instruction");
        markdown.Content.ShouldContain("Always answer in tests.");
        xml.Content.ShouldContain("<instruction>");
        xml.Content.ShouldContain("Always answer in tests.");
        JsonDocument.Parse(json.Content).RootElement.GetProperty("instruction").GetString().ShouldBe("Always answer in tests.");
    }

    [Fact]
    public async Task PackAsync_AddsHeaderTextToMarkdownAndXml()
    {
        using var fixture = new ScratchDirectory();
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "sample.cs"), "class Sample {}\n");

        var markdown = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, HeaderText = "Team header" });
        var xml = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, HeaderText = "Team header", Format = OutputFormat.Xml });

        markdown.Content.ShouldContain("Team header");
        xml.Content.ShouldContain("<header>Team header</header>");
    }

    [Fact]
    public async Task PackAsync_TruncatesBase64OnlyWhenEnabled()
    {
        using var fixture = new ScratchDirectory();
        var base64 = string.Concat(Enumerable.Repeat(Base64Sample, 5));
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "data.txt"), $"payload {base64} end\n");

        var kept = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, Format = OutputFormat.Plain });
        var truncated = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, Format = OutputFormat.Plain, TruncateBase64 = true });

        kept.Content.ShouldContain(base64);
        truncated.Content.ShouldContain("[base64 data truncated]");
        truncated.Content.ShouldNotContain(base64);
    }

    [Fact]
    public async Task PackAsync_ListsEmptyDirectoriesInMarkdownAndXml()
    {
        using var fixture = new ScratchDirectory();
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "sample.cs"), "class Sample {}\n");
        Directory.CreateDirectory(Path.Combine(fixture.Path, "empty"));

        var markdown = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path });
        var xml = await new CodePacker().PackAsync(new PackOptions { RootDirectory = fixture.Path, Format = OutputFormat.Xml });

        markdown.EmptyDirectories!.ShouldContain("empty");
        markdown.Content.ShouldContain("- `empty/`");
        xml.Content.ShouldContain("<empty_directory>empty</empty_directory>");
    }

    [Fact]
    public async Task PackAsync_OmitsEmptyDirectoriesOutsideIncludePatterns()
    {
        using var fixture = new ScratchDirectory();
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "sample.cs"), "class Sample {}\n");
        Directory.CreateDirectory(Path.Combine(fixture.Path, "docs"));

        var result = await new CodePacker().PackAsync(new PackOptions
        {
            RootDirectory = fixture.Path,
            IncludePatterns = ["**/*.cs"]
        });

        result.EmptyDirectories!.ShouldNotContain("docs");
    }

    [Fact]
    public async Task PackAsync_TopFilesAreOrderedByTokensAndLimited()
    {
        using var fixture = new ScratchDirectory();
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "a.txt"), "short");
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "b.txt"), string.Join(' ', Enumerable.Repeat("token heavy content", 50)));

        var result = await new CodePacker().PackAsync(new PackOptions
        {
            RootDirectory = fixture.Path,
            Format = OutputFormat.Json,
            TopFileCount = 1
        });

        var topFiles = JsonDocument.Parse(result.Content).RootElement.GetProperty("topFiles");
        topFiles.GetArrayLength().ShouldBe(1);
        topFiles[0].GetProperty("path").GetString().ShouldBe("b.txt");
    }

    [Fact]
    public async Task PackConfiguration_ReadsInstructionHeaderAndBase64Keys()
    {
        using var fixture = new ScratchDirectory();
        var path = Path.Combine(fixture.Path, "codemap.json");
        await File.WriteAllTextAsync(path, "{\"instructionPath\":\"rules.md\",\"headerText\":\"Hello\",\"truncateBase64\":true}");

        var configuration = await PackConfiguration.LoadAsync(path);
        var options = configuration.ApplyTo(new PackOptions { RootDirectory = fixture.Path });

        options.InstructionPath.ShouldBe("rules.md");
        options.HeaderText.ShouldBe("Hello");
        options.TruncateBase64.ShouldBeTrue();
    }

    [Fact]
    public async Task McpServer_RespondsToInitializeAndToolsList()
    {
        var responses = await RunMcpAsync(
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05"}}
            {"jsonrpc":"2.0","method":"notifications/initialized"}
            {"jsonrpc":"2.0","id":2,"method":"tools/list"}
            """);

        responses.Count.ShouldBe(2);
        responses[0]["result"]!["serverInfo"]!["name"]!.GetValue<string>().ShouldBe("codemap");
        responses[1]["result"]!["tools"]![0]!["name"]!.GetValue<string>().ShouldBe("pack_codebase");
    }

    [Fact]
    public async Task McpServer_PackCodebaseToolReturnsContent()
    {
        using var fixture = new ScratchDirectory();
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "sample.cs"), "class Sample {}\n");
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "pack_codebase",
                ["arguments"] = new JsonObject { ["directory"] = fixture.Path, ["format"] = "json" }
            }
        };

        var responses = await RunMcpAsync(request.ToJsonString());

        responses[0]["result"]!["isError"]!.GetValue<bool>().ShouldBeFalse();
        responses[0]["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldContain("sample.cs");
    }

    [Fact]
    public async Task McpServer_ReportsToolFailureAsIsError()
    {
        using var fixture = new ScratchDirectory();
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 4,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "pack_codebase",
                ["arguments"] = new JsonObject { ["directory"] = Path.Combine(fixture.Path, "missing") }
            }
        };

        var responses = await RunMcpAsync(request.ToJsonString());

        responses[0]["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task McpServer_ReturnsMethodNotFoundForUnknownMethod()
    {
        var responses = await RunMcpAsync("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"unknown/method\"}");

        responses[0]["error"]!["code"]!.GetValue<int>().ShouldBe(-32601);
    }

    [Fact]
    public async Task McpServer_ReturnsNoResponseForNotifications()
    {
        var responses = await RunMcpAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");

        responses.Count.ShouldBe(0);
    }

    private static async Task<List<JsonNode>> RunMcpAsync(string input)
    {
        using var reader = new StringReader(input);
        using var writer = new StringWriter();
        await McpServer.RunAsync(reader, writer, CancellationToken.None);
        return writer.ToString()
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!)
            .ToList();
    }

    private sealed class ScratchDirectory : IDisposable
    {
        public ScratchDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"codemap-gap-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}
