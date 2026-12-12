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

## Building

Requires the .NET 10 SDK.

```bash
dotnet build -c Release
```

For a distributable, self-contained single-file executable:

```bash
# Windows
dotnet publish Savo/Savo.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish/win-x64

# Linux
dotnet publish Savo/Savo.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o publish/linux-x64

# macOS (Apple silicon)
dotnet publish Savo/Savo.csproj -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true -o publish/osx-arm64
```

## NuGet.org

Savo is also published to NuGet.org as a .NET tool. The tool package runs on
the .NET 10 runtime, so it is not self-contained like the executables above:

```bash
dotnet tool install --global Savo
savo --version
```

### Publishing with Trusted Publishing

Publishing to NuGet.org uses Trusted Publishing (OIDC) through GitHub
Actions (`.github/workflows/publish-nuget.yml`), so no long-lived NuGet API
key is stored in the repository. One-time setup on NuGet.org: create a
trusted publisher for GitHub Actions with these values:

| Setting | Value |
| --- | --- |
| Repository owner | your GitHub owner |
| Repository name | this repository |
| Workflow file | `publish-nuget.yml` |
| Environment | leave blank |

If your NuGet.org username differs from your GitHub username, set a
repository variable named `NUGET_ORG_USER` to your NuGet.org username.

To publish, push a version tag such as `v0.2.0` (the tag number becomes the
package version), or run the workflow manually from the Actions tab (which
uses the version in `Savo/Savo.csproj`). The package embeds this README file.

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
Global installs never modify a project's `savo.json`.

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
savo info dotnet-performance
savo tags list
savo get-skills dotnet-performance csharp async
savo read dotnet-performance instructions/allocations.md
savo paths                                           # where everything lives
savo self-install [directory]
savo --version
```

Aliases: `rm`, `ls`, `up`, `get-skill`, `get-file`.

### Machine-readable output

Add `--json` to any command for a single JSON object on stdout. This is
recommended for LLMs and scripts. Errors become `{"error": "..."}` (or an `errors` array
for multi-target commands) and the exit code is non-zero. Human output goes
to stdout, errors to stderr, so the two never mix.

## Package sources

| Source | Meaning |
| --- | --- |
| `github:user/repo` | GitHub repository |
| `gitlab:user/repo` | GitLab repository (subgroups allowed) |
| `bitbucket:user/repo` | Bitbucket repository |
| `url:https://example.com/skill.zip` | Exact URL of a `.zip` archive, used verbatim and never reconstructed |
| `local:/path/to/skill` | A directory on this machine (development) |

A bare `https://…` URL is treated as `url:`, and a bare existing directory as
`local:`. New providers slot into `Sources.cs` without touching the rest.

### Install modes

**Git mode** (default for git hosts) clones the repository and keeps its
`.git`, so you can see exactly which revision is installed (`info`, `list`),
update to newer revisions, roll back to the previous one, and pin to a
branch or commit. Updates that would move a pinned skill are skipped unless
you pass `--revision` / `--branch`.

**HTTP mode** (default for `url:`) downloads a zip snapshot (for git hosts,
the host's archive endpoint) with no cloning and no history. Updating simply
re-downloads the latest snapshot. Use it when you don't need history, or when
`git` isn't available.

**Local mode** copies a directory snapshot; used for `local:` sources.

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

## Development

The codebase is a single dependency-free C# console project. Layout:

| File | Responsibility |
| --- | --- |
| `Program.cs` | Entry point, help/version, top-level error handling |
| `Cli.cs` | Argument parsing and JSON output plumbing |
| `Commands.cs` | Subcommand implementations |
| `Sources.cs` | Package source parsing and per-provider URLs |
| `Installers.cs` | Git / HTTP / local installation |
| `Store.cs` | Skill enumeration and project-over-global resolution |
| `Paths.cs` | Directory layout and manifest IO |
| `Models.cs` | Manifest data types |
| `Git.cs` | `git` subprocess wrapper |
| `SelfInstall.cs` | Self-installation and PATH management |

To verify a build end-to-end (install/list/tags/get-skills/read/update/
rollback, git + HTTP + local modes, self-install), point `SAVO_HOME` at a
scratch directory and drive the built executable against the `examples/`
skills. No network is required except for live host tests.
