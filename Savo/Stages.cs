namespace Savo;

/// <summary>A lifecycle stage with every field resolved (built-ins merged with project definitions).</summary>
public sealed class ResolvedStage
{
    public required string Name { get; init; }
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string? Next { get; set; }
    public List<string> Tags { get; init; } = new();
    public List<string> Skills { get; init; } = new();
    public List<string> Instructions { get; init; } = new();

    /// <summary>Reminders come only from project-defined stages; the core ships none.</summary>
    public List<string> Reminders { get; init; } = new();

    public List<string> Checks { get; init; } = new();
    public List<string> Aliases { get; init; } = new();
}

/// <summary>
/// Lifecycle ("stage") definitions. Savo ships a default five-stage flow:
/// research, confirm, execute, quality-control, review. A project can define
/// its own stages (or override built-ins field by field) in <c>savo.json</c>
/// under <c>"stages"</c>; that is also where any stage reminders live, since
/// what an LLM should be reminded about is the project's call, not the core's.
/// </summary>
public static class StageStore
{
    /// <summary>Loads stages for the project containing <paramref name="cwd"/> (built-ins when there is none),
    /// merged with any project definitions, in lifecycle sequence order.</summary>
    public static List<ResolvedStage> LoadStages(string cwd, out string? projectRoot)
    {
        projectRoot = SavoPaths.FindProjectRoot(cwd);
        var stages = BuiltinStages();

        if (projectRoot is not null)
        {
            var userStages = ManifestStore.LoadProject(projectRoot).Stages;
            if (userStages is not null)
            {
                foreach (var (key, definition) in userStages)
                {
                    var name = NormalizeName(key);
                    if (name.Length == 0)
                        continue;
                    var index = stages.FindIndex(s => s.Name == name);
                    if (index >= 0)
                        stages[index] = Merge(stages[index], definition);
                    else
                        stages.Add(FromDefinition(name, definition));
                }
            }
        }

        return Sequence(stages);
    }

