# Savo

**A package manager for LLM skills.**

Savo manages specialist knowledge: installable, discoverable skill packages
that any LLM can load on demand, through a plain CLI. No particular model,
provider or agent framework is required.

```bash
savo install github:someuser/dotnet-performance
savo tags list
savo get-skills dotnet-performance csharp memory-allocation
```

An LLM given a task should discover what's available with `tags list`, load
the relevant skills with `get-skills`, and use `read` to pull in supporting
files as the work progresses. Savo keeps specialist knowledge on disk, next
to the project, instead of bloating a system prompt with all of it up front.

## Installation

```bash
dotnet tool install --global Savo
```

Requires the .NET 10 runtime.

## Self-installation

Run the executable once and, if `savo` isn't on your PATH yet, it offers to
install itself: it copies itself (and any supporting files) to
`~/.savo/bin`, adds that directory to your user PATH (no admin rights needed),
verifies the copy, and tells you to restart your terminal.

You can also install explicitly, any time:

```bash
savo self-install            # ~/.savo/bin (prompts when interactive)
savo self-install /some/dir  # a directory of your choice
```

Self-installation is idempotent, never duplicates PATH entries, and is
skipped when output is piped (so scripts and LLMs never block on a prompt).
Set `SAVO_SKIP_SELF_INSTALL=1` to disable it entirely.

## Projects and scopes

Skills live at two scopes:

| Scope | Location | Recorded in |
| --- | --- | --- |
| Project | `<project>/.savo/skills/<name>` | `<project>/savo.json` |
| Global | `~/.savo/skills/<name>` | `~/.savo/global.json` |

The project manifest (`savo.json`, created by `savo init` or automatically by
the first project-local install) is the project's package definition. It
records everything needed to reproduce the skill environment: skill name,
exact source, install mode, branch, revision.

Project skills take precedence over global skills with the same name.
Global installs never modify a project's `savo.json`. Commands look upward
from the current directory for the nearest `savo.json`; a project install
that finds none creates one in the current directory.

## Commands

```bash
savo init                                            # create savo.json here
savo install github:user/repo                        # project scope
savo install github:user/repo -g                     # global scope
savo install github:user/repo --mode http            # snapshot instead of git clone
savo install github:user/repo --branch dev
savo install github:user/repo --revision <commit>    # pinned
savo remove github:user/repo                         # by source or skill name
savo update                                          # everything in scope
savo update dotnet-performance                       # one skill (project, else global)
savo update dotnet-performance -g                    # force global scope
savo rollback dotnet-performance                     # back to the pre-update revision
savo rollback dotnet-performance <revision>
savo list                                            # effective view (project over global)
savo list -g                                         # global only
savo list --project                                  # project only
savo info dotnet-performance                         # or a full source string
savo tags list
savo get-skills dotnet-performance csharp async
savo introduce                                       # introduce Savo into the conversation
savo introduce --full                                # preload every skill inline
savo stage                                           # list lifecycle stages
savo stage list
savo stage research                                  # enter a lifecycle stage
savo skills fetch remote                             # list remote skill repos (SavoCLI org)
savo skills fetch remote dotnet                      # filter by runtime segment
savo skills fetch remote --runtime ecma --pack react # filter flags also work
savo skills fetch remote dotnet-performance --install # install the single match
savo read dotnet-performance instructions/allocations.md
savo paths                                           # where everything lives
savo self-install [directory]
savo --help
savo --version
```

Aliases: `rm`, `ls`, `up`, `get-skill`, `get-file`, `intro`, `stages`, `skill`.

`install`, `remove` and `update` accept several sources or names in one
call. Read commands (`list`, `info`, `tags`, `get-skills`, `read`,
`introduce`, `stage`, `skills`) accept `-g`/`--global` or `-p`/`--project` to restrict
the scope; the default is the effective merged view. Value flags accept the
`--mode=http` form, `--revision` also takes `--ref`/`--rev`, short flags
combine (`-gp` works), and `-h`/`-v` are the short forms of `--help` and
`--version`.

