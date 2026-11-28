using System.Text.Json;

using Crystal.Tools;

using CrystalCode.Integrations.GitHub.Issues;

namespace CrystalCode.Integrations.GitHub.Tools;

/// <summary>Searches issues or pull requests in the current repository.</summary>
public sealed class GitHubIssueSearchTool : ITool
{
    private static readonly ToolDefinition Cached = GitHubTool.Define(
        "github_issue_search",
        "Search issues or pull requests in GITHUB_REPOSITORY. The query is automatically restricted to this repository.",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "query": { "type": "string", "minLength": 1, "maxLength": 256 },
            "kind": { "type": "string", "enum": ["issue", "pull-request"] },
            "state": { "type": "string", "enum": ["open", "closed", "all"], "default": "open" },
            "limit": { "type": "integer", "minimum": 1, "maximum": 10, "default": 5 }
          },
          "required": ["query", "kind"]
        }
        """);

    public ToolDefinition Definition => Cached;

    public ValueTask<ToolOutput> InvokeAsync(ToolCall call, CancellationToken cancellationToken = default) =>
        GitHubTool.InvokeApiAsync(call, RunAsync, cancellationToken);

    private static async Task<string> RunAsync(
        GitHubClient client,
        GitHubRepository repository,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var kind = GitHubArguments.Required(arguments, "kind") switch
        {
            "issue" => GitHubIssueSearchKind.Issue,
            "pull-request" => GitHubIssueSearchKind.PullRequest,
            _ => throw new GitHubException("Search kind must be issue or pull-request.")
        };
        var state = GitHubArguments.Optional(arguments, "state") switch
        {
            null or "open" => GitHubIssueSearchState.Open,
            "closed" => GitHubIssueSearchState.Closed,
            "all" => GitHubIssueSearchState.All,
            _ => throw new GitHubException("Search state must be open, closed, or all.")
        };
        var limit = arguments.TryGetProperty("limit", out var value)
            ? value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed)
                ? parsed
                : throw new GitHubException("limit must be an integer.")
            : 5;
        var response = await GitHubIssues.SearchAsync(
            client,
            repository,
            GitHubArguments.Required(arguments, "query"),
            kind,
            state,
            limit,
            cancellationToken).ConfigureAwait(false);
        return GitHubTool.Text(response);
    }
}
