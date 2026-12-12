using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Savo;

/// <summary>Result of a successful install: identity of the installed skill plus where it landed.</summary>
public sealed class InstallOutcome
{
    public required string Name { get; init; }
    public string? Version { get; init; }
    public string? Revision { get; init; }
    public string? Branch { get; init; }
    public string? SubPath { get; init; }
    public required string Mode { get; init; }
    public required string DestDir { get; init; }
}

/// <summary>
/// The three installation mechanisms. Each stages the package in a temporary
/// directory, locates the skill root (the directory containing <c>skill.json</c>),
/// then copies it into <c>skillsDir/&lt;name&gt;</c>. Nothing is executed from the
/// package during installation.
/// </summary>
public static class Installer
{
    public static string ResolveMode(PackageSource source, string? requested)
    {
        var mode = (requested ??
            (source.Provider == "url" ? "http"
            : source.Provider == "local" ? "local"
            : "git")).ToLowerInvariant();

        if (mode is not ("git" or "http" or "local"))
            throw new SavoException($"Unknown install mode '{requested}'. Expected git or http.");

        if (mode == "local" && source.Provider != "local")
            throw new SavoException("local mode is only available for local: sources.");

        // HTTP mode has no meaning for a directory on this machine: a plain
        // snapshot copy is exactly what local mode does.
        if (mode == "http" && source.Provider == "local")
            return "local";

        return mode;
    }

    public static InstallOutcome Install(
        PackageSource source, string mode, string? branch, string? revision, string skillsDir)
    {
        Directory.CreateDirectory(skillsDir);
        return mode switch
        {
            "git" => InstallGit(source, branch, revision, skillsDir),
            "http" => InstallHttp(source, branch, revision, skillsDir),
            "local" => InstallLocal(source, skillsDir),
            _ => throw new SavoException($"Unknown install mode '{mode}'."),
        };
    }

    // ------------------------------------------------------------------ git

