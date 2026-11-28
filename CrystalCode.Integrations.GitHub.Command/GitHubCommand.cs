using System.Globalization;

using CrystalCode.Integrations.GitHub;
using CrystalCode.Integrations.GitHub.Actions;
using CrystalCode.Integrations.GitHub.Issues;
using CrystalCode.Integrations.GitHub.PullRequests;

namespace CrystalCode.Integrations.GitHub.Command;

/// <summary>
/// Command line for GitHub reads and writes. Endpoints without a subcommand
/// go through <c>request</c>.
/// </summary>
public static class GitHubCommand
{
    public const string Usage =
        """
        CrystalCode.Integrations.GitHub.Command request (<METHOD> <PATH> | --method <METHOD> --path <PATH>) [--body-file <PATH> | --body <JSON>] [--accept <MEDIA>]
        CrystalCode.Integrations.GitHub.Command issue search (<QUERY> | --query <QUERY>) [--kind <issue|pull-request>] [--state <open|closed|all>] [--limit <COUNT>]
        CrystalCode.Integrations.GitHub.Command issue get (<NUMBER> | --number <NUMBER>)
        CrystalCode.Integrations.GitHub.Command issue comments (<NUMBER> | --number <NUMBER>)
        CrystalCode.Integrations.GitHub.Command issue comment (<NUMBER> | --number <NUMBER>) (--body-file <PATH> | --body <TEXT>)
        CrystalCode.Integrations.GitHub.Command issue labels (<NUMBER> | --number <NUMBER>) --add <LABELS> | --set <LABELS>
        CrystalCode.Integrations.GitHub.Command pull get (<NUMBER> | --number <NUMBER>)
        CrystalCode.Integrations.GitHub.Command pull diff (<NUMBER> | --number <NUMBER>) [--output <PATH>]
        CrystalCode.Integrations.GitHub.Command pull review (<NUMBER> | --number <NUMBER>) --event <comment|approve|request-changes> (--body-file <PATH> | --body <TEXT>) [--commit <SHA>]
        CrystalCode.Integrations.GitHub.Command event show
        """;