    private static ResolvedStage Merge(ResolvedStage builtin, StageDefinition user) => new()
    {
        Name = builtin.Name,
        Title = user.Title ?? builtin.Title,
        Description = user.Description ?? builtin.Description,
        Next = user.Next ?? builtin.Next,
        Tags = user.Tags ?? builtin.Tags,
        Skills = user.Skills ?? builtin.Skills,
        Instructions = user.Instructions ?? builtin.Instructions,
        Reminders = user.Reminders ?? builtin.Reminders,
        Checks = user.Checks ?? builtin.Checks,
        Aliases = builtin.Aliases
            .Concat((user.Aliases ?? new List<string>()).Select(NormalizeName))
            .Where(a => a.Length > 0 && a != builtin.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
    };

    private static ResolvedStage FromDefinition(string name, StageDefinition user) => new()
    {
        Name = name,
        Title = user.Title ?? Prettify(name),
        Description = user.Description ?? "",
        Next = user.Next,
        Tags = user.Tags ?? new List<string>(),
        Skills = user.Skills ?? new List<string>(),
        Instructions = user.Instructions ?? new List<string>(),
        Reminders = user.Reminders ?? new List<string>(),
        Checks = user.Checks ?? new List<string>(),
        Aliases = (user.Aliases ?? new List<string>())
            .Select(NormalizeName)
            .Where(a => a.Length > 0 && a != name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
    };

    /// <summary>Finds a stage by name or alias (case, space and underscore insensitive).</summary>
    public static ResolvedStage? Resolve(IReadOnlyList<ResolvedStage> stages, string nameOrAlias)
    {
        var wanted = NormalizeName(nameOrAlias);
        return stages.FirstOrDefault(s =>
            s.Name == wanted
            || s.Aliases.Any(a => string.Equals(a, wanted, StringComparison.OrdinalIgnoreCase)));
    }

    public static string NormalizeName(string name)
    {
        var parts = name.Trim().ToLowerInvariant()
            .Split(new[] { ' ', '\t', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join("-", parts);
    }

    private static string Prettify(string name) =>
        name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..].Replace('-', ' ');

    /// <summary>
    /// Orders stages by following "next" pointers from the entry stage (the one
    /// nothing points to), appending any stages the chain does not reach.
    /// Alias targets in "next" are resolved to canonical stage names.
    /// </summary>
    private static List<ResolvedStage> Sequence(List<ResolvedStage> stages)
    {
        var aliasMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var stage in stages)
        {
            aliasMap[stage.Name] = stage.Name;
            foreach (var alias in stage.Aliases)
                aliasMap.TryAdd(alias, stage.Name);
        }
        foreach (var stage in stages)
        {
            if (stage.Next is not null)
            {
                var normalized = NormalizeName(stage.Next);
                stage.Next = aliasMap.TryGetValue(normalized, out var canonical)
                    ? canonical
                    : normalized;
            }
        }

        var byName = stages.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        var pointedTo = new HashSet<string>(
            stages.Select(s => s.Next).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        var current = stages.FirstOrDefault(s => !pointedTo.Contains(s.Name)) ?? stages.FirstOrDefault();

        var result = new List<ResolvedStage>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (current is not null && seen.Add(current.Name))
        {
            result.Add(current);
            current = current.Next is not null && byName.TryGetValue(current.Next, out var next)
                ? next
                : null;
        }
        foreach (var stage in stages)
        {
            if (seen.Add(stage.Name))
                result.Add(stage);
        }
        return result;
    }

    private static ResolvedStage Stage(
        string name, string title, string description, string? next,
        string[] instructions, string[] checks, string[]? aliases = null,
        string[]? tags = null, string[]? skills = null) => new()
    {
        Name = name,
        Title = title,
        Description = description,
        Next = next,
        Instructions = instructions.ToList(),
        Checks = checks.ToList(),
        Aliases = (aliases ?? Array.Empty<string>()).Select(NormalizeName).ToList(),
        Tags = (tags ?? Array.Empty<string>()).ToList(),
        Skills = (skills ?? Array.Empty<string>()).ToList(),
        Reminders = new List<string>(),
    };

    private static List<ResolvedStage> BuiltinStages() => new()
    {
        Stage(
            "research", "Research",
            "Understand the goal and gather evidence before changing anything.",
            "confirm",
            new[]
            {
                "Work out what the user is asking for and what success looks like.",
                "Use `savo tags list` and load the skills that match the task with `savo get-skills <tag>...`. Keep looking skills up as new specialisms appear.",
                "Inspect the relevant code, configuration and documentation. Search the web when the task depends on current or external facts, preferring primary sources.",
                "Identify constraints, unknowns, risks and anything the work is likely to touch. Do not start generating the solution yet.",
            },
            new[]
            {
                "The goal and what success looks like are clear.",
                "Relevant skills have been looked up, or their absence has been noted.",
                "Unknowns, risks and affected areas are identified.",
                "You are ready to present a plan for confirmation.",
            },
            aliases: new[] { "discovery", "explore" }),

        Stage(
            "confirm", "User confirmation",
            "Present the plan and get the user on board before execution starts.",
            "execute",
            new[]
            {
                "Present a concise plan: the goal, the approach, the skills you will use, the files or areas likely to change, and the main risks or alternatives.",
                "Ask the user to confirm the plan or adjust it, then wait for their reply before executing.",
                "If the user has already approved this plan or explicitly asked you to proceed without confirmation, note that as the confirmation and continue.",
            },
            new[]
            {
                "The user has seen the plan and approved it, or explicitly asked you to proceed without confirmation.",
                "The plan reflects any changes the user asked for.",
            },
            aliases: new[] { "confirmation", "approval" }),

        Stage(
            "execute", "Execution",
            "Do the actual generation work, following the confirmed plan.",
            "quality-control",
            new[]
            {
                "Implement the confirmed plan.",
                "Load skills on demand whenever the work enters a specialism: `savo get-skills <tag>...` to load a skill, `savo read <skill-name> <path>` for its supporting files.",
                "If the plan turns out to be wrong, go back to the research or confirm stage and re-plan with the user instead of silently expanding the work.",
            },
            new[]
            {
                "The confirmed plan has been implemented.",
                "Skills were looked up as new specialisms came up during the work.",
                "You are ready to put the result through quality control.",
            },
            aliases: new[] { "implement", "build", "generation" }),

        Stage(
            "quality-control", "Quality control",
            "Check the result with quality-focused skills and verification.",
            "review",
            new[]
            {
                "Load the quality control skills for this stage (loaded below where installed).",
                "Run the relevant build, tests, linters or other verification for the work.",
                "Compare the result against the confirmed plan: inspect the changes for defects, edge cases and regressions, and fix what you find.",
                "If a fix needs changes outside the confirmed plan, take it back to the confirm stage.",
            },
            new[]
            {
                "Relevant verification has been run, and its outcome is recorded honestly.",
                "The changes have been reviewed against the plan.",
                "No known blocking findings remain, or they have been reported to the user.",
            },
            aliases: new[] { "qc", "quality", "test" },
            tags: new[] { "quality", "testing", "code-review" }),

        Stage(
            "review", "Final review",
            "Review the finished work against the goal and hand it over.",
            null,
            new[]
            {
                "Look up any review skills that match the work with `savo tags list` and `savo get-skills <tag>...`.",
                "Review the completed work against the user's original goal and the confirmed plan.",
                "Summarise what changed, how it was verified, and anything that remains risky, unverified or follow-up work. Present the result to the user for acceptance.",
                "If the user asks for changes, loop back to the relevant earlier stage instead of patching silently.",
            },
            new[]
            {
                "The summary matches what was actually done.",
                "Verification evidence, and anything not verified, is stated plainly.",
                "Follow-ups and remaining risks are explicit.",
            },
            aliases: new[] { "final-review", "final", "handover" }),
    };
}
