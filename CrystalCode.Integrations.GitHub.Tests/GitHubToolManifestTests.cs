using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrystalCode.Integrations.GitHub.Tests;

public sealed class GitHubToolManifestTests
{
    [Fact]
    public void ToolsJson_DeclaresADotnetRunner()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tools.json")));
        var root = document.RootElement;

        Assert.Equal("dotnet", root.GetProperty("runner").GetString());
        Assert.Equal("CrystalCode.Integrations.GitHub.Tools.dll", root.GetProperty("assembly").GetString());
        Assert.False(root.TryGetProperty("command", out _));

        var tools = root.GetProperty("tools");
        Assert.Equal(JsonValueKind.Object, tools.ValueKind);

        var expectedNames = new[]
        {
            "github_request",
            "github_issue_search",
            "github_issue_get",
            "github_issue_comments",
            "github_issue_comment",
            "github_issue_labels",
            "github_pull_get",
            "github_pull_diff",
            "github_pull_review",
            "github_event_show",
            "github_repo_tree",
            "github_repo_file"
        };
        Assert.Equal(
            expectedNames.OrderBy(name => name, StringComparer.Ordinal),
            tools.EnumerateObject().Select(tool => tool.Name).OrderBy(name => name, StringComparer.Ordinal));

        Assert.Equal("work", tools.GetProperty("github_pull_review").GetProperty("catalogs")[0].GetString());
        Assert.Equal(1, tools.GetProperty("github_pull_review").GetProperty("catalogs").GetArrayLength());
        Assert.Equal("work", tools.GetProperty("github_request").GetProperty("catalogs")[0].GetString());
        Assert.Equal(2, tools.GetProperty("github_issue_search").GetProperty("catalogs").GetArrayLength());
        Assert.Equal("work", tools.GetProperty("github_issue_comment").GetProperty("catalogs")[0].GetString());
        Assert.Equal("work", tools.GetProperty("github_issue_labels").GetProperty("catalogs")[0].GetString());
        Assert.Equal(2, tools.GetProperty("github_issue_get").GetProperty("catalogs").GetArrayLength());
        Assert.Equal(2, tools.GetProperty("github_issue_comments").GetProperty("catalogs").GetArrayLength());
        Assert.Equal(2, tools.GetProperty("github_pull_get").GetProperty("catalogs").GetArrayLength());
        Assert.Equal(2, tools.GetProperty("github_event_show").GetProperty("catalogs").GetArrayLength());
        Assert.Equal("output", tools.GetProperty("github_pull_diff").GetProperty("pathArguments")[0].GetString());
        Assert.Equal(2, tools.GetProperty("github_pull_diff").GetProperty("catalogs").GetArrayLength());
        Assert.Equal(2, tools.GetProperty("github_repo_tree").GetProperty("catalogs").GetArrayLength());
        Assert.Equal(2, tools.GetProperty("github_repo_file").GetProperty("catalogs").GetArrayLength());
    }

    [Fact]
    public void PromptAttachments_ReferenceOnlyDeclaredTools()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tools.json")));
        var tools = document.RootElement.GetProperty("tools");
        var promptDirectory = Path.Combine(AppContext.BaseDirectory, "prompt-attachments");
        var referencedTools = Directory.GetFiles(promptDirectory, "*.md", SearchOption.AllDirectories)
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"\bgithub_[a-z0-9_]+\b")
                .Select(match => match.Value))
            .Distinct(StringComparer.Ordinal);

        foreach (var tool in referencedTools)
        {
            Assert.True(tools.TryGetProperty(tool, out _), $"Prompt references undeclared GitHub tool '{tool}'.");
        }
    }
}
