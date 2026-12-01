using Codemap.Core;

namespace Codemap.Tests;

public sealed class PatchContextTests
{
    [Fact]
    public void Wrap_Markdown_PrependsPatchInstructions()
    {
        var wrapped = PatchContext.Wrap("class Sample {}", OutputFormat.Markdown);

        wrapped.ShouldStartWith("# Simple Patch Script Generator Skill");
        wrapped.ShouldContain("class Sample {}");
    }

    [Fact]
    public void Wrap_Json_AddsPatchInstructionsField()
    {
        var wrapped = PatchContext.Wrap("{\"files\":[]}", OutputFormat.Json);

        wrapped.ShouldContain("\"patchInstructions\"");
        wrapped.ShouldContain("\"files\"");
    }

    [Fact]
    public void Wrap_Xml_AddsPatchInstructionsElement()
    {
        var wrapped = PatchContext.Wrap("<codemap />", OutputFormat.Xml);

        wrapped.ShouldContain("<patch_instructions>");
    }
}
