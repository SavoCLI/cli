using System.Text.Json;

namespace Savo;

/// <summary>One repository from a GitHub organization, split into runtime and pack segments.</summary>
public sealed class RemoteRepository
{
    public required string Name { get; init; }
    public required string Runtime { get; init; }
    public required string Pack { get; init; }
    public string? Description { get; init; }
    public string? Url { get; init; }
    public string? DefaultBranch { get; init; }
    public string? UpdatedAt { get; init; }
    public int Stars { get; init; }
    public bool Archived { get; init; }
    public bool Fork { get; init; }
}

/// <summary>
/// Lists an organization's public repositories via the GitHub API.
/// Repository names follow `[runtime]-[pack]` (for example
/// `ecma-three-js`: runtime `ecma`, pack `three-js`), which is what
/// `savo skills fetch remote` filters on. Listing is a plain
/// unauthenticated HTTPS request whose JSON response is parsed here;
/// no GitHub CLI or credentials are required.
/// </summary>
public static class GitHubOrgClient
{
    public static string RuntimeOf(string repoName)
    {
        var dash = repoName.IndexOf('-');
        return dash > 0 ? repoName[..dash] : repoName;
    }

    public static string PackOf(string repoName)
    {
        var dash = repoName.IndexOf('-');
        return dash > 0 ? repoName[(dash + 1)..] : "";
    }

    public static List<RemoteRepository> ListOrganizationRepos(string organization)
    {
        var results = new List<RemoteRepository>();
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Savo/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            for (var page = 1; page <= 20; page++)
            {
                var url = $"https://api.github.com/orgs/{organization}/repos" +
                          $"?per_page=100&page={page}&type=public";
                using var response = client.GetAsync(url).GetAwaiter().GetResult();
                if (!response.IsSuccessStatusCode)
                {
                    var rateLimited = (int)response.StatusCode is 403 or 429;
                    throw new SavoException(
                        $"GitHub API returned {(int)response.StatusCode} {response.ReasonPhrase} " +
                        $"while listing repositories under {organization}." +
                        (rateLimited
                            ? " The unauthenticated API rate limit may have been reached; retry later."
                            : " Check the organization name and network connection."));
                }

                var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                    throw new SavoException($"Unexpected GitHub API response while listing {organization} repositories.");

                var countOnPage = 0;
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    countOnPage++;
                    var name = GetString(item, "name");
                    if (string.IsNullOrWhiteSpace(name))
                        continue;
                    results.Add(new RemoteRepository
                    {
                        Name = name,
                        Runtime = RuntimeOf(name),
                        Pack = PackOf(name),
                        Description = GetString(item, "description"),
                        Url = GetString(item, "html_url"),
                        DefaultBranch = GetString(item, "default_branch"),
                        UpdatedAt = GetString(item, "updated_at"),
                        Stars = GetInt(item, "stargazers_count"),
                        Archived = GetBool(item, "archived"),
                        Fork = GetBool(item, "fork"),
                    });
                }

                if (countOnPage < 100)
                    break;
            }
        }
        catch (SavoException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SavoException(
                $"Failed to list repositories under {organization}: {ex.Message}. " +
                "Check the network connection and retry.");
        }

        return results;
    }

    private static string? GetString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int GetInt(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.TryGetInt32(out var result)
            ? result
            : 0;

    private static bool GetBool(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
}
