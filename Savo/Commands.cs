using System.Text;

namespace Savo;

/// <summary>All <c>savo</c> subcommands. Human output goes to stdout, errors to stderr;
/// with <c>--json</c> stdout carries a single JSON object either way.</summary>
public static class Commands
{
    public const string Version = "0.1.0";

    private static string Cwd => Directory.GetCurrentDirectory();

    public static int Dispatch(ParsedArgs opts)
    {
        opts.Command = opts.Command switch
        {
            "rm" => "remove",
            "ls" => "list",
            "up" => "update",
            "get-skill" => "get-skills",
            "get-file" => "read",
            _ => opts.Command,
        };

        return opts.Command switch
        {
            "init" => Init(opts),
            "install" => Install(opts),
            "remove" => Remove(opts),
            "update" => Update(opts),
            "rollback" => Rollback(opts),
            "list" => List(opts),
            "info" => Info(opts),
            "tags" => Tags(opts),
            "get-skills" => GetSkills(opts),
            "read" => Read(opts),
            "paths" => Paths(opts),
            "self-install" => SelfInstallCmd(opts),
            _ => throw new UsageException(
                $"Unknown command '{opts.Command}'. Run 'savo --help' for usage."),
        };
    }

    // ------------------------------------------------------------- helpers

    private sealed class ScopeContext
    {
        public required string Scope { get; init; } // "project" | "global"
        public string? Root { get; init; }
        public ProjectManifest? Project { get; init; }
        public GlobalManifest? Global { get; init; }

        public List<InstalledSkill> Records =>
            Scope == "global" ? Global!.Skills : Project!.Skills;

        public string SkillsDir => Scope == "global"
            ? SavoPaths.GlobalSkillsDir
            : SavoPaths.ProjectSkillsDir(Root!);

        public void Save()
        {
            if (Scope == "global")
                ManifestStore.SaveGlobal(Global!);
            else
                ManifestStore.SaveProject(Root!, Project!);
        }
    }

    private static ScopeContext? LoadContext(string scope, string cwd)
    {
        if (scope == "global")
        {
            return new ScopeContext
            {
                Scope = "global",
                Global = ManifestStore.LoadGlobal(),
            };
        }

        var root = SavoPaths.FindProjectRoot(cwd);
        if (root is null)
            return null;
        return new ScopeContext
        {
            Scope = "project",
            Root = root,
            Project = ManifestStore.LoadProject(root),
        };
    }

    /// <summary>Scope resolution for named targets: explicit flag wins, otherwise
    /// project first, then global.</summary>
    private static ScopeContext? ResolveContext(
        string cwd, string target, ParsedArgs opts, out InstalledSkill? record)
    {
        var order = opts.Global ? new[] { "global" }
            : opts.Project ? new[] { "project" }
            : new[] { "project", "global" };

        foreach (var scope in order)
        {
            var ctx = LoadContext(scope, cwd);
            if (ctx is null)
                continue;
            record = FindInList(ctx.Records, target);
            if (record is not null)
                return ctx;
        }
        record = null;
        return null;
    }

