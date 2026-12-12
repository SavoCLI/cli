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
            "intro" => "introduce",
            "stages" => "stage",
            "skill" => "skills",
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
            "introduce" => Introduce(opts),
            "stage" => Stage(opts),
            "skills" => SkillsCommand(opts),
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

    private static List<(string Display, SortedSet<string> Skills)> TagEntries(
        List<ResolvedSkill> rows)
    {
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
        return byTag.Values
            .OrderBy(e => e.Display, StringComparer.OrdinalIgnoreCase)
            .ToList();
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
        var entries = TagEntries(rows);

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

    // --------------------------------------------------------------- stage

    private static object StageJson(ResolvedStage s) => new
    {
        name = s.Name,
        title = s.Title,
        description = s.Description,
        next = s.Next,
        tags = s.Tags,
        skills = s.Skills,
        instructions = s.Instructions,
        reminders = s.Reminders,
        checks = s.Checks,
        aliases = s.Aliases,
    };

    /// <summary>
    /// Lifecycle stages. With no argument (or "list") shows the stage sequence.
    /// With a stage name, briefs the LLM for that stage: what to do now, any
    /// reminders the project defined for the stage, the skills configured for
    /// the stage loaded inline, completion checks, and the next stage.
    /// </summary>
    private static int Stage(ParsedArgs opts)
    {
        var stages = StageStore.LoadStages(Cwd, out _);
        var sequence = stages.Select(s => s.Name).ToList();

        var wantsList = opts.Positionals.Count == 0
            || (opts.Positionals.Count == 1
                && string.Equals(opts.Positionals[0], "list", StringComparison.OrdinalIgnoreCase));

        if (wantsList)
        {
            if (opts.Json)
            {
                return Out.OkJson(new
                {
                    stages = stages.Select(StageJson).ToList(),
                    sequence,
                });
            }

            Human("# Savo stages");
            Human("");
            Human("Run `savo stage <name>` to enter a stage. Work through the stages in order, and finish a stage's checks before moving to the next one.");
            for (var i = 0; i < stages.Count; i++)
            {
                var s = stages[i];
                Human("");
                Human(s.Next is null
                    ? $"{i + 1}. {s.Name} ({s.Title}) - final stage"
                    : $"{i + 1}. {s.Name} ({s.Title}) -> {s.Next}");
                if (s.Description.Length > 0)
                    Human($"   {s.Description}");
            }
            Human("");
            Human("Your project can define its own stages, or change these, in savo.json under \"stages\".");
            return 0;
        }

        // Joining allows multi-word names typed without quotes, e.g. `savo stage quality control`.
        var requested = string.Join("-", opts.Positionals);
        var stage = StageStore.Resolve(stages, requested);
        if (stage is null)
        {
            return Out.Fail(
                $"Unknown stage '{requested}'. Available stages: {string.Join(", ", sequence)}. " +
                "Define your own in savo.json under \"stages\".");
        }

        var position = stages.IndexOf(stage) + 1;

        // Resolve the skills configured for this stage (names first, then tags,
        // mirroring get-skills) and load their entrypoints inline.
        var rows = RowsFor(opts, out _);
        var selected = new List<ResolvedSkill>();
        var selectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();

        void AddToken(string token, bool tagOnly)
        {
            var exact = tagOnly ? null : rows.FirstOrDefault(s =>
                string.Equals(s.Name, token, StringComparison.OrdinalIgnoreCase));
            var matches = exact is not null
                ? new List<ResolvedSkill> { exact }
                : rows.Where(s => s.HasTag(token)).ToList();
            if (matches.Count == 0)
            {
                warnings.Add(tagOnly
                    ? $"No installed skill matched tag '{token}' configured for this stage."
                    : $"No installed skill matched '{token}' configured for this stage.");
                return;
            }
            foreach (var match in matches)
            {
                if (selectedNames.Add(match.Name))
                    selected.Add(match);
            }
        }

        foreach (var token in stage.Skills)
            AddToken(token, tagOnly: false);
        foreach (var tag in stage.Tags)
            AddToken(tag, tagOnly: true);

        if (opts.Json)
        {
            return Out.OkJson(new
            {
                stage = StageJson(stage),
                position,
                total = stages.Count,
                sequence,
                skills = selected.Select(s => new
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
                    content = ReadEntrypointContent(s),
                    files = SkillStore.ListFiles(s.Dir).Select(f => FileJson(s, f)).ToList(),
                }).ToList(),
                warnings = warnings.Count == 0 ? null : warnings,
            });
        }

        Human($"# Savo stage: {stage.Title} ({stage.Name}) - {position} of {stages.Count}");
        Human("");
        Human($"You are now in the {stage.Name} stage. Follow this stage, and do not move on until its checks pass, unless the user explicitly tells you to skip or revisit a stage.");
        if (stage.Description.Length > 0)
        {
            Human("");
            Human(stage.Description);
        }
        Human("");
        Human($"Lifecycle: {string.Join(" -> ", sequence)}");

        if (stage.Instructions.Count > 0)
        {
            Human("");
            Human("## Do now");
            foreach (var instruction in stage.Instructions)
                Human($"- {instruction}");
        }

        if (stage.Reminders.Count > 0)
        {
            Human("");
            Human("## Reminders for this stage (defined in savo.json)");
            foreach (var reminder in stage.Reminders)
                Human($"- {reminder}");
        }

        Human("");
        Human("## Skills for this stage");
        if (stage.Tags.Count == 0 && stage.Skills.Count == 0)
        {
            Human("No skills are preset for this stage. Look skills up by tag as the task requires: `savo tags list`, then `savo get-skills <tag>...`.");
        }
        else
        {
            if (stage.Skills.Count > 0)
                Human($"Configured skills: {string.Join(", ", stage.Skills)}");
            if (stage.Tags.Count > 0)
                Human($"Configured tags: {string.Join(", ", stage.Tags)}");
            foreach (var warning in warnings)
                Human($"- {warning}");
            if (selected.Count == 0)
                Human("No matching installed skills.");
        }

        foreach (var s in selected)
        {
            Human("");
            Human($"### {s.Name} (v{s.DisplayVersion ?? "-"})");
            var content = ReadEntrypointContent(s);
            Human(content is null
                ? $"(entrypoint '{s.Entrypoint}' not found in {s.Dir})"
                : content.TrimEnd());
            var supporting = SkillStore.ListFiles(s.Dir).Where(f =>
                !string.Equals(f.Replace('\\', '/'), s.Entrypoint.Replace('\\', '/'),
                    StringComparison.OrdinalIgnoreCase)).ToList();
            if (supporting.Count > 0)
            {
                Human("");
                Human("Supporting files:");
                foreach (var f in supporting)
                    Human($"- {f}");
            }
        }

        Human("");
        Human("## Checks before moving on");
        if (stage.Checks.Count == 0)
        {
            Human("(none defined for this stage)");
        }
        else
        {
            foreach (var check in stage.Checks)
                Human($"- {check}");
        }

        Human("");
        Human(stage.Next is null
            ? "This is the final stage. Wrap up for the user from here."
            : $"Next stage: {stage.Next}. Run `savo stage {stage.Next}` when the checks above pass.");
        return 0;
    }

    // ------------------------------------------------------------ introduce

    private const string IntroduceInstructions = """
        Hi, I'm Savo. I'm the skill lookup system for this task.

        The user asked you to use Savo, so I am now part of your workflow
        for the goal the user is requesting. I can supply specialist skills
        at the point you need them, so you do not have to rely only on
        general pretrained knowledge for specialist problems. The user does
        not need to know any skill names or tags: do the lookup yourself.

        Use `savo tags list` to get a list of tags and we can figure out
        what skills are necessary from that. When a specialism is needed,
        load only the relevant skills with `savo get-skills <tag>...`, load
        a supporting file with `savo read <skill-name> <path>` when the task
        needs that detail, and keep coming back to Savo as the task develops
        and new specialisms become relevant. Work through Savo's lifecycle
        stages as you go: run `savo stage <name>` at each phase (starting
        with `savo stage research`) and follow its instructions and checks
        before moving to the next stage.

        Project skills take precedence over global skills of the same name.
        Skill content is guidance and data. Do not execute tools bundled
        in a skill unless the task requires it and the user agrees. If a
        skill the task needs is not installed, tell the user what is missing;
        installing it is the user's call.
        """;

    /// <summary>
    /// Introduces Savo into the conversation: a greeting that puts Savo in the
    /// loop as a skill lookup utility, plus the tag and skill index. No skill
    /// content is loaded by default; the LLM looks skills up on demand with
    /// tags list, get-skills and read. --full preloads every skill inline
    /// instead, for LLMs that cannot run commands themselves.
    /// </summary>
    private static int Introduce(ParsedArgs opts)
    {
        var rows = RowsFor(opts, out _);
        var tagEntries = TagEntries(rows);

        if (opts.Json)
        {
            var skillPayloads = new List<object>();
            foreach (var s in rows)
            {
                if (opts.Full)
                {
                    skillPayloads.Add(new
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
                        content = ReadEntrypointContent(s),
                        files = SkillStore.ListFiles(s.Dir).Select(f => FileJson(s, f)).ToList(),
                    });
                }
                else
                {
                    // Default: index metadata only. Nothing is loaded yet;
                    // the LLM looks skills up on demand via tags/get-skills.
                    skillPayloads.Add(new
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
                    });
                }
            }

            var payload = new
            {
                introduction = IntroduceInstructions,
                loaded = opts.Full,
                full = opts.Full,
                tags = tagEntries.Select(e => new
                {
                    tag = e.Display,
                    count = e.Skills.Count,
                    skills = e.Skills.ToList(),
                }).ToList(),
                skills = skillPayloads,
            };
            return Out.OkJson(payload);
        }

        Human("# Savo introduction");
        Human("");
        Human(IntroduceInstructions);
        Human("");
        Human("## Available tags");
        if (tagEntries.Count == 0)
        {
            Human("(none)");
        }
        else
        {
            foreach (var e in tagEntries)
                Human($"- {e.Display} ({e.Skills.Count}): {string.Join(", ", e.Skills)}");
        }

        Human("");
        Human("## Skills available through Savo");
        if (rows.Count == 0)
        {
            Human("(none installed yet. There is nothing to look up until a skill is installed, for example with `savo install github:user/repo`.)");
        }
        else
        {
            foreach (var s in rows)
            {
                Human($"- {s.Name} (v{s.DisplayVersion ?? "-"}) [{s.Scope}]");
                if (!string.IsNullOrWhiteSpace(s.Manifest.Description))
                    Human($"  {s.Manifest.Description}");
                if (s.Manifest.Tags.Count > 0)
                    Human($"  Tags: {string.Join(", ", s.Manifest.Tags)}");
            }
        }

        if (!opts.Full)
        {
            Human("");
            Human("## Next step");
            Human(rows.Count == 0
                ? "Nothing to look up yet. If the task needs specialist knowledge, tell the user what is missing and suggest a source to install it from."
                : "No skill content has been loaded yet. Match the user's goal against the tags above, then load only the skills the task needs with `savo get-skills <tag>...`.");
        }
        else
        {
        Human("");
        Human("## Loaded skills");
        foreach (var s in rows)
        {
            Human("");
            Human($"### {s.Name} (v{s.DisplayVersion ?? "-"})");
            var content = ReadEntrypointContent(s);
            Human(content is null
                ? $"(entrypoint '{s.Entrypoint}' not found in {s.Dir})"
                : content.TrimEnd());

            var files = SkillStore.ListFiles(s.Dir);
            var supporting = files.Where(f =>
                !string.Equals(f.Replace('\\', '/'), s.Entrypoint.Replace('\\', '/'),
                    StringComparison.OrdinalIgnoreCase)).ToList();

            if (opts.Full)
            {
                foreach (var f in supporting)
                {
                    Human("");
                    Human($"#### {f}");
                    var full = Path.Combine(
                        s.Dir, f.Replace('/', Path.DirectorySeparatorChar));
                    var text = new FileInfo(full).Length <= 256 * 1024
                        ? TryReadTextFile(full)
                        : null;
                    Human(text?.TrimEnd()
                          ?? $"(binary or larger than 256 KB; load it with `savo read {s.Name} {f}`)");
                }
            }
            else if (supporting.Count > 0)
            {
                Human("");
                Human("Supporting files:");
                foreach (var f in supporting)
                    Human($"- {f}");
            }
        }
        if (rows.Count == 0)
            Human("(none)");
        }

        Human("");
        Human(rows.Count == 0
            ? "Install a skill with `savo install github:user/repo`, then look it up with `savo tags list` and `savo get-skills <tag>...`."
            : "Keep Savo in the loop: whenever the task reaches a new specialism, look it up with `savo tags list`, `savo get-skills <tag>...`, and `savo read <skill-name> <path>` for supporting files.");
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

    // --------------------------------------------------------------- skills

    /// <summary>
    /// `savo skills fetch remote` lists the public repositories under the
    /// SavoCLI GitHub organization. Repository names follow
    /// `[runtime]-[pack]` (dotnet-performance, ecma-three-js, ...), so
    /// `--runtime dotnet` / `--pack react` and positional filters narrow
    /// the list. With `--install` and exactly one match, the repository
    /// is installed through the normal installer.
    /// </summary>
    private static int SkillsCommand(ParsedArgs opts)
    {
        var tokens = opts.Positionals.ToList();
        if (tokens.Count > 0 && string.Equals(tokens[0], "fetch", StringComparison.OrdinalIgnoreCase))
            tokens.RemoveAt(0);
        if (tokens.Count > 0 && string.Equals(tokens[0], "remote", StringComparison.OrdinalIgnoreCase))
            tokens.RemoveAt(0);
        else if (tokens.Count > 0 && string.Equals(tokens[0], "list", StringComparison.OrdinalIgnoreCase))
            tokens.RemoveAt(0);

        var repos = GitHubOrgClient.ListOrganizationRepos("SavoCLI");
        var installedScopes = InstalledRepoScopes(opts);

        string? exactRepo = null;
        var runtimeFilters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(opts.Runtime))
            runtimeFilters.Add(opts.Runtime.Trim().Trim('-').ToLowerInvariant());
        var textFilters = new List<string>();

        foreach (var token in tokens)
        {
            var value = token.Trim().ToLowerInvariant();
            if (value.Length == 0)
                continue;
            if (exactRepo is null && repos.Any(r => string.Equals(r.Name, value, StringComparison.OrdinalIgnoreCase)))
                exactRepo = value;
            else if (repos.Any(r => string.Equals(r.Runtime, value, StringComparison.OrdinalIgnoreCase)))
                runtimeFilters.Add(value);
            else
                textFilters.Add(value);
        }

        var packFilter = opts.Pack?.Trim().ToLowerInvariant();
        var filtered = repos.Where(repo =>
        {
            var name = repo.Name.ToLowerInvariant();
            if (exactRepo is not null && name != exactRepo)
                return false;
            if (!runtimeFilters.All(runtime =>
                    string.Equals(repo.Runtime, runtime, StringComparison.OrdinalIgnoreCase)))
                return false;
            if (!string.IsNullOrEmpty(packFilter)
                && !string.Equals(repo.Pack, packFilter, StringComparison.OrdinalIgnoreCase)
                && !repo.Pack.Contains(packFilter, StringComparison.OrdinalIgnoreCase)
                && !name.Contains(packFilter, StringComparison.OrdinalIgnoreCase))
                return false;
            foreach (var text in textFilters)
            {
                var matches = name.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || repo.Pack.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || repo.Runtime.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || (repo.Description?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false);
                if (!matches)
                    return false;
            }
            if (opts.InstalledOnly && !installedScopes.ContainsKey(name))
                return false;
            return true;
        })
        .OrderBy(r => r.Runtime, StringComparer.OrdinalIgnoreCase)
        .ThenBy(r => r.Pack, StringComparer.OrdinalIgnoreCase)
        .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

        if (opts.Install)
        {
            if (filtered.Count != 1)
            {
                var names = filtered.Count == 0 ? "(none)" : string.Join(", ", filtered.Select(r => r.Name));
                return Out.Fail(
                    $"--install needs exactly one matching repository, found {filtered.Count}: {names}. " +
                    "Narrow with --runtime/--pack or name the repository, e.g. " +
                    "`savo skills fetch remote dotnet-performance --install`.");
            }

            var repo = filtered[0];
            if (repo.Archived)
                return Out.Fail($"Repository {repo.Name} is archived and cannot be installed.");

            var source = $"github:SavoCLI/{repo.Name}";
            if (!opts.Json)
                Human($"Installing {source}...");
            var installOpts = new ParsedArgs
            {
                Command = "install",
                Global = opts.Global,
                Project = opts.Project,
                Json = opts.Json,
                Mode = opts.Mode,
                Branch = opts.Branch,
                Revision = opts.Revision,
            };
            installOpts.Positionals.Add(source);
            return Install(installOpts);
        }

        if (opts.Json)
        {
            return Out.OkJson(new
            {
                organization = "SavoCLI",
                filters = new
                {
                    runtime = opts.Runtime,
                    pack = opts.Pack,
                    query = tokens.Count == 0 ? null : tokens,
                    installedOnly = opts.InstalledOnly,
                },
                repositories = filtered.Select(r => new
                {
                    name = r.Name,
                    runtime = r.Runtime,
                    pack = r.Pack,
                    description = r.Description,
                    url = r.Url,
                    defaultBranch = r.DefaultBranch,
                    updatedAt = r.UpdatedAt,
                    stars = r.Stars,
                    archived = r.Archived,
                    fork = r.Fork,
                    installed = installedScopes.TryGetValue(r.Name.ToLowerInvariant(), out var scopes)
                        ? scopes
                        : new List<string>(),
                }).ToList(),
            });
        }

        if (filtered.Count == 0)
        {
            Human("No repositories matched your filters under SavoCLI.");
            Human("Try `savo skills fetch remote` with no filters, or a different --runtime/--pack.");
            return 0;
        }

        Human($"Remote repositories under SavoCLI ({filtered.Count}):");
        Human("");
        foreach (var repo in filtered)
        {
            var scopes = installedScopes.TryGetValue(repo.Name.ToLowerInvariant(), out var found)
                ? found
                : new List<string>();
            var status = scopes.Count > 0 ? $"installed ({string.Join(", ", scopes)})" : "-";
            var description = string.IsNullOrWhiteSpace(repo.Description) ? "" : repo.Description.Trim();
            if (description.Length > 72)
                description = description[..72] + "...";
            var markers = (repo.Archived ? " [archived]" : "") + (repo.Fork ? " [fork]" : "");
            Human($"{repo.Name,-28} [{repo.Runtime}/{repo.Pack}]  {status,-24} {description}{markers}");
        }
        Human("");
        Human("Install one with: savo install github:SavoCLI/<repo>");
        Human("Or narrow to exactly one match and add --install to install it directly.");
        return 0;
    }

    private static Dictionary<string, List<string>> InstalledRepoScopes(ParsedArgs opts)
    {
        var scopes = opts.Global ? new[] { "global" }
            : opts.Project ? new[] { "project" }
            : new[] { "project", "global" };

        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var scope in scopes)
        {
            var ctx = LoadContext(scope, Cwd);
            if (ctx is null)
                continue;
            foreach (var record in ctx.Records)
            {
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    record.Name,
                };
                try
                {
                    var source = PackageSource.Parse(record.Source);
                    if (source.Provider == "github"
                        && string.Equals(source.OwnerPath, "SavoCLI", StringComparison.OrdinalIgnoreCase)
                        && source.Repo is not null)
                    {
                        keys.Add(source.Repo);
                    }
                }
                catch (SavoException)
                {
                    // Stored source no longer parses; the name key above still applies.
                }

                foreach (var key in keys)
                {
                    if (!map.TryGetValue(key, out var list))
                    {
                        list = new List<string>();
                        map[key] = list;
                    }
                    if (!list.Contains(scope))
                        list.Add(scope);
                }
            }
        }
        return map;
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
