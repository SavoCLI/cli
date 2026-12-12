namespace Savo;

public static class Program
{
    public static int Main(string[] args)
    {
        Out.Json = Cli.MentionsJson(args);

        try
        {
            var opts = Cli.Parse(args);
            Out.Json = opts.Json || Out.Json;

            if (opts.Command == "help" || opts.Help)
            {
                PrintHelp(opts.Json);
                return 0;
            }

            if (opts.Command == "version")
            {
                if (opts.Json)
                    return Out.OkJson(new { version = Commands.Version });
                Console.WriteLine($"savo {Commands.Version}");
                return 0;
            }

            if (opts.Command != "self-install")
                SelfInstall.EnsureInstalledOrHint(opts.Json);

            return Commands.Dispatch(opts);
        }
        catch (UsageException ex)
        {
            if (Out.Json)
                Console.WriteLine(Out.JsonOf(new { error = ex.Message }));
            else
            {
                Console.Error.WriteLine($"error: {ex.Message}");
                Console.Error.WriteLine("Run 'savo --help' for usage.");
            }
            return 1;
        }
        catch (SavoException ex)
        {
            return Out.Fail(ex.Message);
        }
        catch (Exception ex)
        {
            return Out.Fail($"unexpected error: {ex.Message}");
        }
    }

    private static void PrintHelp(bool json)
    {
        if (json)
        {
            Console.WriteLine(Out.JsonOf(new { version = Commands.Version, usage = HelpText.Text }));
            return;
        }
        Console.WriteLine(HelpText.Text);
    }
}

public static class HelpText
{
    public const string Text = """
        savo — a package manager for LLM skills

        Usage:
          savo install <source>... [-g] [--mode git|http] [--branch <b>] [--revision <r>]
          savo remove <skill-name-or-source>... [-g]
          savo update [skill-name-or-source]... [-g]
          savo rollback <skill-name> [revision] [-g]
          savo list [-g|--project]
          savo info <skill-name>
          savo tags list
          savo get-skills <tag-or-skill-name>...
          savo introduce [--full]                       introduce Savo into the conversation; tag/skill index for lookup (--full preloads all skills)
          savo stage [list|<name>]                      lifecycle stages: guidance, checks, next stage, stage skills loaded
          savo skills fetch remote [--runtime <r>] [--pack <p>] [--install] [-g]
          savo read <skill-name> <path-inside-skill>
          savo init
          savo paths
          savo self-install [directory]
          savo --version

        Sources:
          github:user/repo          gitlab:user/repo        bitbucket:user/repo
          url:https://example.com/skill.zip     (exact URL of a zip archive)
          local:/path/to/skill                  (development)

        Scopes:
          (default)  install into the current project (.savo/skills + savo.json)
          -g         install globally (~/.savo/skills)
          Project skills take precedence over global skills with the same name.

        Modes:
          git   clone with git; keeps history, supports update/rollback (default for git hosts)
          http  download a zip snapshot; no git history (default for url: sources)

        Flags:
          --json     machine-readable JSON output (recommended for LLMs)
          --mode     git or http
          --branch   branch to install / update to
          --revision pin or move to a specific commit revision
          --runtime  filter remote skills by runtime segment (dotnet, ecma)
          --pack     filter remote skills by pack segment/text
          --install  with skills fetch remote: install the single matching repo

        Typical LLM workflow:
          0. savo skills fetch remote --json          (discover/install packs by runtime when a skill is missing)
          1. savo introduce --json                    (Savo greets you and hands over the tag index)
          2. savo stage research --json               (then tags list / get-skills as the stage directs)
          3. savo stage confirm                       (present the plan and get the user on board)
          4. savo stage execute                       (do the work, loading skills as needed)
          5. savo stage quality-control               (verify with quality skills and checks)
          6. savo stage review                        (final review and hand over)

        Work through the stages in order, looking skills up with
        get-skills/read whenever a specialism comes up. Your project can
        define its own stages in savo.json under "stages".

        When a user says 'use Savo too' or asks you to run 'savo introduce',
        run it, then use the steps above for the rest of the task. Paste the
        output of 'savo introduce --full' into a prompt instead when you
        cannot run commands yourself.

        Environment:
          SAVO_HOME               override the global ~/.savo directory
          SAVO_SKIP_SELF_INSTALL=1  never offer self-installation

        Run 'savo self-install' once to put 'savo' on your PATH.
        """;
}