`savo update` with no names updates the project skills (the global skills
when outside a project); add `-g` or `--project` to force one scope.

### Machine-readable output

Add `--json` to any command for a single JSON object on stdout. This is
recommended for LLMs and scripts. Errors become `{"error": "..."}` (or an `errors` array
for multi-target commands) and the exit code is non-zero. Human output goes
to stdout, errors to stderr, so the two never mix.

### Discovering remote skills

`savo skills fetch remote` lists the public repositories under the
`SavoCLI` GitHub organization. Repository names follow
`[runtime]-[pack]` (for example `dotnet-performance` is runtime
`dotnet`, pack `performance`; `ecma-three-js` is runtime `ecma`, pack
`three-js`), so they filter by runtime segment:

```bash
savo skills fetch remote                            # everything
savo skills fetch remote dotnet                     # positional runtime filter
savo skills fetch remote --runtime ecma             # flag form
savo skills fetch remote --pack react               # pack text filter
savo skills fetch remote ecma react                 # runtime + text filters
savo skills fetch remote dotnet-performance --install   # install the one match
savo skills fetch remote dotnet-performance --install -g
```

Each row shows the repository, its runtime/pack split, whether it is
already installed (project/global), and its description. Add `--json`
for structured output (name, runtime, pack, description, URL, default
branch, stars, archived/fork flags, installed scopes), `--installed-only`
to show only installed packs, and `-g`/`--project` to scope those
installed markers and any `--install`. `--install` requires exactly
one match after filtering and installs it as
`github:SavoCLI/<repo>` through the normal installer, honouring
`-g`, `--mode`, `--branch`, and `--revision`. Listing is a plain
unauthenticated GitHub API request whose JSON response is parsed by
Savo; no GitHub CLI or credentials are required.

## Package sources

| Source | Meaning |
| --- | --- |
| `github:user/repo` | GitHub repository |
| `gitlab:user/repo` | GitLab repository (subgroups allowed) |
| `bitbucket:user/repo` | Bitbucket repository |
| `url:https://example.com/skill.zip` | Exact URL of a `.zip` archive, used verbatim and never reconstructed (`file://` reads a local zip) |
| `local:/path/to/skill` | A directory on this machine (development) |

A bare `https://…` URL is treated as `url:`, and a bare existing directory as
`local:`.

### Install modes

**Git mode** (default for git hosts) clones the repository and keeps its
`.git`, so you can see exactly which revision is installed (`info`, `list`),
update to newer revisions, roll back to the previous one, and pin to a
branch or commit. Updates that would move a pinned skill are skipped unless
you pass `--revision` / `--branch`. `savo rollback` needs a git-mode install:
with no revision it returns to the revision from before the last update, and
with one it checks out that revision.

**HTTP mode** (default for `url:`) downloads a zip snapshot (for git hosts,
the host's archive endpoint, using the `main` branch unless `--branch` or
`--revision` says otherwise) with no cloning and no history. Updating simply
re-downloads the latest snapshot. Use it when you don't need history, or when
`git` isn't available.

**Local mode** copies a directory snapshot; used for `local:` sources.
`--mode git` also works for `url:` and `local:` sources, cloning the URL or
path directly.

## Skill packages

A skill is a **directory**, not a single file. It must contain a
`skill.json` manifest and an entrypoint (default `SKILL.md`):

```json
{
  "name": "dotnet-performance",
  "version": "1.0.0",
  "description": "Specialist .NET performance analysis",
  "tags": ["dotnet", "csharp", "memory-allocation", "async"],
  "entrypoint": "SKILL.md"
}
```

`name` may be omitted, in which case the directory or repository name is
used; `version`, `description` and `tags` are optional, and `entrypoint`
defaults to `SKILL.md`.

Everything else is up to the author: instructions, references, examples,
tools, assets:

