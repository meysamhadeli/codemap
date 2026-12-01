using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Codemap.Core;

public sealed class CodePacker
{
    private static readonly string[] DefaultExcludedDirectories = [".git", "bin", "obj", "node_modules", "dist", "coverage"];

    public async Task<PackResult> PackAsync(PackOptions options, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(options.RootDirectory);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Root directory does not exist: {root}");
        }

        var sourceFiles = new List<(string RelativePath, string Content)>();
        var sourcePaths = new List<string>();
        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
            ReturnSpecialDirectories = false
        };
        foreach (var path in Directory.EnumerateFiles(root, "*", enumerationOptions).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = Normalize(Path.GetRelativePath(root, path));
            if (!IsIncluded(relativePath, options))
            {
                continue;
            }

            if (options.MaxFileSizeBytes is { } maxSize && new FileInfo(path).Length > maxSize)
            {
                continue;
            }

            if (!TryReadText(path, out var content))
            {
                continue;
            }

            sourcePaths.Add(relativePath);
            sourceFiles.Add((relativePath, content));
        }

        var git = new GitMetadata();
        var gitDiffs = options.IncludeGitDiffs ? await git.RunAsync(root, "diff", cancellationToken) : null;
        var gitLogs = options.IncludeGitLogs ? await git.RunAsync(root, $"log -n {options.GitLogCount} --oneline", cancellationToken) : null;
        var security = options.EnableSecurityCheck
            ? await new SecurityScanner().ScanAsync(root, sourcePaths, cancellationToken)
            : new SecurityScanResult([], new Dictionary<string, IReadOnlyList<SecurityRedaction>>());
        var files = sourceFiles
            .Select(file =>
            {
                var content = security.Redactions.TryGetValue(file.RelativePath, out var redactions)
                    ? Redact(file.Content, redactions)
                    : file.Content;
                content = Transform(content, options);
                var lineCount = content.Length == 0 ? 0 : content.Split('\n').Length;
                return new PackedFile(file.RelativePath, content, content.Length, lineCount, TokenCounter.Count(content));
            })
            .ToList();

        IReadOnlyList<string> emptyDirectories = options.IncludeDirectoryStructure ? FindEmptyDirectories(root, options) : [];
        var instruction = options.InstructionPath is null
            ? null
            : await File.ReadAllTextAsync(Path.GetFullPath(options.InstructionPath), cancellationToken);

        var contentOutput = Render(files, options, gitDiffs, gitLogs, security.ExcludedFiles, emptyDirectories, instruction?.TrimEnd());
        var result = new PackResult(files, contentOutput, contentOutput.Length, TokenCounter.Count(contentOutput), gitDiffs, gitLogs, security.ExcludedFiles, emptyDirectories);
        if (options.TokenBudget is { } budget && result.EstimatedTokenCount > budget)
        {
            throw new InvalidOperationException($"Packed output exceeds token budget of {budget}.");
        }

        return result;
    }

    private static IReadOnlyList<string> FindEmptyDirectories(string root, PackOptions options)
    {
        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
            ReturnSpecialDirectories = false
        };

        return Directory.EnumerateDirectories(root, "*", enumerationOptions)
            .Select(path => Normalize(Path.GetRelativePath(root, path)))
            .Where(relative => IsIncluded(relative, options))
            .Where(relative => !Directory.EnumerateFileSystemEntries(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))).Any())
            .OrderBy(relative => relative, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<PackedFile> TopFiles(IReadOnlyList<PackedFile> files, int count) =>
        files
            .OrderByDescending(file => file.TokenCount)
            .ThenBy(file => file.RelativePath, StringComparer.Ordinal)
            .Take(Math.Max(0, count))
            .ToList();

    private static string Redact(string content, IReadOnlyList<SecurityRedaction> redactions)
    {
        foreach (var redaction in redactions.OrderByDescending(redaction => redaction.Index))
        {
            if (redaction.Index < 0 || redaction.Index + redaction.Length > content.Length) continue;
            content = content.Remove(redaction.Index, redaction.Length).Insert(redaction.Index, "***");
        }

        return content;
    }

    private static bool IsIncluded(string relativePath, PackOptions options)
    {
        var segments = relativePath.Split('/');
        if (segments.Any(segment => DefaultExcludedDirectories.Contains(segment, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        var excluded = false;
        foreach (var pattern in options.ExcludePatterns
            .Concat(ExcludeFileLoader.Load(options.RootDirectory, ".gitignore", ".ignore")))
        {
            var trimmedPattern = pattern.Trim();
            var negated = trimmedPattern.StartsWith('!');
            var value = negated ? trimmedPattern[1..].Trim() : trimmedPattern;
            if (Matches(relativePath, value, options.RootDirectory)) excluded = !negated;
        }
        if (excluded) return false;

        return options.IncludePatterns.Count == 0 || options.IncludePatterns.Any(pattern => Matches(relativePath, pattern, options.RootDirectory));
    }

    private static bool Matches(string path, string pattern, string rootDirectory)
    {
        var trimmedPattern = pattern.Trim();
        var normalized = Normalize(trimmedPattern).TrimStart('/').TrimEnd('/');
        if (normalized.Length == 0)
        {
            return false;
        }

        var literalDirectory = !HasWildcard(normalized)
            && Directory.Exists(Path.Combine(rootDirectory, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (literalDirectory)
        {
            return path.Equals(normalized, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(normalized + "/", StringComparison.OrdinalIgnoreCase);
        }

        if (MatchesPath(path, normalized, trimmedPattern.EndsWith('/')))
        {
            return true;
        }

        if (normalized.EndsWith("/**", StringComparison.Ordinal) || !path.Contains('/'))
        {
            return false;
        }

        var segments = path.Split('/');
        for (var index = 1; index < segments.Length; index++)
        {
            if (MatchesPath(string.Join('/', segments[..index]), normalized, false))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesPath(string path, string normalizedPattern, bool directoryPattern)
    {
        var expression = Regex.Escape(normalizedPattern)
            .Replace("\\*\\*/", "(?:.*/)?")
            .Replace("\\*\\*", ".*")
            .Replace("\\*", "[^/]*")
            .Replace("\\?", "[^/]");
        if (!normalizedPattern.Contains('/'))
        {
            expression = "(?:.*/)?" + expression;
        }

        expression = "^" + expression + (directoryPattern ? "(?:/.*)?" : string.Empty) + "$";
        return Regex.IsMatch(path, expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool HasWildcard(string pattern) => pattern.Contains('*') || pattern.Contains('?');

    private static string Transform(string content, PackOptions options)
    {
        if (options.RemoveComments)
        {
            content = Regex.Replace(content, @"(^|\s)//.*$", "$1", RegexOptions.Multiline);
            content = Regex.Replace(content, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        }

        if (options.RemoveEmptyLines)
        {
            content = string.Join('\n', content.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)));
        }

        if (options.TruncateBase64)
        {
            content = Base64Run.Replace(content, "[base64 data truncated]");
        }

        if (options.ShowLineNumbers)
        {
            content = string.Join('\n', content.Split('\n').Select((line, index) => $"{index + 1,4}: {line}"));
        }

        return content;
    }

    private static string Render(IReadOnlyList<PackedFile> files, PackOptions options, string? gitDiffs, string? gitLogs, IReadOnlyList<string> excludedFiles, IReadOnlyList<string> emptyDirectories, string? instruction)
    {
        return options.Format switch
        {
            OutputFormat.Json => JsonSerializer.Serialize(new
            {
                header = options.HeaderText,
                instruction,
                summary = new
                {
                    fileCount = files.Count,
                    characterCount = files.Sum(file => file.CharacterCount),
                    tokenCount = files.Sum(file => file.TokenCount)
                },
                topFiles = TopFiles(files, options.TopFileCount).Select(file => new { path = file.RelativePath, tokens = file.TokenCount }),
                files,
                emptyDirectories,
                excludedFiles,
                gitDiffs,
                gitLogs
            }, new JsonSerializerOptions { WriteIndented = true }),
            OutputFormat.Markdown => RenderMarkdown(files, options, gitDiffs, gitLogs, emptyDirectories, instruction),
            OutputFormat.Plain => RenderPlain(files, options, instruction),
            _ => RenderXml(files, options, gitDiffs, gitLogs, emptyDirectories, instruction)
        };
    }

    private static string RenderXml(IReadOnlyList<PackedFile> files, PackOptions options, string? gitDiffs, string? gitLogs, IReadOnlyList<string> emptyDirectories, string? instruction)
    {
        var root = new XElement("codemap",
            options.HeaderText is { Length: > 0 } header ? new XElement("header", header) : null,
            instruction is null ? null : new XElement("instruction", new XCData(instruction)),
            options.IncludeFileSummary ? new XElement("file_summary",
                new XAttribute("count", files.Count),
                new XAttribute("characters", files.Sum(file => file.CharacterCount)),
                new XAttribute("tokens", files.Sum(file => file.TokenCount)),
                new XElement("top_files", TopFiles(files, options.TopFileCount).Select(file => new XElement("file", new XAttribute("path", file.RelativePath), new XAttribute("tokens", file.TokenCount))))) : null,
            options.IncludeDirectoryStructure ? new XElement("directory_structure",
                files.Select(file => new XElement("file", file.RelativePath)),
                emptyDirectories.Select(directory => new XElement("empty_directory", directory))) : null,
            new XElement("files", files.Select(file => new XElement("file", new XAttribute("path", file.RelativePath), new XCData(file.Content)))),
            gitDiffs is null ? null : new XElement("git_diffs", new XCData(gitDiffs)),
            gitLogs is null ? null : new XElement("git_logs", new XCData(gitLogs)));
        return root.ToString(SaveOptions.None);
    }

    private static string RenderMarkdown(IReadOnlyList<PackedFile> files, PackOptions options, string? gitDiffs, string? gitLogs, IReadOnlyList<string> emptyDirectories, string? instruction)
    {
        var builder = new StringBuilder("# Codemap\n\n");
        if (options.HeaderText is { Length: > 0 } header)
        {
            builder.AppendLine(header).AppendLine();
        }
        if (instruction is not null)
        {
            builder.AppendLine("## Instruction").AppendLine().AppendLine(instruction).AppendLine();
        }
        if (options.IncludeFileSummary)
        {
            builder.AppendLine("## Repository Summary");
            builder.AppendLine($"- Files: {files.Count}");
            builder.AppendLine($"- Characters: {files.Sum(file => file.CharacterCount)}");
            builder.AppendLine($"- Tokens: {files.Sum(file => file.TokenCount)}");
            builder.AppendLine();
            builder.AppendLine("## Top Files by Tokens");
            foreach (var file in TopFiles(files, options.TopFileCount))
            {
                builder.AppendLine($"- `{file.RelativePath}` ({file.TokenCount} tokens)");
            }
            builder.AppendLine();
        }
        if (options.IncludeDirectoryStructure)
        {
            builder.AppendLine("## Files");
            builder.AppendLine(string.Join('\n', files.Select(file => $"- `{file.RelativePath}` ({file.TokenCount} tokens)")));
            if (emptyDirectories.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine("## Empty Directories");
                foreach (var directory in emptyDirectories)
                {
                    builder.AppendLine($"- `{directory}/`");
                }
            }
        }
        foreach (var file in files)
        {
            builder.AppendLine($"\n## {file.RelativePath}\n\n```{LanguageFor(file.RelativePath)}\n{file.Content}\n```");
        }
        if (gitDiffs is not null) builder.AppendLine($"\n## Git diff\n\n```diff\n{gitDiffs}\n```");
        if (gitLogs is not null) builder.AppendLine($"\n## Git log\n\n```text\n{gitLogs}\n```");
        return builder.ToString();
    }

    private static string RenderPlain(IReadOnlyList<PackedFile> files, PackOptions options, string? instruction)
    {
        var builder = new StringBuilder();
        if (options.HeaderText is { Length: > 0 } header)
        {
            builder.AppendLine(header).AppendLine();
        }
        if (instruction is not null)
        {
            builder.AppendLine("===== instruction =====");
            builder.AppendLine(instruction).AppendLine();
        }
        foreach (var file in files)
        {
            builder.AppendLine($"===== {file.RelativePath} =====");
            builder.AppendLine(file.Content);
        }
        return builder.ToString();
    }

    private static bool TryReadText(string path, out string content)
    {
        content = string.Empty;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Contains((byte)0)) return false;
            content = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string LanguageFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "csharp", ".js" or ".jsx" => "javascript", ".ts" or ".tsx" => "typescript", ".py" => "python",
        ".java" => "java", ".go" => "go", ".rs" => "rust", ".json" => "json", ".html" => "html", ".css" => "css",
        ".xml" => "xml", ".md" => "markdown", ".sh" or ".bash" => "bash", _ => string.Empty
    };

    private static string Normalize(string path) => path.Replace('\\', '/');

    // Long runs of base64-like characters (at least one digit or '+', '/' or '=' padding).
    private static readonly Regex Base64Run = new(@"(?<![A-Za-z0-9+/])(?=[A-Za-z0-9+/]*[0-9+/])[A-Za-z0-9+/]{200,}={0,2}", RegexOptions.CultureInvariant);
}