    private static InstalledSkill? FindInList(IReadOnlyList<InstalledSkill> records, string target)
    {
        var trimmed = target.Trim();
        foreach (var r in records)
        {
            if (string.Equals(r.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                return r;
        }
        foreach (var r in records)
        {
            if (string.Equals(r.Source, trimmed, StringComparison.OrdinalIgnoreCase))
                return r;
        }

        PackageSource? parsedTarget = null;
        try { parsedTarget = PackageSource.Parse(trimmed); }
        catch (SavoException) { /* not a parseable source; name matching already failed */ }

        if (parsedTarget is not null)
        {
            foreach (var r in records)
            {
                try
                {
                    if (string.Equals(
                            PackageSource.Parse(r.Source).Canonical,
                            parsedTarget.Canonical,
                            StringComparison.OrdinalIgnoreCase))
                        return r;
                }
                catch (SavoException)
                {
                    // Stored source no longer parses; skip canonical comparison.
                }
            }
            foreach (var r in records)
            {
                if (string.Equals(r.Name, parsedTarget.DefaultNameHint, StringComparison.OrdinalIgnoreCase))
                    return r;
            }
        }
        return null;
    }

    private static List<ResolvedSkill> RowsFor(ParsedArgs opts, out string? projectRoot)
    {
        if (opts.Global)
        {
            projectRoot = SavoPaths.FindProjectRoot(Cwd);
            return SkillStore.GetGlobalSkills();
        }
        if (opts.Project)
        {
            projectRoot = SavoPaths.FindProjectRoot(Cwd);
            return projectRoot is null
                ? new List<ResolvedSkill>()
                : SkillStore.GetProjectSkills(projectRoot);
        }
        return SkillStore.GetEffectiveSkills(Cwd, out projectRoot);
    }

    private static object SkillJson(ResolvedSkill s, bool includeFiles = false)
    {
        var files = includeFiles ? SkillStore.ListFiles(s.Dir) : null;
        return new
        {
            name = s.Name,
            version = s.DisplayVersion,
            description = s.Manifest.Description,
            tags = s.Manifest.Tags,
            entrypoint = s.Entrypoint,
            scope = s.Scope,
            source = s.Record?.Source,
            mode = s.Record?.Mode,
            branch = s.Record?.Branch,
            revision = s.Record?.Revision,
            location = s.Dir,
            files,
        };
    }

    private static string ShortRev(string? revision) =>
        revision is null ? "-" : revision.Length > 7 ? revision[..7] : revision;

    private static string NowIso() => DateTimeOffset.UtcNow.ToString("o");

    private static void Human(string line) => Console.WriteLine(line);

    private static void HumanError(string line) => Console.Error.WriteLine($"error: {line}");

    // ---------------------------------------------------------------- init

    private static int Init(ParsedArgs opts)
    {
        if (opts.Positionals.Count > 0)
            throw new UsageException("Usage: savo init");

        var root = Cwd;
        var manifestPath = SavoPaths.ProjectManifestPath(root);
        if (File.Exists(manifestPath))
        {
            if (opts.Json)
                return Out.OkJson(new { initialized = false, path = manifestPath });
            Human($"savo.json already exists at {manifestPath}");
            return 0;
        }

        var manifest = new ProjectManifest { Name = new DirectoryInfo(root).Name };
        ManifestStore.SaveProject(root, manifest);
        SavoPaths.EnsureDir(SavoPaths.ProjectSkillsDir(root));

        if (opts.Json)
            return Out.OkJson(new { initialized = true, path = manifestPath });
        Human($"Created {manifestPath}");
        return 0;
    }

    // ------------------------------------------------------------- install

    private static int Install(ParsedArgs opts)
    {
        if (opts.Positionals.Count == 0)
        {
            throw new UsageException(
                "Usage: savo install <source>... [-g] [--mode git|http] [--branch <branch>] [--revision <rev>]");
        }

        ScopeContext ctx;
        if (opts.Global)
        {
            SavoPaths.EnsureDir(SavoPaths.Home);
            SavoPaths.EnsureDir(SavoPaths.GlobalSkillsDir);
            ctx = new ScopeContext { Scope = "global", Global = ManifestStore.LoadGlobal() };
        }
        else
        {
            var root = SavoPaths.FindProjectRoot(Cwd) ?? Cwd;
            var manifest = ManifestStore.LoadProject(root);
            if (!File.Exists(SavoPaths.ProjectManifestPath(root)))
                ManifestStore.SaveProject(root, manifest);
            SavoPaths.EnsureDir(SavoPaths.ProjectSkillsDir(root));
            ctx = new ScopeContext { Scope = "project", Root = root, Project = manifest };
        }

        var installed = new List<object>();
        var errors = new List<object>();

        foreach (var sourceText in opts.Positionals)
        {
            try
            {
                var source = PackageSource.Parse(sourceText);
                var mode = Installer.ResolveMode(source, opts.Mode);
                var outcome = Installer.Install(source, mode, opts.Branch, opts.Revision, ctx.SkillsDir);

                var record = new InstalledSkill
                {
                    Name = outcome.Name,
                    Source = source.Raw,
                    Mode = outcome.Mode,
                    Branch = outcome.Branch,
                    Revision = outcome.Revision,
                    Pinned = opts.Revision is not null && outcome.Mode == "git",
                    Version = outcome.Version,
                    SubPath = outcome.SubPath,
                    InstalledAt = NowIso(),
                };
                ctx.Records.RemoveAll(r =>
                    string.Equals(r.Name, record.Name, StringComparison.OrdinalIgnoreCase));
                ctx.Records.Add(record);
                ctx.Save();

                installed.Add(new
                {
                    name = record.Name,
                    version = record.Version,
                    source = record.Source,
                    mode = record.Mode,
                    branch = record.Branch,
                    revision = record.Revision,
                    scope = ctx.Scope,
                    path = outcome.DestDir,
                });

                if (!opts.Json)
                {
                    Human($"Installed {record.Name} ({record.Source}) [{ctx.Scope}]");
                    Human($"  mode: {record.Mode}  revision: {ShortRev(record.Revision)}");
                }
            }
            catch (SavoException ex)
            {
                errors.Add(new { source = sourceText, error = ex.Message });
                if (!opts.Json)
                    HumanError($"{sourceText}: {ex.Message}");
            }
            catch (Exception ex)
            {
                errors.Add(new { source = sourceText, error = ex.Message });
                if (!opts.Json)
                    HumanError($"{sourceText}: {ex.Message}");
            }
        }

        if (opts.Json)
            Out.PrintJson(new Dictionary<string, object?>
            {
                ["installed"] = installed,
                ["errors"] = errors.Count == 0 ? null : errors,
            });
        return errors.Count == 0 ? 0 : 1;
    }

    // -------------------------------------------------------------- remove

    private static int Remove(ParsedArgs opts)
    {
        if (opts.Positionals.Count == 0)
            throw new UsageException("Usage: savo remove <skill-name-or-source>... [-g]");

        var removed = new List<object>();
        var errors = new List<object>();

        foreach (var target in opts.Positionals)
        {
            var ctx = ResolveContext(Cwd, target, opts, out var record);
            if (ctx is null || record is null)
            {
                errors.Add(new { name = target, error = $"'{target}' is not installed." });
                if (!opts.Json)
                    HumanError($"'{target}' is not installed.");
                continue;
            }

            try
            {
                var dir = Path.Combine(ctx.SkillsDir, record.Name);
                Installer.DeleteIfExists(dir);
                ctx.Records.Remove(record);
                ctx.Save();
                removed.Add(new { name = record.Name, scope = ctx.Scope, source = record.Source });
                if (!opts.Json)
                    Human($"Removed {record.Name} [{ctx.Scope}].");
            }
            catch (Exception ex)
            {
                errors.Add(new { name = target, error = ex.Message });
                if (!opts.Json)
                    HumanError($"{target}: {ex.Message}");
            }
        }

        if (opts.Json)
            Out.PrintJson(new Dictionary<string, object?>
            {
                ["removed"] = removed,
                ["errors"] = errors.Count == 0 ? null : errors,
            });
        return errors.Count == 0 ? 0 : 1;
    }

    // -------------------------------------------------------------- update

    private static int Update(ParsedArgs opts)
    {
        var targets = new List<(ScopeContext Ctx, InstalledSkill Record)>();
        var errors = new List<object>();

        if (opts.Positionals.Count > 0)
        {
            foreach (var target in opts.Positionals)
            {
                var ctx = ResolveContext(Cwd, target, opts, out var record);
                if (ctx is null || record is null)
                {
                    errors.Add(new { name = target, error = $"'{target}' is not installed." });
                    if (!opts.Json)
                        HumanError($"'{target}' is not installed.");
                    continue;
                }
                targets.Add((ctx, record));
            }
        }
        else
        {
            var scope = opts.Global ? "global"
                : opts.Project ? "project"
                : SavoPaths.FindProjectRoot(Cwd) is not null ? "project" : "global";
            var ctx = LoadContext(scope, Cwd);
            if (ctx is null)
            {
                if (opts.Json)
                    return Out.OkJson(new { updated = Array.Empty<object>() });
                Human("No project found (no savo.json). Install a skill first: savo install github:user/repo");
                return 0;
            }
            foreach (var record in ctx.Records.ToList())
                targets.Add((ctx, record));
        }

        if (targets.Count == 0 && errors.Count == 0)
        {
            if (opts.Json)
                return Out.OkJson(new { updated = Array.Empty<object>() });
            Human("No installed skills to update.");
            return 0;
        }

        var updated = new List<object>();
        foreach (var (ctx, record) in targets)
        {
            try
            {
                var (fromRev, toRev, note) = UpdateOne(ctx, record, opts);
                ctx.Save();
                updated.Add(new
                {
                    name = record.Name,
                    scope = ctx.Scope,
                    fromRevision = fromRev,
                    toRevision = toRev,
                    version = record.Version,
                });
                if (!opts.Json)
                {
                    Human(note is not null
                        ? $"Updated {record.Name}: {note}"
                        : $"Updated {record.Name}: {ShortRev(fromRev)} -> {ShortRev(toRev)}");
                }
            }
            catch (SavoException ex)
            {
                errors.Add(new { name = record.Name, error = ex.Message });
                if (!opts.Json)
                    HumanError($"{record.Name}: {ex.Message}");
            }
            catch (Exception ex)
            {
                errors.Add(new { name = record.Name, error = ex.Message });
                if (!opts.Json)
                    HumanError($"{record.Name}: {ex.Message}");
            }
        }

        if (opts.Json)
            Out.PrintJson(new Dictionary<string, object?>
            {
                ["updated"] = updated,
                ["errors"] = errors.Count == 0 ? null : errors,
            });
        return errors.Count == 0 ? 0 : 1;
    }

    private static (string? From, string? To, string? Note) UpdateOne(
        ScopeContext ctx, InstalledSkill record, ParsedArgs opts)
    {
        var fromRev = record.Revision;
        var source = PackageSource.Parse(record.Source);
        var destDir = Path.Combine(ctx.SkillsDir, record.Name);
        var gitInPlace = record.Mode == "git"
                         && string.IsNullOrWhiteSpace(record.SubPath)
                         && Directory.Exists(Path.Combine(destDir, ".git"));

        if (gitInPlace)
        {
            string? note = null;
            if (opts.Revision is not null)
            {
                Git.Checkout(destDir, opts.Revision);
                record.Pinned = true;
            }
            else if (opts.Branch is not null)
            {
                Git.Fetch(destDir);
                var (ok, _, _) = Git.RunCapture(destDir, "checkout", "--quiet", opts.Branch);
                if (!ok)
                    Git.Run(destDir, "checkout", "--quiet", "-t", $"origin/{opts.Branch}");
                Git.Pull(destDir, opts.Branch);
                record.Branch = opts.Branch;
                record.Pinned = false;
            }
            else if (record.Pinned)
            {
                note = $"pinned at {ShortRev(fromRev)} (use --revision to move)";
            }
            else
            {
                Git.Fetch(destDir);
                if (!string.IsNullOrWhiteSpace(record.Branch))
                {
                    var (ok, _, _) = Git.RunCapture(destDir, "checkout", "--quiet", record.Branch);
                    if (!ok)
                        note = "recorded branch not found locally; pulled current branch";
                }
                Git.Pull(destDir, record.Branch);
            }

            var toRev = Git.TryRevParseHead(destDir);
            if (toRev is not null && !string.Equals(toRev, fromRev, StringComparison.Ordinal))
            {
                record.PreviousRevision = fromRev;
                record.Revision = toRev;
            }
            record.Version = ReadSkillVersion(destDir) ?? record.Version;
            return (fromRev, record.Revision, note);
        }

        // Snapshot installs (http/local) and git installs of a subdirectory are
        // refreshed by reinstalling from the recorded source.
        var branch = opts.Branch ?? record.Branch;
        var revision = opts.Revision ?? (record.Pinned ? record.Revision : null);
        var outcome = Installer.Install(source, record.Mode, branch, revision, ctx.SkillsDir);

        record.Name = outcome.Name;
        record.Version = outcome.Version;
        record.Branch = outcome.Branch;
        record.Revision = outcome.Revision;
        record.SubPath = outcome.SubPath;
        record.PreviousRevision = fromRev;
        if (opts.Revision is not null)
            record.Pinned = true;
        else if (opts.Branch is not null)
            record.Pinned = false;

        return (fromRev, record.Revision, null);
    }

    private static string? ReadSkillVersion(string skillDir)
    {
        var manifestPath = Path.Combine(skillDir, "skill.json");
        if (!File.Exists(manifestPath))
            return null;
        return SkillStore.TryReadManifest(manifestPath).Version;
    }

    // ------------------------------------------------------------ rollback

    private static int Rollback(ParsedArgs opts)
    {
        if (opts.Positionals.Count == 0)
            throw new UsageException(
                "Usage: savo rollback <skill-name-or-source> [revision] [-g]");

        var target = opts.Positionals[0];
        var explicitRevision = opts.Positionals.Count > 1 ? opts.Positionals[1] : opts.Revision;

        var ctx = ResolveContext(Cwd, target, opts, out var record);
        if (ctx is null || record is null)
            return Out.Fail($"'{target}' is not installed.");

        if (record.Mode != "git")
        {
            return Out.Fail(
                $"'{record.Name}' was installed in {record.Mode} mode; rollback requires git mode.");
        }

        var destDir = Path.Combine(ctx.SkillsDir, record.Name);
        var fromRev = record.Revision;
        var gitInPlace = string.IsNullOrWhiteSpace(record.SubPath)
                         && Directory.Exists(Path.Combine(destDir, ".git"));

        var destRev = explicitRevision ?? record.PreviousRevision;
        if (destRev is null && gitInPlace)
        {
            var (ok, stdout, _) = Git.RunCapture(destDir, "rev-parse", "HEAD~1");
            if (ok && stdout.Trim().Length > 0)
                destRev = stdout.Trim();
        }
        if (destRev is null)
        {
            return Out.Fail(
                $"'{record.Name}' has no recorded previous revision. " +
                $"Specify one: savo rollback {record.Name} <revision>");
        }

        try
        {
            string? toRev;
            if (gitInPlace)
            {
                Git.Checkout(destDir, destRev);
                toRev = Git.TryRevParseHead(destDir);
                record.PreviousRevision = fromRev;
                record.Revision = toRev;
                record.Pinned = true;
            }
            else
            {
                var source = PackageSource.Parse(record.Source);
                var outcome = Installer.Install(source, "git", record.Branch, destRev, ctx.SkillsDir);
                record.Name = outcome.Name;
                record.Version = outcome.Version;
                record.Revision = outcome.Revision;
                record.SubPath = outcome.SubPath;
                record.PreviousRevision = fromRev;
                record.Pinned = true;
                toRev = outcome.Revision;
            }
            ctx.Save();

            if (opts.Json)
            {
                return Out.OkJson(new
                {
                    name = record.Name,
                    scope = ctx.Scope,
                    fromRevision = fromRev,
                    toRevision = toRev,
                });
            }
            Human($"Rolled back {record.Name}: {ShortRev(fromRev)} -> {ShortRev(toRev)}");
            return 0;
        }
        catch (SavoException ex)
        {
            return Out.Fail(ex.Message);
        }
    }

    // ---------------------------------------------------------------- list

    private static int List(ParsedArgs opts)
    {
        var rows = RowsFor(opts, out _);

        if (opts.Json)
        {
            return Out.OkJson(new { skills = rows.Select(s => SkillJson(s)).ToList() });
        }

        if (rows.Count == 0)
        {
            Human("No skills installed.");
            Human("Install one with: savo install github:user/repo");
            return 0;
        }

        var nameWidth = rows.Max(s => s.Name.Length);
        foreach (var s in rows)
        {
            var version = s.DisplayVersion ?? "-";
            var source = s.Record?.Source ?? "-";
            var mode = s.Record?.Mode ?? "-";
            Human(
                $"{s.Name.PadRight(nameWidth)}  {version,-10} [{s.Scope,-7}] {mode,-5} {ShortRev(s.Record?.Revision)}  {source}");
        }
        return 0;
    }

    // ---------------------------------------------------------------- info

    private static int Info(ParsedArgs opts)
    {
        if (opts.Positionals.Count == 0)
            throw new UsageException("Usage: savo info <skill-name>");

        var rows = RowsFor(opts, out _);
        var skill = rows.FirstOrDefault(s =>
                        string.Equals(s.Name, opts.Positionals[0], StringComparison.OrdinalIgnoreCase));

        if (skill is null)
        {
            // Allow addressing a skill by its full source as well.
            var ctx = ResolveContext(Cwd, opts.Positionals[0], opts, out var record);
            if (ctx is not null && record is not null)
            {
                skill = rows.FirstOrDefault(s =>
                    string.Equals(s.Name, record.Name, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (skill is null)
            return Out.Fail($"Skill '{opts.Positionals[0]}' is not installed. Run 'savo list' to see installed skills.");

        if (opts.Json)
            return Out.OkJson(SkillJson(skill, includeFiles: true));

        Human($"Name:        {skill.Name}");
        Human($"Version:     {skill.DisplayVersion ?? "-"}");
        if (!string.IsNullOrWhiteSpace(skill.Manifest.Description))
            Human($"Description: {skill.Manifest.Description}");
        Human($"Tags:        {(skill.Manifest.Tags.Count == 0 ? "-" : string.Join(", ", skill.Manifest.Tags))}");
        Human($"Entrypoint:  {skill.Entrypoint}");
        Human($"Scope:       {skill.Scope}");
        if (skill.Record is not null)
        {
            Human($"Source:      {skill.Record.Source} ({skill.Record.Mode})");
            if (!string.IsNullOrWhiteSpace(skill.Record.Branch))
                Human($"Branch:      {skill.Record.Branch}");
            if (!string.IsNullOrWhiteSpace(skill.Record.Revision))
                Human($"Revision:    {skill.Record.Revision}");
            if (skill.Record.Pinned)
                Human("Pinned:      yes");
        }
        Human($"Location:    {skill.Dir}");
        var files = SkillStore.ListFiles(skill.Dir);
        if (files.Count > 0)
        {
            Human("Files:");
            foreach (var f in files)
                Human($"  {f}");
        }
        return 0;
    }

    // --------------------------------------------------------------- tags

    private static int Tags(ParsedArgs opts)
    {
        if (opts.Positionals.Count > 0
            && !string.Equals(opts.Positionals[0], "list", StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException("Usage: savo tags [list]");
        }

        var rows = RowsFor(opts, out _);
        var byTag = new Dictionary<string, (string Display, SortedSet<string> Skills)>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var skill in rows)
        {
            foreach (var tag in skill.Manifest.Tags)
            {
                var key = tag.Trim();
                if (key.Length == 0)
                    continue;
                if (!byTag.TryGetValue(key, out var entry))
                {
                    entry = (key, new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
                    byTag[key] = entry;
                }
                entry.Skills.Add(skill.Name);
            }
        }

        var entries = byTag.Values
            .OrderBy(e => e.Display, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (opts.Json)
        {
            return Out.OkJson(new
            {
                tags = entries.Select(e => new
                {
                    tag = e.Display,
                    count = e.Skills.Count,
                    skills = e.Skills.ToList(),
                }).ToList(),
            });
        }

        if (entries.Count == 0)
        {
            Human("No tags found. Install a skill first: savo install github:user/repo");
            return 0;
        }

        foreach (var e in entries)
            Human($"{e.Display} ({e.Skills.Count}): {string.Join(", ", e.Skills)}");
        return 0;
    }

    // ----------------------------------------------------------- get-skills

    private static int GetSkills(ParsedArgs opts)
    {
        if (opts.Positionals.Count == 0)
            throw new UsageException("Usage: savo get-skills <tag-or-skill-name>...");

        var rows = RowsFor(opts, out _);
        var selected = new List<ResolvedSkill>();
        var selectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();

        foreach (var token in opts.Positionals)
        {
            var exact = rows.FirstOrDefault(s =>
                string.Equals(s.Name, token, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                if (selectedNames.Add(exact.Name))
                    selected.Add(exact);
                continue;
            }

            var tagged = rows.Where(s => s.HasTag(token)).ToList();
            if (tagged.Count > 0)
            {
                foreach (var s in tagged)
                {
                    if (selectedNames.Add(s.Name))
                        selected.Add(s);
                }
                continue;
            }

            warnings.Add($"No skill matched '{token}' (not an installed skill name or tag).");
        }

        if (selected.Count == 0)
        {
            return Out.Fail(
                $"No skills matched: {string.Join(", ", opts.Positionals)}. " +
                "Run 'savo tags list' to see available tags.");
        }

        foreach (var w in warnings)
        {
            if (!opts.Json)
                Console.Error.WriteLine($"warning: {w}");
        }

        if (opts.Json)
        {
            var payload = new
            {
                skills = selected.Select(s => new
                {
                    name = s.Name,
                    version = s.DisplayVersion,
                    description = s.Manifest.Description,
                    tags = s.Manifest.Tags,
                    entrypoint = s.Entrypoint,
                    scope = s.Scope,
                    content = ReadEntrypointContent(s),
                    files = SkillStore.ListFiles(s.Dir).Select(f => FileJson(s, f)).ToList(),
                }).ToList(),
                warnings = warnings.Count == 0 ? null : warnings,
            };
            return Out.OkJson(payload);
        }

        foreach (var s in selected)
        {
            Human($"=== {s.Name} (v{s.DisplayVersion ?? "-"}) ===");
            var content = ReadEntrypointContent(s);
            Human(content is null
                ? $"(entrypoint '{s.Entrypoint}' not found in {s.Dir})"
                : content.TrimEnd());
            var files = SkillStore.ListFiles(s.Dir);
            var supporting = files.Where(f =>
                !string.Equals(f.Replace('\\', '/'), s.Entrypoint.Replace('\\', '/'),
                    StringComparison.OrdinalIgnoreCase)).ToList();
            if (supporting.Count > 0)
            {
                Human("");
                Human("Supporting files:");
                foreach (var f in supporting)
                    Human($"  {f}");
            }
            Human("");
        }
        Human("Tip: run 'savo read <skill-name> <path>' to load a specific file from a skill.");
        return 0;
    }

    private static string? ReadEntrypointContent(ResolvedSkill skill)
    {
        var full = Path.Combine(skill.Dir, skill.Entrypoint.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full))
            return null;
        try
        {
            return File.ReadAllText(full, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            return null;
        }
    }

    private static object FileJson(ResolvedSkill skill, string relativePath)
    {
        var full = Path.Combine(skill.Dir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        long size;
        try { size = new FileInfo(full).Length; }
        catch { size = 0; }

        string? content = null;
        if (size <= 256 * 1024 && File.Exists(full))
            content = TryReadTextFile(full);

        return new { path = relativePath.Replace('\\', '/'), size, content };
    }

    private static string? TryReadTextFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Contains((byte)0))
                return null;
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- read

    private static int Read(ParsedArgs opts)
    {
        if (opts.Positionals.Count != 2)
            throw new UsageException("Usage: savo read <skill-name> <path-inside-skill>");

        var rows = RowsFor(opts, out _);
        var skill = rows.FirstOrDefault(s =>
            string.Equals(s.Name, opts.Positionals[0], StringComparison.OrdinalIgnoreCase));
        if (skill is null)
            return Out.Fail($"Skill '{opts.Positionals[0]}' is not installed. Run 'savo list' to see installed skills.");

        var relative = opts.Positionals[1].Replace('/', Path.DirectorySeparatorChar);
        var skillRoot = Path.GetFullPath(skill.Dir);
        var full = Path.GetFullPath(Path.Combine(skillRoot, relative));
        var rootWithSep = skillRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                          + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(rootWithSep, comparison))
            return Out.Fail("Path escapes the skill directory.");

        if (!File.Exists(full))
            return Out.Fail($"File '{opts.Positionals[1]}' not found in skill '{skill.Name}'.");

        var text = TryReadTextFile(full);
        if (text is null)
            return Out.Fail($"'{opts.Positionals[1]}' in skill '{skill.Name}' is binary and cannot be displayed as text.");

        if (opts.Json)
        {
            return Out.OkJson(new
            {
                skill = skill.Name,
                path = opts.Positionals[1].Replace('\\', '/'),
                content = text,
            });
        }

        Console.Out.Write(text);
        if (!text.EndsWith('\n'))
            Console.Out.Write("\n");
        return 0;
    }

    // --------------------------------------------------------------- paths

    private static int Paths(ParsedArgs opts)
    {
        var projectRoot = SavoPaths.FindProjectRoot(Cwd);
        var payload = new
        {
            savoHome = SavoPaths.Home,
            globalSkillsDir = SavoPaths.GlobalSkillsDir,
            globalManifest = SavoPaths.GlobalManifestPath,
            binDir = SavoPaths.BinDir,
            projectRoot,
            projectSkillsDir = projectRoot is null ? null : SavoPaths.ProjectSkillsDir(projectRoot),
            projectManifest = projectRoot is null ? null : SavoPaths.ProjectManifestPath(projectRoot),
        };

        if (opts.Json)
            return Out.OkJson(payload);

        Human($"SAVO_HOME:         {SavoPaths.Home}");
        Human($"Global skills:     {SavoPaths.GlobalSkillsDir}");
        Human($"Global manifest:   {SavoPaths.GlobalManifestPath}");
        Human($"Bin directory:     {SavoPaths.BinDir}");
        Human($"Project root:      {projectRoot ?? "(none - no savo.json found)"}");
        if (projectRoot is not null)
        {
            Human($"Project skills:    {SavoPaths.ProjectSkillsDir(projectRoot)}");
            Human($"Project manifest:  {SavoPaths.ProjectManifestPath(projectRoot)}");
        }
        return 0;
    }

    // ---------------------------------------------------------- self-install

    private static int SelfInstallCmd(ParsedArgs opts)
    {
        var dest = opts.Positionals.FirstOrDefault();

        if (dest is null && !opts.Json && !Console.IsInputRedirected && !Console.IsOutputRedirected)
        {
            Console.Write(
                $"Install Savo to {SelfInstall.DefaultDir}? Press Enter to use this location, " +
                "type a different path, or 'n' to cancel: ");
            var input = Console.ReadLine()?.Trim();
            if (string.Equals(input, "n", StringComparison.OrdinalIgnoreCase))
            {
                if (opts.Json)
                    return Out.OkJson(new { installed = false, cancelled = true });
                Human("Cancelled.");
                return 0;
            }
            dest = string.IsNullOrWhiteSpace(input) ? SelfInstall.DefaultDir : input;
        }

        dest ??= SelfInstall.DefaultDir;
        try
        {
            var exe = SelfInstall.InstallTo(dest);
            if (opts.Json)
                return Out.OkJson(new { installed = true, directory = Path.GetFullPath(SelfInstall.ExpandHome(dest)), executable = exe });
            Human($"Savo installed to {exe}.");
            Human("Please restart your terminal so the updated PATH takes effect.");
            return 0;
        }
        catch (SavoException ex)
        {
            return Out.Fail(ex.Message);
        }
    }
}
