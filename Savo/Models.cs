using System.Text.Json;
using System.Text.Json.Serialization;

namespace Savo;

/// <summary>An expected, user-facing error (bad source, missing skill, failed download, ...).</summary>
public class SavoException(string message) : Exception(message)
{
}

/// <summary>A command-line usage error.</summary>
public sealed class UsageException(string message) : SavoException(message)
{
}

/// <summary>
/// Shared JSON options. Reading is case-insensitive and tolerant of unknown fields
/// (skill.json files are authored by third parties).
/// </summary>
public static class JsonIO
{
    public static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
    };
}

/// <summary>The manifest every skill package must contain as <c>skill.json</c>.</summary>
public sealed class SkillManifest
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("entrypoint")]
    public string? Entrypoint { get; set; }
}

/// <summary>
/// One record of an installed skill, stored in <c>savo.json</c> (project scope)
/// or <c>~/.savo/global.json</c> (global scope).
/// </summary>
public sealed class InstalledSkill
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("source")]
    public string Source { get; set; } = "";

    /// <summary>git, http or local.</summary>
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "git";

    [JsonPropertyName("branch")]
    public string? Branch { get; set; }

    [JsonPropertyName("revision")]
    public string? Revision { get; set; }

    [JsonPropertyName("previousRevision")]
    public string? PreviousRevision { get; set; }

    /// <summary>True when installed at an explicit pinned revision.</summary>
    [JsonPropertyName("pinned")]
    public bool Pinned { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    /// <summary>Path of the skill directory inside its source repository, if not the root.</summary>
    [JsonPropertyName("subPath")]
    public string? SubPath { get; set; }

    [JsonPropertyName("installedAt")]
    public string InstalledAt { get; set; } = "";
}

/// <summary>The project manifest (<c>savo.json</c>) living in a project's root directory.</summary>
public sealed class ProjectManifest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("skills")]
    public List<InstalledSkill> Skills { get; set; } = new();
}

/// <summary>The global install record (<c>~/.savo/global.json</c>).</summary>
public sealed class GlobalManifest
{
    [JsonPropertyName("skills")]
    public List<InstalledSkill> Skills { get; set; } = new();
}
