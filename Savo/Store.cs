using System.Text.Json;

namespace Savo;

/// <summary>A skill found on disk, joined with its install record when one exists.</summary>
public sealed class ResolvedSkill
{
    public required string Name { get; init; }
    public required string Dir { get; init; }
    public required string Scope { get; init; } // "project" or "global"
    public SkillManifest Manifest { get; init; } = new();
    public InstalledSkill? Record { get; init; }

    public string? DisplayVersion => Manifest.Version ?? Record?.Version;
    public string Entrypoint => string.IsNullOrWhiteSpace(Manifest.Entrypoint) ? "SKILL.md" : Manifest.Entrypoint!;

    public bool HasTag(string tag) =>
        Manifest.Tags.Any(t => string.Equals(t.Trim(), tag.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Enumerates installed skills. The skill directories on disk are the source of
/// truth for content; the manifests only record provenance (source, mode, revision).
/// Project skills override global skills with the same name.
/// </summary>
public static class SkillStore
{
    public static List<ResolvedSkill> ScanDir(
        string skillsDir, string scope, IReadOnlyDictionary<string, InstalledSkill> recordsByName)
    {
        var result = new List<ResolvedSkill>();
        if (!Directory.Exists(skillsDir))
            return result;

        foreach (var dir in Directory.EnumerateDirectories(skillsDir)
                     .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
        {
            var manifestPath = Path.Combine(dir, "skill.json");
            if (!File.Exists(manifestPath))
                continue;

            var manifest = TryReadManifest(manifestPath);
            var name = !string.IsNullOrWhiteSpace(manifest.Name)
                ? manifest.Name!
                : Path.GetFileName(dir);
            recordsByName.TryGetValue(name.ToLowerInvariant(), out var record);

            result.Add(new ResolvedSkill
            {
                Name = name,
                Dir = dir,
                Scope = scope,
                Manifest = manifest,
                Record = record,
            });
        }
        return result;
    }

    public static List<ResolvedSkill> GetGlobalSkills()
    {
        var records = RecordsByName(ManifestStore.LoadGlobal().Skills);
        return ScanDir(SavoPaths.GlobalSkillsDir, "global", records);
    }

    public static List<ResolvedSkill> GetProjectSkills(string projectRoot)
    {
        var records = RecordsByName(ManifestStore.LoadProject(projectRoot).Skills);
        return ScanDir(SavoPaths.ProjectSkillsDir(projectRoot), "project", records);
    }

    /// <summary>Project skills merged over global skills (project wins on name conflicts).</summary>
    public static List<ResolvedSkill> GetEffectiveSkills(string cwd, out string? projectRoot)
    {
        projectRoot = SavoPaths.FindProjectRoot(cwd);
        var byName = new Dictionary<string, ResolvedSkill>(StringComparer.OrdinalIgnoreCase);
        foreach (var skill in GetGlobalSkills())
            byName[skill.Name] = skill;
        if (projectRoot is not null)
        {
            foreach (var skill in GetProjectSkills(projectRoot))
                byName[skill.Name] = skill;
        }
        return byName.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static SkillManifest TryReadManifest(string manifestPath)
    {
        try
        {
            return JsonSerializer.Deserialize<SkillManifest>(
                       File.ReadAllText(manifestPath), JsonIO.ReadOptions)
                   ?? new SkillManifest();
        }
        catch
        {
            // An unreadable manifest shouldn't break listing; fall back to defaults.
            return new SkillManifest();
        }
    }

    public static Dictionary<string, InstalledSkill> RecordsByName(IEnumerable<InstalledSkill> records)
    {
        var dict = new Dictionary<string, InstalledSkill>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in records)
            dict[r.Name] = r;
        return dict;
    }

    /// <summary>All files in a skill directory (excluding .git), as '/'-separated relative paths.</summary>
    public static List<string> ListFiles(string skillDir)
    {
        var files = new List<string>();
        if (!Directory.Exists(skillDir))
            return files;

        foreach (var file in Directory.EnumerateFiles(skillDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(skillDir, file);
            var segments = relative.Split(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Any(s => string.Equals(s, ".git", StringComparison.OrdinalIgnoreCase)))
                continue;
            files.Add(relative.Replace('\\', '/'));
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }
}
