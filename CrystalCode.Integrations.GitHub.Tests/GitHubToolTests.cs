using System.Text.Json;

using Crystal.Tools;

using CrystalCode.Integrations.GitHub.Tools;

namespace CrystalCode.Integrations.GitHub.Tests;

public sealed class GitHubToolTests
{
    [Fact]
    public void Definitions_UseDistinctNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in Tools())
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Definition.Name));
            Assert.False(string.IsNullOrWhiteSpace(tool.Definition.Description));
            var input = Assert.IsType<JsonToolInput>(tool.Definition.Input);
            Assert.Equal(JsonValueKind.Object, input.Schema.ValueKind);
            Assert.True(names.Add(tool.Definition.Name));
        }

        Assert.Equal(12, names.Count);
        Assert.Contains("github_request", names);
        Assert.Contains("github_issue_search", names);
        Assert.Contains("github_event_show", names);
        Assert.Contains("github_repo_tree", names);
        Assert.Contains("github_repo_file", names);
    }

    [Fact]
    public void PullReviewDefinition_SupportsLineComments()
    {
        var tool = new GitHubPullReviewTool();
        var input = Assert.IsType<JsonToolInput>(tool.Definition.Input);
        var comments = input.Schema.GetProperty("properties").GetProperty("comments");
        var commentProperties = comments.GetProperty("items").GetProperty("properties");

        Assert.True(commentProperties.TryGetProperty("path", out _));
        Assert.True(commentProperties.TryGetProperty("line", out _));
        Assert.True(commentProperties.TryGetProperty("side", out _));
        Assert.True(commentProperties.TryGetProperty("start_line", out _));
        Assert.True(commentProperties.TryGetProperty("start_side", out _));
    }

    [Fact]
    public async Task InvokeAsync_MissingNumber_ReturnsFailure()
    {
        GitHubTool.ReadEnvironment = static () => new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GITHUB_TOKEN"] = "test-token",
            ["GITHUB_REPOSITORY"] = "acme/demo"
        };
        try
        {
            var output = await new GitHubIssueGetTool().InvokeAsync(
                new ToolCall("call-1", "github_issue_get", "{}", ToolInputKind.Json),
                CancellationToken.None);

            Assert.Equal(ToolResultStatus.Failure, output.Status);
            Assert.Contains("numbers start at 1", output.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("test-token", output.Text, StringComparison.Ordinal);
        }
        finally
        {
            GitHubTool.UseProcessEnvironment();
        }
    }

    [Fact]
    public async Task InvokeAsync_MissingToken_ReturnsFailure()
    {
        GitHubTool.ReadEnvironment = static () => new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            var output = await new GitHubIssueGetTool().InvokeAsync(
                new ToolCall("call-1", "github_issue_get", """{"number":1}""", ToolInputKind.Json),
                CancellationToken.None);

            Assert.Equal(ToolResultStatus.Failure, output.Status);
            Assert.Contains("GITHUB_TOKEN", output.Text, StringComparison.Ordinal);
        }
        finally
        {
            GitHubTool.UseProcessEnvironment();
        }
    }

    private static IEnumerable<ITool> Tools()
    {
        yield return new GitHubRequestTool();
        yield return new GitHubIssueSearchTool();
        yield return new GitHubIssueGetTool();
        yield return new GitHubIssueCommentsTool();
        yield return new GitHubIssueCommentTool();
        yield return new GitHubIssueLabelsTool();
        yield return new GitHubPullGetTool();
        yield return new GitHubPullDiffTool();
        yield return new GitHubPullReviewTool();
        yield return new GitHubEventShowTool();
        yield return new GitHubRepoTreeTool();
        yield return new GitHubRepoFileTool();
    }
}
