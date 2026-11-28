using System.Text.Json;

using Crystal.Tools;

using CrystalCode.Integrations.GitHub.PullRequests;

namespace CrystalCode.Integrations.GitHub.Tools;

/// <summary>Creates one pull request review in <c>GITHUB_REPOSITORY</c>.</summary>
public sealed class GitHubPullReviewTool : ITool
{
    private static readonly ToolDefinition Cached = GitHubTool.Define(
        "github_pull_review",
        "Create one pull request review in GITHUB_REPOSITORY, optionally with inline comments on diff lines.",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "number": { "type": "integer", "minimum": 1 },
            "body": { "type": "string" },
            "event": { "type": "string", "enum": ["comment", "approve", "request-changes"] },
            "commit": { "type": "string" },
            "comments": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": {
                  "path": { "type": "string", "minLength": 1 },
                  "line": { "type": "integer", "minimum": 1 },
                  "side": { "type": "string", "enum": ["LEFT", "RIGHT"] },
                  "body": { "type": "string", "minLength": 1 },
                  "start_line": { "type": "integer", "minimum": 1 },
                  "start_side": { "type": "string", "enum": ["LEFT", "RIGHT"] }
                },
                "required": ["path", "line", "side", "body"]
              }
            }
          },
          "required": ["number", "body", "event"]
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
        var response = await GitHubPullRequests.CreateReviewAsync(
            client,
            repository,
            GitHubArguments.Number(arguments),
            GitHubArguments.Required(arguments, "body"),
            ReviewEvent(GitHubArguments.Required(arguments, "event")),
            GitHubArguments.Optional(arguments, "commit"),
            ReviewComments(arguments),
            cancellationToken).ConfigureAwait(false);
        return GitHubTool.Text(response);
    }

    private static IReadOnlyList<PullRequestReviewComment>? ReviewComments(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("comments", out var comments))
        {
            return null;
        }

        if (comments.ValueKind != JsonValueKind.Array)
        {
            throw new GitHubException("Review comments must be an array.");
        }

        var result = new List<PullRequestReviewComment>();
        foreach (var comment in comments.EnumerateArray())
        {
            if (comment.ValueKind != JsonValueKind.Object)
            {
                throw new GitHubException("Each review comment must be an object.");
            }

            var path = GitHubArguments.Required(comment, "path");
            var line = PositiveInteger(comment, "line");
            var side = GitHubArguments.Required(comment, "side");
            var body = GitHubArguments.Required(comment, "body");
            var startLine = comment.TryGetProperty("start_line", out _)
                ? PositiveInteger(comment, "start_line")
                : (int?)null;
            var startSide = GitHubArguments.Optional(comment, "start_side");
            result.Add(new PullRequestReviewComment(path, line, side, body, startLine, startSide));
        }

        return result;
    }

    private static int PositiveInteger(JsonElement arguments, string name)
    {
        if (!arguments.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out var number)
            || number < 1)
        {
            throw new GitHubException($"{name} must be a positive integer.");
        }

        return number;
    }

    private static PullRequestReviewEvent ReviewEvent(string value) => value switch
    {
        "comment" => PullRequestReviewEvent.Comment,
        "approve" => PullRequestReviewEvent.Approve,
        "request-changes" => PullRequestReviewEvent.RequestChanges,
        _ => throw new GitHubException("Review event must be comment, approve, or request-changes.")
    };
}