    private static InstallOutcome InstallGit(PackageSource source, string? branch, string? revision, string skillsDir)
    {
        var tmp = MakeTempDir();
        try
        {
            var repoDir = Path.Combine(tmp, "repo");
            var args = new List<string> { "clone", "--quiet" };
            if (!string.IsNullOrWhiteSpace(branch))
            {
                args.Add("--branch");
                args.Add(branch);
            }
            args.Add(source.GitCloneUrl());
            args.Add(repoDir);
            Git.Run(null, args.ToArray());

            if (!string.IsNullOrWhiteSpace(revision))
                Git.Run(repoDir, "checkout", "--quiet", revision);

            var resolvedRevision = Git.TryRevParseHead(repoDir);
            var resolvedBranch = branch ?? Git.CurrentBranch(repoDir);

            var skillRoot = LocateSkillRoot(repoDir)
                ?? throw new SavoException(
                    $"Package '{source.Raw}' does not contain a skill.json manifest at its root or in a subdirectory.");

            var (name, version) = ReadIdentity(skillRoot, source);
            var destDir = Path.Combine(skillsDir, name);
            DeleteIfExists(destDir);

            string? subPath = null;
            if (!SamePath(skillRoot, repoDir))
                subPath = Path.GetRelativePath(repoDir, skillRoot).Replace('\\', '/');

            // Copy (rather than move) so cross-volume installs work; .git is kept
            // so the skill can be updated and rolled back in place.
            CopyDirectory(skillRoot, destDir, excludeGit: false);

            return new InstallOutcome
            {
                Name = name,
                Version = version,
                Revision = resolvedRevision,
                Branch = resolvedBranch,
                SubPath = subPath,
                Mode = "git",
                DestDir = destDir,
            };
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    // ----------------------------------------------------------------- http

    private static InstallOutcome InstallHttp(PackageSource source, string? branch, string? revision, string skillsDir)
    {
        var tmp = MakeTempDir();
        try
        {
            var refName = !string.IsNullOrWhiteSpace(revision) ? revision
                        : !string.IsNullOrWhiteSpace(branch) ? branch
                        : "main";
            var url = source.Provider == "url" ? source.Url! : source.HttpZipUrl(refName);

            var zipPath = Path.Combine(tmp, "package.zip");
            Download(url, zipPath);

            var extractDir = Path.Combine(tmp, "extract");
            ExtractZip(zipPath, extractDir);

            var skillRoot = LocateSkillRoot(extractDir)
                ?? throw new SavoException(
                    $"'{source.Raw}' did not contain a skill (no skill.json found in the archive). " +
                    "For url: sources the URL must point to a .zip archive of a skill directory.");

            var (name, version) = ReadIdentity(skillRoot, source);
            var destDir = Path.Combine(skillsDir, name);
            DeleteIfExists(destDir);
            CopyDirectory(skillRoot, destDir, excludeGit: true);

            return new InstallOutcome
            {
                Name = name,
                Version = version,
                Revision = revision,
                Branch = revision is not null ? branch
                       : source.Provider == "url" ? branch
                       : refName,
                Mode = "http",
                DestDir = destDir,
            };
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    private static void Download(string url, string destPath)
    {
        // file:// URLs are supported so local archives can be installed (and tested) offline.
        if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            string localPath;
            try
            {
                localPath = new Uri(url).LocalPath;
            }
            catch (UriFormatException ex)
            {
                throw new SavoException($"Invalid file URL '{url}': {ex.Message}");
            }
            if (!File.Exists(localPath))
                throw new SavoException($"Local archive not found: '{localPath}'.");
            File.Copy(localPath, destPath, overwrite: true);
            return;
        }

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(300) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Savo/1.0");
            using var response = client.GetAsync(url).GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();
            using var file = File.Create(destPath);
            response.Content.CopyToAsync(file).GetAwaiter().GetResult();
        }
        catch (SavoException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SavoException($"Failed to download '{url}': {ex.Message}");
        }
    }

    private static void ExtractZip(string zipPath, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var destRoot = Path.GetFullPath(destDir);
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.Length == 0)
                    continue;
                var target = Path.GetFullPath(Path.Combine(destRoot, entry.FullName));
                // Zip-slip guard: never write outside the staging directory.
                if (!target.StartsWith(destRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !SamePath(target, destRoot))
                {
                    throw new SavoException($"Archive entry '{entry.FullName}' points outside the package directory; refusing to extract.");
                }

                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        }
        catch (InvalidDataException ex)
        {
            throw new SavoException(
                $"'{zipPath}' is not a readable zip archive ({ex.Message}). " +
                "For url: sources the URL must point to a .zip file.");
        }
    }

    // ---------------------------------------------------------------- local

    private static InstallOutcome InstallLocal(PackageSource source, string skillsDir)
    {
        var fullPath = Path.GetFullPath(source.LocalPath!);
        if (!Directory.Exists(fullPath))
            throw new SavoException($"Local source not found: '{source.LocalPath}'.");

        var skillRoot = LocateSkillRoot(fullPath)
            ?? throw new SavoException(
                $"Local source '{source.Raw}' does not contain a skill.json manifest at its root or in a subdirectory.");

        var (name, version) = ReadIdentity(skillRoot, source);
        var destDir = Path.Combine(skillsDir, name);
        DeleteIfExists(destDir);
        CopyDirectory(skillRoot, destDir, excludeGit: true);

        return new InstallOutcome
        {
            Name = name,
            Version = version,
            Revision = null,
            Branch = null,
            Mode = "local",
            DestDir = destDir,
        };
    }

    // -------------------------------------------------------------- helpers

    /// <summary>
    /// Finds the skill root: the shallowest directory (depth 0, then 1, then 2)
    /// containing a <c>skill.json</c>, skipping <c>.git</c> directories.
    /// </summary>
    public static string? LocateSkillRoot(string root)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (File.Exists(Path.Combine(dir, "skill.json")))
                return dir;
            if (depth >= 2 || !Directory.Exists(dir))
                continue;
            foreach (var sub in Directory.EnumerateDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(Path.GetFileName(sub), ".git", StringComparison.OrdinalIgnoreCase))
                    continue;
                queue.Enqueue((sub, depth + 1));
            }
        }
        return null;
    }

    private static (string Name, string? Version) ReadIdentity(string skillRoot, PackageSource source)
    {
        var manifestPath = Path.Combine(skillRoot, "skill.json");
        SkillManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<SkillManifest>(
                           File.ReadAllText(manifestPath), JsonIO.ReadOptions)
                       ?? new SkillManifest();
        }
        catch (JsonException ex)
        {
            throw new SavoException($"skill.json in '{source.Raw}' is not valid JSON: {ex.Message}");
        }

        var rawName = !string.IsNullOrWhiteSpace(manifest.Name) ? manifest.Name! : source.DefaultNameHint;
        return (SanitizeName(rawName), manifest.Version);
    }

    public static string SanitizeName(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Trim())
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '-');
        }
        var cleaned = sb.ToString().Trim('.', '-');
        return cleaned.Length == 0 || cleaned is "." or ".." ? "skill" : cleaned;
    }

    public static void CopyDirectory(string srcDir, string destDir, bool excludeGit)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(srcDir))
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        foreach (var sub in Directory.EnumerateDirectories(srcDir))
        {
            if (excludeGit && string.Equals(Path.GetFileName(sub), ".git", StringComparison.OrdinalIgnoreCase))
                continue;
            CopyDirectory(sub, Path.Combine(destDir, Path.GetFileName(sub)), excludeGit);
        }
    }

    public static void DeleteIfExists(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
        else if (File.Exists(path))
            File.Delete(path);
    }

    private static string MakeTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "savo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDelete(string path)
    {
        try { DeleteIfExists(path); }
        catch { /* staging cleanup is best-effort */ }
    }

    private static bool SamePath(string a, string b)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            comparison);
    }
}
