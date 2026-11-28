namespace CrystalCode.Integrations.GitHub.PullRequests;

public sealed record PullRequestReviewComment(
    string Path,
    int Line,
    string Side,
    string Body,
    int? StartLine = null,
    string? StartSide = null);