    public static async Task<int> RunAsync(
        string[] args,
        IReadOnlyDictionary<string, string?> environment,
        Func<HttpClient> httpFactory,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(httpFactory);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args.Length == 0 || args[0] is not ("request" or "issue" or "pull" or "event"))
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 1;
        }

        try
        {
            if (args[0] == "event")
            {
                var context = GitHubActions.Read(environment);
                await EventAsync(context, args, output, cancellationToken).ConfigureAwait(false);
                return 0;
            }

            var session = GitHubActions.ReadApi(environment);
            using var http = httpFactory();
            var client = session.CreateClient(http);
            switch (args[0])
            {
                case "request":
                    await RequestAsync(client, args, output, cancellationToken).ConfigureAwait(false);
                    break;
                case "issue":
                    await IssueAsync(client, session.Repository, args, output, cancellationToken).ConfigureAwait(false);
                    break;
                case "pull":
                    await PullAsync(client, session.Repository, args, output, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    await error.WriteLineAsync(Usage).ConfigureAwait(false);
                    return 1;
            }

            return 0;
        }
        catch (Exception exception) when (exception is GitHubException or ArgumentException)
        {
            await error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task RequestAsync(
        GitHubClient client,
        string[] args,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var parsed = Parse(args, 1);
        RequireOnly(parsed.Options, "--body-file", "--body", "--accept", "--method", "--path");
        var (method, path) = RequestTarget(parsed);
        var body = await OptionalBodyAsync(parsed.Options, cancellationToken).ConfigureAwait(false);
        var response = await client.SendAsync(
            new GitHubRequest(method, path, body, Option(parsed.Options, "--accept")),
            cancellationToken).ConfigureAwait(false);
        await WriteBodyAsync(output, response.Body).ConfigureAwait(false);
    }

    private static (HttpMethod Method, string Path) RequestTarget(ParsedArgs parsed)
    {
        var method = Option(parsed.Options, "--method");
        var path = Option(parsed.Options, "--path");
        if (method is not null || path is not null)
        {
            if (parsed.Positionals.Count != 0 || method is null || path is null)
            {
                throw new GitHubException("Use either method and path arguments or --method and --path.");
            }

            return (Method(method), path);
        }

        if (parsed.Positionals.Count != 2)
        {
            throw new GitHubException(Usage);
        }

        return (Method(parsed.Positionals[0]), parsed.Positionals[1]);
    }

    private static async Task IssueAsync(
        GitHubClient client,
        GitHubRepository repository,
        string[] args,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        if (args.Length < 2)
        {
            throw new GitHubException(Usage);
        }

        var parsed = Parse(args, 2);
        switch (args[1])
        {
            case "get":
                RequireOnly(parsed.Options, "--number");
                await WriteAsync(
                    output,
                    await GitHubIssues.GetAsync(client, repository, Number(parsed), cancellationToken)
                        .ConfigureAwait(false)).ConfigureAwait(false);
                return;
            case "search":
                RequireOnly(parsed.Options, "--query", "--kind", "--state", "--limit");
                await SearchIssuesAsync(client, repository, parsed, output, cancellationToken).ConfigureAwait(false);
                return;
            case "comments":
                RequireOnly(parsed.Options, "--number");
                await WriteAsync(
                    output,
                    await GitHubIssues.ListCommentsAsync(client, repository, Number(parsed), cancellationToken)
                        .ConfigureAwait(false)).ConfigureAwait(false);
                return;
            case "comment":
                RequireOnly(parsed.Options, "--number", "--body-file", "--body");
                var comment = await RequiredBodyAsync(parsed.Options, cancellationToken).ConfigureAwait(false);
                await WriteAsync(
                    output,
                    await GitHubIssues.CreateCommentAsync(
                        client,
                        repository,
                        Number(parsed),
                        comment,
                        cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
                return;
            case "labels":
                RequireOnly(parsed.Options, "--number", "--add", "--set");
                await LabelsAsync(client, repository, parsed, output, cancellationToken).ConfigureAwait(false);
                return;
            default:
                throw new GitHubException(Usage);
        }
    }

    private static async Task SearchIssuesAsync(
        GitHubClient client,
        GitHubRepository repository,
        ParsedArgs parsed,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var queryOption = Option(parsed.Options, "--query");
        if ((queryOption is null && parsed.Positionals.Count != 1)
            || (queryOption is not null && parsed.Positionals.Count != 0))
        {
            throw new GitHubException("Use either a query argument or --query.");
        }

        var kind = Option(parsed.Options, "--kind") switch
        {
            null or "issue" => GitHubIssueSearchKind.Issue,
            "pull-request" => GitHubIssueSearchKind.PullRequest,
            _ => throw new GitHubException("Search kind must be issue or pull-request.")
        };
        var state = Option(parsed.Options, "--state") switch
        {
            null or "open" => GitHubIssueSearchState.Open,
            "closed" => GitHubIssueSearchState.Closed,
            "all" => GitHubIssueSearchState.All,
            _ => throw new GitHubException("Search state must be open, closed, or all.")
        };
        var limitText = Option(parsed.Options, "--limit");
        var limit = limitText is null
            ? 5
            : int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLimit)
                ? parsedLimit
                : throw new GitHubException("Search limit must be an integer from 1 to 10.");
        if (limit is < 1 or > GitHubLimits.MaximumSearchResults)
        {
            throw new GitHubException("Search limit must be an integer from 1 to 10.");
        }

        var response = await GitHubIssues.SearchAsync(
            client,
            repository,
            queryOption ?? parsed.Positionals[0],
            kind,
            state,
            limit,
            cancellationToken).ConfigureAwait(false);
        await WriteAsync(output, response).ConfigureAwait(false);
    }

    private static async Task LabelsAsync(
        GitHubClient client,
        GitHubRepository repository,
        ParsedArgs parsed,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var add = Option(parsed.Options, "--add");
        var set = Option(parsed.Options, "--set");
        if ((add is null && set is null) || (add is not null && set is not null))
        {
            throw new GitHubException("Use either --add or --set.");
        }

        var number = Number(parsed);
        var response = add is not null
            ? await GitHubIssues.AddLabelsAsync(client, repository, number, Labels(add, allowEmpty: false), cancellationToken)
                .ConfigureAwait(false)
            : await GitHubIssues.SetLabelsAsync(client, repository, number, Labels(set!, allowEmpty: true), cancellationToken)
                .ConfigureAwait(false);
        await WriteAsync(output, response).ConfigureAwait(false);
    }

    private static async Task PullAsync(
        GitHubClient client,
        GitHubRepository repository,
        string[] args,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        if (args.Length < 2)
        {
            throw new GitHubException(Usage);
        }

        var parsed = Parse(args, 2);
        switch (args[1])
        {
            case "get":
                RequireOnly(parsed.Options, "--number");
                await WriteAsync(
                    output,
                    await GitHubPullRequests.GetAsync(client, repository, Number(parsed), cancellationToken)
                        .ConfigureAwait(false)).ConfigureAwait(false);
                return;
            case "diff":
                RequireOnly(parsed.Options, "--number", "--output");
                var diff = await GitHubPullRequests.GetDiffAsync(
                    client,
                    repository,
                    Number(parsed),
                    cancellationToken).ConfigureAwait(false);
                if (Option(parsed.Options, "--output") is string outputPath)
                {
                    await WriteFileAsync(outputPath, diff.Body, cancellationToken).ConfigureAwait(false);
                    return;
                }

                await WriteBodyAsync(output, diff.Body).ConfigureAwait(false);
                return;
            case "review":
                RequireOnly(parsed.Options, "--number", "--event", "--body-file", "--body", "--commit");
                var review = await RequiredBodyAsync(parsed.Options, cancellationToken).ConfigureAwait(false);
                await WriteAsync(
                    output,
                    await GitHubPullRequests.CreateReviewAsync(
                        client,
                        repository,
                        Number(parsed),
                        review,
                        ReviewEvent(RequiredOption(parsed.Options, "--event")),
                        Option(parsed.Options, "--commit"),
                        cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
                return;
            default:
                throw new GitHubException(Usage);
        }
    }

    private static async Task EventAsync(
        GitHubActionsEnvironment context,
        string[] args,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        if (args.Length != 2 || args[1] != "show")
        {
            throw new GitHubException(Usage);
        }

        await WriteBodyAsync(output, await GitHubEventFile.ReadAsync(context.EventPath, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
    }

    private static async Task WriteAsync(TextWriter output, GitHubResponse response) =>
        await WriteBodyAsync(output, response.Body).ConfigureAwait(false);

    private static async Task WriteBodyAsync(TextWriter output, string body)
    {
        await output.WriteAsync(body).ConfigureAwait(false);
        if (body.Length == 0 || body[^1] != '\n')
        {
            await output.WriteAsync("\n").ConfigureAwait(false);
        }
    }

    private static async Task WriteFileAsync(string path, string body, CancellationToken cancellationToken)
    {
        try
        {
            await File.WriteAllTextAsync(path, body, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new GitHubException("Could not write the GitHub response.");
        }
    }

    private static async Task<string> ReadFileAsync(string path, int maximumBytes, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new GitHubException($"File was not found: {path}");
        }

        if (info.Length > maximumBytes)
        {
            throw new GitHubException($"File exceeded the size limit: {path}");
        }

        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new GitHubException($"File could not be read: {path}");
        }
    }

    private static int OneNumber(IReadOnlyList<string> positionals)
    {
        if (positionals.Count != 1
            || !int.TryParse(positionals[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            throw new GitHubException("Issue and pull request numbers start at 1.");
        }

        return number;
    }

    private static int Number(ParsedArgs parsed)
    {
        var flagged = Option(parsed.Options, "--number");
        if (flagged is not null)
        {
            if (parsed.Positionals.Count != 0)
            {
                throw new GitHubException("Use either a number argument or --number.");
            }

            if (!int.TryParse(flagged, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                throw new GitHubException("Issue and pull request numbers start at 1.");
            }

            return number;
        }

        return OneNumber(parsed.Positionals);
    }

    private static async Task<string> RequiredBodyAsync(
        IReadOnlyDictionary<string, string> options,
        CancellationToken cancellationToken)
    {
        var body = await OptionalBodyAsync(options, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            throw new GitHubException("Missing --body or --body-file.");
        }

        return body;
    }

    private static async Task<string?> OptionalBodyAsync(
        IReadOnlyDictionary<string, string> options,
        CancellationToken cancellationToken)
    {
        var inline = Option(options, "--body");
        var file = Option(options, "--body-file");
        if (inline is not null && file is not null)
        {
            throw new GitHubException("Use either --body or --body-file.");
        }

        if (inline is not null)
        {
            return inline;
        }

        if (file is null)
        {
            return null;
        }

        return await ReadFileAsync(file, GitHubLimits.MaximumRequestBytes, cancellationToken).ConfigureAwait(false);
    }

    private static IReadOnlyList<string> Labels(string text, bool allowEmpty)
    {
        if (text.Length == 0)
        {
            if (allowEmpty)
            {
                return [];
            }

            throw new GitHubException("At least one label is required.");
        }

        var labels = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length == 0)
        {
            if (allowEmpty)
            {
                return [];
            }

            throw new GitHubException("At least one label is required.");
        }

        return labels;
    }

    private static HttpMethod Method(string name) => name.ToUpperInvariant() switch
    {
        "GET" => HttpMethod.Get,
        "POST" => HttpMethod.Post,
        "PUT" => HttpMethod.Put,
        "PATCH" => HttpMethod.Patch,
        "DELETE" => HttpMethod.Delete,
        _ => throw new GitHubException("HTTP method must be GET, POST, PUT, PATCH, or DELETE.")
    };

    private static PullRequestReviewEvent ReviewEvent(string value) => value switch
    {
        "comment" => PullRequestReviewEvent.Comment,
        "approve" => PullRequestReviewEvent.Approve,
        "request-changes" => PullRequestReviewEvent.RequestChanges,
        _ => throw new GitHubException("Review event must be comment, approve, or request-changes.")
    };

    private static ParsedArgs Parse(string[] args, int start)
    {
        var positionals = new List<string>();
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = start; index < args.Length; index++)
        {
            var arg = args[index];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                positionals.Add(arg);
                continue;
            }

            if (arg.Length == 2
                || index + 1 >= args.Length
                || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new GitHubException($"Missing value for {arg}.");
            }

            if (!options.TryAdd(arg, args[index + 1]))
            {
                throw new GitHubException($"Duplicate option {arg}.");
            }

            index++;
        }

        return new ParsedArgs(positionals, options);
    }

    private static void RequireOnly(IReadOnlyDictionary<string, string> options, params string[] allowed)
    {
        foreach (var key in options.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw new GitHubException($"Unknown option {key}.");
            }
        }
    }

    private static string RequiredOption(IReadOnlyDictionary<string, string> options, string name)
    {
        if (!options.TryGetValue(name, out var value) || value.Length == 0)
        {
            throw new GitHubException($"Missing {name}.");
        }

        return value;
    }

    private static string? Option(IReadOnlyDictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) ? value : null;

    private sealed record ParsedArgs(
        IReadOnlyList<string> Positionals,
        IReadOnlyDictionary<string, string> Options);
}
