using CrystalCode.Integrations.GitHub.Issues;

namespace CrystalCode.Integrations.GitHub.Tests.Issues;

public sealed class GitHubIssuesTests
{
    private static readonly GitHubRepository Repository = GitHubRepository.Parse("acme/demo");

    [Fact]
    public async Task SearchAsync_IssueQuery_IsScopedAndEncodesTheQuery()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Json("""{"total_count":0,"items":[]}"""));
        var client = TestClients.Create(handler);

        await GitHubIssues.SearchAsync(
            client,
            Repository,
            "startup failure",
            GitHubIssueSearchKind.Issue,
            GitHubIssueSearchState.Open,
            5,
            CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("GET", request.Method);
        Assert.EndsWith("/search/issues", request.Uri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("q=startup%20failure%20repo%3Aacme%2Fdemo%20is%3Aissue%20is%3Aopen", request.Uri.Query, StringComparison.Ordinal);
        Assert.Contains("per_page=5", request.Uri.Query, StringComparison.Ordinal);
        Assert.Contains("sort=updated", request.Uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchAsync_PullRequestAllStates_UsesPullRequestQualifier()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Json("""{"total_count":0,"items":[]}"""));
        var client = TestClients.Create(handler);

        await GitHubIssues.SearchAsync(
            client,
            Repository,
            "authentication",
            GitHubIssueSearchKind.PullRequest,
            GitHubIssueSearchState.All,
            10,
            CancellationToken.None);

        var query = Uri.UnescapeDataString(handler.Requests[0].Uri!.Query);
        Assert.Contains("repo:acme/demo is:pr", query, StringComparison.Ordinal);
        Assert.DoesNotContain("is:open", query, StringComparison.Ordinal);
        Assert.Contains("per_page=10", query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("repo:other/private")]
    [InlineData("")]
    public async Task SearchAsync_InvalidOrUnscopedQuery_IsRejected(string query)
    {
        var handler = new FakeHttpMessageHandler();
        var client = TestClients.Create(handler);

        await Assert.ThrowsAsync<ArgumentException>(() => GitHubIssues.SearchAsync(
            client,
            Repository,
            query,
            GitHubIssueSearchKind.Issue,
            GitHubIssueSearchState.Open,
            5,
            CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SearchAsync_ExcessiveLimit_IsRejectedBeforeRequest()
    {
        var handler = new FakeHttpMessageHandler();
        var client = TestClients.Create(handler);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => GitHubIssues.SearchAsync(
            client,
            Repository,
            "startup",
            GitHubIssueSearchKind.Issue,
            GitHubIssueSearchState.Open,
            GitHubLimits.MaximumSearchResults + 1,
            CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetAsync_Number_UsesTheIssuePath()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Json("""{"number":7}"""));
        var client = TestClients.Create(handler);

        await GitHubIssues.GetAsync(client, Repository, 7, CancellationToken.None);

        Assert.Equal("https://api.github.test/repos/acme/demo/issues/7", handler.Requests[0].Uri!.ToString());
    }

    [Fact]
    public async Task CreateCommentAsync_Body_SendsJson()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Json("""{"id":1}"""));
        var client = TestClients.Create(handler);

        await GitHubIssues.CreateCommentAsync(client, Repository, 7, "Please reproduce.", CancellationToken.None);

        var request = handler.Requests[0];
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://api.github.test/repos/acme/demo/issues/7/comments", request.Uri!.ToString());
        Assert.Contains("\"body\":\"Please reproduce.\"", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateCommentAsync_EmptyBody_IsRejected()
    {
        var client = TestClients.Create(new FakeHttpMessageHandler());

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            GitHubIssues.CreateCommentAsync(client, Repository, 7, " ", CancellationToken.None));

        Assert.StartsWith("GitHub comment body is required.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetLabelsAsync_Labels_ReplacesTheList()
    {
        var handler = new FakeHttpMessageHandler().Respond(TestResponses.Json("[]"));
        var client = TestClients.Create(handler);

        await GitHubIssues.SetLabelsAsync(client, Repository, 7, ["bug"], CancellationToken.None);

        var request = handler.Requests[0];
        Assert.Equal("PUT", request.Method);
        Assert.EndsWith("/issues/7/labels", request.Uri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("\"labels\":[\"bug\"]", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListCommentsAsync_NextOnTheSameHost_MergesPages()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(TestResponses.Json("[{\"id\":1}]", "<https://api.github.test/repos/acme/demo/issues/7/comments?page=2>; rel=\"next\""))
            .Respond(TestResponses.Json("[{\"id\":2}]"));
        var client = TestClients.Create(handler);

        var response = await GitHubIssues.ListCommentsAsync(client, Repository, 7, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("per_page=" + GitHubLimits.CommentsPerPage, handler.Requests[0].Uri!.Query, StringComparison.Ordinal);
        Assert.Contains("page=2", handler.Requests[1].Uri!.Query, StringComparison.Ordinal);
        Assert.Contains("\"id\":1", response.Body, StringComparison.Ordinal);
        Assert.Contains("\"id\":2", response.Body, StringComparison.Ordinal);
        Assert.False(response.Truncated);
    }

    [Fact]
    public async Task ListCommentsAsync_NextOnAnotherHost_FailsWithoutFollowing()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(TestResponses.Json("[{\"id\":1}]", "<https://evil.test/comments?page=2>; rel=\"next\""));
        var client = TestClients.Create(handler);

        var exception = await Assert.ThrowsAsync<GitHubException>(() =>
            GitHubIssues.ListCommentsAsync(client, Repository, 7, CancellationToken.None));

        Assert.Single(handler.Requests);
        Assert.Equal("GitHub comment list is incomplete.", exception.Message);
        Assert.DoesNotContain("evil.test", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListCommentsAsync_MoreCommentsThanTheCap_FailsBeforeTheNextPage()
    {
        var handler = new FakeHttpMessageHandler();
        for (var page = 1; page <= GitHubLimits.MaximumCommentPages; page++)
        {
            handler.Respond(TestResponses.Json(
                $"[{{\"id\":{page}}}]",
                $"<https://api.github.test/repos/acme/demo/issues/7/comments?page={page + 1}>; rel=\"next\""));
        }

        var client = TestClients.Create(handler);

        var exception = await Assert.ThrowsAsync<GitHubException>(() =>
            GitHubIssues.ListCommentsAsync(client, Repository, 7, CancellationToken.None));

        Assert.Equal(GitHubLimits.MaximumCommentPages, handler.Requests.Count);
        Assert.Equal($"GitHub comment list exceeded {GitHubLimits.MaximumComments} comments.", exception.Message);
    }

    [Fact]
    public async Task ListCommentsAsync_CombinedListOverTheBudget_Fails()
    {
        var body = "[" + new string(' ', GitHubLimits.MaximumResponseBytes - 2) + "]";
        var handler = new FakeHttpMessageHandler();
        for (var page = 1; page <= 6; page++)
        {
            handler.Respond(TestResponses.Json(
                body,
                $"<https://api.github.test/repos/acme/demo/issues/7/comments?page={page + 1}>; rel=\"next\""));
        }

        var client = TestClients.Create(handler);

        var exception = await Assert.ThrowsAsync<GitHubException>(() =>
            GitHubIssues.ListCommentsAsync(client, Repository, 7, CancellationToken.None));

        Assert.Equal(6, handler.Requests.Count);
        Assert.Equal("GitHub comment list exceeded 5 MiB.", exception.Message);
    }
}
