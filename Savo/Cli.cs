namespace Savo;

/// <summary>Parsed command line. Parsing is deliberately simple and predictable.</summary>
public sealed class ParsedArgs
{
    public string Command { get; set; } = "help";
    public List<string> Positionals { get; } = new();
    public bool Global { get; set; }
    public bool Project { get; set; }
    public bool Json { get; set; }
    public bool Help { get; set; }
    public bool Full { get; set; }
    public bool Install { get; set; }
    public bool InstalledOnly { get; set; }
    public string? Runtime { get; set; }
    public string? Pack { get; set; }
    public string? Mode { get; set; }
    public string? Branch { get; set; }
    public string? Revision { get; set; }
}

public static class Cli
{
    /// <summary>Cheap pre-scan so JSON mode is known before argument errors are reported.</summary>
    public static bool MentionsJson(string[] args) => args.Any(a => a == "--json");

    public static ParsedArgs Parse(string[] args)
    {
        var parsed = new ParsedArgs();
        if (args.Length == 0)
            return parsed;

        // The command is the first token that doesn't start with '-'.
        var commandIndex = -1;
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("-", StringComparison.Ordinal))
            {
                commandIndex = i;
                break;
            }
        }

        var leading = commandIndex >= 0 ? args.Take(commandIndex) : args;
        foreach (var token in leading)
            ApplyFlag(parsed, token, null, isLeading: true);

        if (commandIndex < 0)
        {
            // Only flags were given (e.g. --help, --version, --json).
            if (args.Any(a => a is "--version" or "-v"))
                parsed.Command = "version";
            else
                parsed.Command = "help";
            return parsed;
        }

        parsed.Command = args[commandIndex].ToLowerInvariant();

        var rest = args.Skip(commandIndex + 1).ToArray();
        var afterDashDash = false;
        for (var i = 0; i < rest.Length; i++)
        {
            var token = rest[i];
            if (!afterDashDash && token == "--")
            {
                afterDashDash = true;
                continue;
            }
            if (!afterDashDash && token.StartsWith("-", StringComparison.Ordinal))
            {
                string? inlineValue = null;
                var eq = token.IndexOf('=');
                var name = token;
                if (eq > 0)
                {
                    name = token[..eq];
                    inlineValue = token[(eq + 1)..];
                }

                if (name is "--mode" or "--branch" or "--revision" or "--ref" or "--rev" or "--runtime" or "--pack")
                {
                    var value = inlineValue;
                    if (value is null)
                    {
                        if (i + 1 >= rest.Length)
                            throw new UsageException($"Option '{name}' requires a value.");
                        value = rest[++i];
                    }
                    ApplyValueFlag(parsed, name, value);
                }
                else
                {
                    ApplyFlag(parsed, name, null, isLeading: false);
                }
                continue;
            }
            parsed.Positionals.Add(token);
        }

        return parsed;
    }

    private static void ApplyValueFlag(ParsedArgs parsed, string name, string value)
    {
        switch (name)
        {
            case "--runtime": parsed.Runtime = value; break;
            case "--pack": parsed.Pack = value; break;
            case "--mode": parsed.Mode = value; break;
            case "--branch": parsed.Branch = value; break;
            case "--revision":
            case "--ref":
            case "--rev": parsed.Revision = value; break;
            default: throw new UsageException($"Unknown option '{name}'. Run 'savo --help' for usage.");
        }
    }

    private static void ApplyFlag(ParsedArgs parsed, string token, string? _unused, bool isLeading)
    {
        switch (token)
        {
            case "--json": parsed.Json = true; return;
            case "--global":
            case "-g": parsed.Global = true; return;
            case "--project":
            case "-p": parsed.Project = true; return;
            case "--full": parsed.Full = true; return;
            case "--install": parsed.Install = true; return;
            case "--installed-only":
            case "--installed": parsed.InstalledOnly = true; return;
            case "--help":
            case "-h": parsed.Help = true; return;
            case "--version":
            case "-v":
                if (isLeading)
                    parsed.Command = "version";
                return;
        }

        // Combined short flags, e.g. -gp.
        if (token.StartsWith("-", StringComparison.Ordinal)
            && !token.StartsWith("--", StringComparison.Ordinal)
            && token.Length > 2)
        {
            foreach (var ch in token[1..])
            {
                switch (ch)
                {
                    case 'g': parsed.Global = true; break;
                    case 'p': parsed.Project = true; break;
                    case 'h': parsed.Help = true; break;
                    default: throw new UsageException($"Unknown option '-{ch}'. Run 'savo --help' for usage.");
                }
            }
            return;
        }

        if (token.StartsWith("-", StringComparison.Ordinal))
            throw new UsageException($"Unknown option '{token}'. Run 'savo --help' for usage.");
    }
}

/// <summary>Output helpers. In JSON mode everything is a single JSON object on stdout.</summary>
public static class Out
{
    public static bool Json { get; set; }

    public static readonly System.Text.Json.JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };

    public static string JsonOf(object payload) =>
        System.Text.Json.JsonSerializer.Serialize(payload, Options);

    public static void PrintJson(object payload) => Console.WriteLine(JsonOf(payload));

    public static int OkJson(object payload)
    {
        PrintJson(payload);
        return 0;
    }

    public static int Fail(string message)
    {
        if (Json)
            PrintJson(new { error = message });
        else
            Console.Error.WriteLine($"error: {message}");
        return 1;
    }
}
