using System.Text.Json;

using CrystalCode.Integrations.GitHub.PullRequests;

namespace CrystalCode.Integrations.GitHub.Tests.PullRequests;

public sealed class GitHubPullRequestsTests
{
    private static readonly GitHubRepository Repository = GitHubRepository.Parse("acme/demo");

    [Fact]
    public async Task GetDiffAsync_Number_RequestsTheDiffMediaType()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Text("diff --git a/A b/A\n", GitHubLimits.DiffAccept));
        var client = TestClients.Create(handler);

        var response = await GitHubPullRequests.GetDiffAsync(client, Repository, 4, CancellationToken.None);

        Assert.Equal(GitHubLimits.DiffAccept, handler.Requests[0].Header("Accept"));
        Assert.Equal("https://api.github.test/repos/acme/demo/pulls/4", handler.Requests[0].Uri!.ToString());
        Assert.Contains("diff --git", response.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateReviewAsync_Comment_SendsTheEvent()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Json("""{"id":9}"""));
        var client = TestClients.Create(handler);

        await GitHubPullRequests.CreateReviewAsync(
            client,
            Repository,
            4,
            "One issue.",
            PullRequestReviewEvent.RequestChanges,
            "0123456789abcdef",
            CancellationToken.None);

        var request = handler.Requests[0];
        Assert.Equal("POST", request.Method);
        Assert.EndsWith("/pulls/4/reviews", request.Uri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("\"event\":\"REQUEST_CHANGES\"", request.Body, StringComparison.Ordinal);
        Assert.Contains("\"commit_id\":\"0123456789abcdef\"", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateReviewAsync_WithLineComments_SendsStructuredDiffLocations()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Json("""{"id":9}"""));
        var client = TestClients.Create(handler);
        var commit = new string('a', 40);
        var comments = new[]
        {
            new PullRequestReviewComment("src/App.cs", 18, "RIGHT", "Handle the null case."),
            new PullRequestReviewComment("src/App.cs", 12, "RIGHT", "Clarify this block.", 10, "RIGHT")
        };

        await GitHubPullRequests.CreateReviewAsync(
            client,
            Repository,
            4,
            "Please address these findings.",
            PullRequestReviewEvent.Comment,
            commit,
            comments,
            CancellationToken.None);

        using var payload = JsonDocument.Parse(handler.Requests[0].Body);
        var request = handler.Requests[0];
        Assert.Equal("POST", request.Method);
        Assert.EndsWith("/pulls/4/reviews", request.Uri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(commit, payload.RootElement.GetProperty("commit_id").GetString());
        var submittedComments = payload.RootElement.GetProperty("comments");
        Assert.Equal(2, submittedComments.GetArrayLength());
        Assert.Equal("src/App.cs", submittedComments[0].GetProperty("path").GetString());
        Assert.Equal(18, submittedComments[0].GetProperty("line").GetInt32());
        Assert.Equal("RIGHT", submittedComments[0].GetProperty("side").GetString());
        Assert.Equal(10, submittedComments[1].GetProperty("start_line").GetInt32());
        Assert.Equal("RIGHT", submittedComments[1].GetProperty("start_side").GetString());
    }

    [Fact]
    public async Task CreateReviewAsync_WithLineComments_RequiresFullCommitSha()
    {
        var handler = new FakeHttpMessageHandler();
        var client = TestClients.Create(handler);

        await Assert.ThrowsAsync<ArgumentException>(() => GitHubPullRequests.CreateReviewAsync(
            client,
            Repository,
            4,
            "Review summary.",
            PullRequestReviewEvent.Comment,
            "0123456789abcdef",
            [new PullRequestReviewComment("src/App.cs", 18, "RIGHT", "Fix this.")],
            CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("../outside.cs", 10, "RIGHT", null, null)]
    [InlineData("src/App.cs", 0, "RIGHT", null, null)]
    [InlineData("src/App.cs", 10, "MIDDLE", null, null)]
    [InlineData("src/App.cs", 10, "RIGHT", 12, "RIGHT")]
    [InlineData("src/App.cs", 10, "RIGHT", 8, null)]
    public async Task CreateReviewAsync_WithInvalidLineComment_DoesNotSendRequest(
        string path,
        int line,
        string side,
        int? startLine,
        string? startSide)
    {
        var handler = new FakeHttpMessageHandler();
        var client = TestClients.Create(handler);

        await Assert.ThrowsAsync<ArgumentException>(() => GitHubPullRequests.CreateReviewAsync(
            client,
            Repository,
            4,
            "Review summary.",
            PullRequestReviewEvent.Comment,
            new string('a', 40),
            [new PullRequestReviewComment(path, line, side, "Comment.", startLine, startSide)],
            CancellationToken.None));

        Assert.Empty(handler.Requests);
    }
}
