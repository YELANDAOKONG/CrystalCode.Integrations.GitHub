using System.Text.Json.Nodes;

using CrystalCode.Integrations.GitHub;

namespace CrystalCode.Integrations.GitHub.PullRequests;

/// <summary>
/// Pull request reads and reviews. Other pull request endpoints use
/// <see cref="GitHubClient.SendAsync"/>.
/// </summary>
public static class GitHubPullRequests
{
    public static Task<GitHubResponse> GetAsync(
        GitHubClient client,
        GitHubRepository repository,
        int number,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.SendAsync(new GitHubRequest(HttpMethod.Get, GitHubPaths.Pull(repository, number)), cancellationToken);
    }

    public static Task<GitHubResponse> GetDiffAsync(
        GitHubClient client,
        GitHubRepository repository,
        int number,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var request = new GitHubRequest(
            HttpMethod.Get,
            GitHubPaths.Pull(repository, number),
            accept: GitHubLimits.DiffAccept);
        return client.SendAsync(request, cancellationToken);
    }

    public static Task<GitHubResponse> CreateReviewAsync(
        GitHubClient client,
        GitHubRepository repository,
        int number,
        string body,
        PullRequestReviewEvent reviewEvent,
        string? commitId,
        CancellationToken cancellationToken) =>
        CreateReviewAsync(client, repository, number, body, reviewEvent, commitId, null, cancellationToken);

    public static Task<GitHubResponse> CreateReviewAsync(
        GitHubClient client,
        GitHubRepository repository,
        int number,
        string body,
        PullRequestReviewEvent reviewEvent,
        string? commitId,
        IReadOnlyList<PullRequestReviewComment>? comments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(repository);
        if (string.IsNullOrWhiteSpace(body))
        {
            throw new ArgumentException("GitHub review body is required.", nameof(body));
        }

        if (body.Length > GitHubLimits.MaximumBodyCharacters)
        {
            throw new ArgumentException("GitHub review body exceeded 65536 characters.", nameof(body));
        }

        if (commitId is not null && !IsCommit(commitId))
        {
            throw new ArgumentException("GitHub commit id must be 7–64 hexadecimal characters.", nameof(commitId));
        }

        if (comments is { Count: > 0 } && (commitId is null || !IsFullCommit(commitId)))
        {
            throw new ArgumentException("A full commit SHA is required when adding line comments.", nameof(commitId));
        }

        var payload = new JsonObject
        {
            ["body"] = body,
            ["event"] = EventName(reviewEvent)
        };
        if (commitId is not null)
        {
            payload["commit_id"] = commitId;
        }

        if (comments is { Count: > 0 })
        {
            var commentArray = new JsonArray();
            foreach (var comment in comments)
            {
                ValidateComment(comment);
                var item = new JsonObject
                {
                    ["path"] = comment.Path,
                    ["line"] = comment.Line,
                    ["side"] = comment.Side,
                    ["body"] = comment.Body
                };
                if (comment.StartLine is not null)
                {
                    item["start_line"] = comment.StartLine.Value;
                    item["start_side"] = comment.StartSide;
                }

                commentArray.Add(item);
            }

            payload["comments"] = commentArray;
        }

        var request = new GitHubRequest(
            HttpMethod.Post,
            GitHubPaths.Pull(repository, number) + "/reviews",
            payload.ToJsonString());
        return client.SendAsync(request, cancellationToken);
    }

    private static string EventName(PullRequestReviewEvent reviewEvent) => reviewEvent switch
    {
        PullRequestReviewEvent.Comment => "COMMENT",
        PullRequestReviewEvent.Approve => "APPROVE",
        PullRequestReviewEvent.RequestChanges => "REQUEST_CHANGES",
        _ => throw new ArgumentOutOfRangeException(nameof(reviewEvent))
    };

    private static void ValidateComment(PullRequestReviewComment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        if (string.IsNullOrWhiteSpace(comment.Path)
            || comment.Path.StartsWith('/')
            || comment.Path.Contains('\\')
            || comment.Path.Contains('\0')
            || comment.Path.Contains('\r')
            || comment.Path.Contains('\n')
            || comment.Path.Split('/').Any(segment => segment.Length == 0 || segment is "." or ".."))
        {
            throw new ArgumentException("Review comment path must be a repository-relative path.", nameof(comment));
        }

        if (comment.Line < 1 || !IsSide(comment.Side))
        {
            throw new ArgumentException("Review comment line must be positive and side must be LEFT or RIGHT.", nameof(comment));
        }

        if (string.IsNullOrWhiteSpace(comment.Body) || comment.Body.Length > GitHubLimits.MaximumBodyCharacters)
        {
            throw new ArgumentException("Review comment body must be 1–65536 characters.", nameof(comment));
        }

        if (comment.StartLine is null)
        {
            if (comment.StartSide is not null)
            {
                throw new ArgumentException("Review comment start_side requires start_line.", nameof(comment));
            }

            return;
        }

        if (comment.StartLine < 1
            || !IsSide(comment.StartSide)
            || (comment.StartSide == comment.Side && comment.StartLine > comment.Line))
        {
            throw new ArgumentException(
                "Review comment start_line must be positive and start_side must be LEFT or RIGHT; within one side, start_line cannot exceed line.",
                nameof(comment));
        }
    }

    private static bool IsSide(string? side) => side is "LEFT" or "RIGHT";

    private static bool IsFullCommit(string commitId) =>
        commitId.Length is 40 or 64
        && commitId.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F'));

    private static bool IsCommit(string commitId)
    {
        if (commitId.Length < GitHubLimits.MinimumCommitCharacters
            || commitId.Length > GitHubLimits.MaximumCommitCharacters)
        {
            return false;
        }

        foreach (var character in commitId)
        {
            if (character is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F'))
            {
                continue;
            }

            return false;
        }

        return true;
    }
}
