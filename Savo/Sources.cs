namespace Savo;

/// <summary>
/// A parsed package source. Supported forms:
/// <code>
/// github:user/repo        gitlab:user/repo        bitbucket:user/repo
/// url:https://example.com/skill.zip               (exact URL, never guessed)
/// local:/path/to/skill                              (extension, for development)
/// https://example.com/skill.zip                     (bare URL, treated as url:)
/// /path/to/skill                                    (bare path, treated as local:)
/// </code>
/// Adding a provider means adding a case here plus its clone/archive URL builders;
/// the rest of Savo only deals with <see cref="PackageSource"/>.
/// </summary>
public sealed class PackageSource
{
    /// <summary>github, gitlab, bitbucket, url or local.</summary>
    public required string Provider { get; init; }

    /// <summary>The source exactly as the user typed it (stored in manifests).</summary>
    public required string Raw { get; init; }

    /// <summary>Git providers only: owner or owner/subgroup path (may contain '/').</summary>
    public string? OwnerPath { get; init; }

    /// <summary>Git providers only.</summary>
    public string? Repo { get; init; }

    /// <summary>url provider only: the exact URL.</summary>
    public string? Url { get; init; }

    /// <summary>local provider only.</summary>
    public string? LocalPath { get; init; }

    public string DefaultNameHint =>
        Provider == "local" ? new DirectoryInfo(LocalPath!).Name
        : Provider == "url" ? "skill"
        : Repo ?? "skill";

    /// <summary>Provider, owner and repo with normalisation applied; used to compare sources.</summary>
    public string Canonical =>
        Provider is "github" or "gitlab" or "bitbucket"
            ? $"{Provider}:{OwnerPath}/{Repo}"
            : Raw.Trim().TrimEnd('/');

    public static PackageSource Parse(string input)
    {
        var original = (input ?? "").Trim();
        if (original.Length == 0)
            throw new SavoException("Empty package source.");

        var colon = original.IndexOf(':');
        if (colon > 0)
        {
            var prefix = original[..colon].ToLowerInvariant();
            var rest = original[(colon + 1)..];
            switch (prefix)
            {
                case "github":
                case "gitlab":
                case "bitbucket":
                    return ParseGitProvider(prefix, rest, original);
                case "url":
                    if (string.IsNullOrWhiteSpace(rest))
                        throw new SavoException($"Invalid url source '{input}': missing URL after 'url:'.");
                    return new PackageSource { Provider = "url", Raw = original, Url = rest.Trim() };
                case "local":
                    if (string.IsNullOrWhiteSpace(rest))
                        throw new SavoException($"Invalid local source '{input}': missing path after 'local:'.");
                    return new PackageSource { Provider = "local", Raw = original, LocalPath = rest.Trim() };
            }
        }

        if (original.Contains("://", StringComparison.Ordinal))
            return new PackageSource { Provider = "url", Raw = original, Url = original };

        if (Directory.Exists(original))
            return new PackageSource { Provider = "local", Raw = original, LocalPath = original };

        throw new SavoException(
            $"Unrecognised package source '{input}'. Expected e.g. github:user/repo, " +
            "gitlab:user/repo, bitbucket:user/repo, url:https://example.com/skill.zip or local:<path>.");
    }

    private static PackageSource ParseGitProvider(string provider, string rest, string raw)
    {
        var trimmed = rest.Trim().Trim('/');
        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4].TrimEnd('/');

        var parts = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            throw new SavoException($"Invalid {provider} source '{raw}'. Expected {provider}:user/repo.");

        return new PackageSource
        {
            Provider = provider,
            Raw = raw,
            OwnerPath = string.Join("/", parts.Take(parts.Length - 1)),
            Repo = parts[^1],
        };
    }

    /// <summary>URL handed to <c>git clone</c>.</summary>
    public string GitCloneUrl() => Provider switch
    {
        "github" => $"https://github.com/{OwnerPath}/{Repo}.git",
        "gitlab" => $"https://gitlab.com/{OwnerPath}/{Repo}.git",
        "bitbucket" => $"https://bitbucket.org/{OwnerPath}/{Repo}.git",
        "local" => LocalPath!,
        "url" => Url!,
        _ => throw new SavoException($"Git cloning is not supported for provider '{Provider}'."),
    };

    /// <summary>
    /// URL of a downloadable zip snapshot for HTTP mode. For the url provider the
    /// exact user-supplied URL is returned untouched.
    /// </summary>
    public string HttpZipUrl(string refName) => Provider switch
    {
        "github" => $"https://github.com/{OwnerPath}/{Repo}/archive/{refName}.zip",
        "gitlab" => $"https://gitlab.com/{OwnerPath}/{Repo}/-/archive/{refName}/{Repo}-{refName}.zip",
        "bitbucket" => $"https://bitbucket.org/{OwnerPath}/{Repo}/get/{refName}.zip",
        "url" => Url!,
        _ => throw new SavoException($"HTTP mode is not available for provider '{Provider}'. Use git or local mode."),
    };
}