```text
dotnet-performance/
├── skill.json
├── SKILL.md                  <- entrypoint, returned by get-skills
├── instructions/
│   ├── allocations.md
│   └── async-programming.md
├── references/
│   └── performance-checklist.md
├── examples/
└── tools/
```

See [`examples/dotnet-performance`](examples/dotnet-performance) and
[`examples/security-audit`](examples/security-audit) for working samples.
If a repository (or zip) has `skill.json` in a subdirectory, that
subdirectory is taken as the skill root.

### Tags: discovery for LLMs

Tags are loose labels, not a taxonomy. `savo tags list` returns every tag
across the effective (project + global) skills; `savo get-skills <tags…>`
resolves each token as a skill name first, then as a tag, and returns each
matching skill once, with its entrypoint content inline plus an inventory of
supporting files (with contents in JSON mode). `savo read <skill> <path>`
loads any single supporting file later, when the work actually needs it.

### Introducing Savo into the conversation

When a user says "use Savo too" or asks the LLM to run `savo introduce`,
Savo introduces itself: it greets the LLM as the skill lookup system for the
task, explains that it can supply specialist skills for the user's goal, and
hands over the available tags and skill index. No skill content is loaded at
that point. The LLM then figures out what skills are necessary from the tags
and looks them up on demand with `savo get-skills <tag>...` and
`savo read <skill-name> <path>`, coming back to Savo whenever a new
specialism becomes relevant. The user does not need to know any skill names
or tags. Add `--json` for a structured version (its `loaded` and `full`
flags say whether anything was preloaded), or `--full` to preload every
skill inline instead, for LLMs that cannot run commands themselves. Like
other read commands it respects `-g`/`--project` scoping.

### Lifecycle stages

Savo can organise a task into physical stages, so the LLM always knows what
phase it is in and what to do next:

```text
research -> confirm -> execute -> quality-control -> review
```

`savo stage` or `savo stage list` lists the stages. `savo stage <name>`
enters one: it states the stage purpose, what to do now, any reminders your
project has defined for that stage, the skills configured for that stage
loaded inline, the checks that must pass before moving on, and the next
stage to run. Add `--json` for the structured stage definition plus the
loaded skills. Stage names ignore case, spaces and underscores, so
`quality control` works as well as `quality-control`, and aliases include
`qc` for quality-control and `final-review` for review. With no skills
installed the guidance still applies and the stage tells the LLM to look
skills up by tag as the task requires. Stages are read from the current
project's `savo.json`; outside a project only the built-in stages apply.

Projects define their own stages, or change the built-in ones, in `savo.json`
under `"stages"`. A stage definition only needs the fields it sets: anything
left out keeps the built-in value of the stage it overrides. Reminders are
entirely up to the project; Savo ships the stage workflow only and no
reminders of its own. For example, a project that wants a performance pass
between execution and quality control can add:

```json
"stages": {
  "performance": {
    "title": "Performance pass",
    "next": "quality-control",
    "tags": ["performance", "memory-allocation"],
    "skills": ["dotnet-performance"],
    "instructions": ["Measure before changing anything, then measure again afterwards."],
    "reminders": ["Put whatever your project wants repeated here."],
    "checks": ["Before and after measurements are recorded."]
  },
  "execute": { "next": "performance" }
}
```

Stage fields: `title`, `description`, `next`, `tags` (skills to load by tag),
`skills` (skill names or tags to load, like `get-skills` tokens),
`instructions`, `reminders`, `checks`, and `aliases`.

## Configuration

| Variable | Effect |
| --- | --- |
| `SAVO_HOME` | Override the global directory (default `~/.savo`) |
| `SAVO_SKIP_SELF_INSTALL=1` | Never prompt/offer self-installation |

## Safety model

Skills are untrusted third-party content. Savo treats them as data:

- Installing a skill copies files only. Nothing in a package is ever
  executed by Savo, automatically or otherwise.
- Zip extraction refuses entries that would escape the package directory.
- `read` refuses paths outside the skill directory.
- Tools bundled inside a skill run only if/when a human or LLM explicitly
  invokes them, like any other file on disk.
