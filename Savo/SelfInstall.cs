namespace Savo;

/// <summary>
/// Self-installation: copies the running executable (and any supporting files
/// alongside it) into a user-writable directory and adds that directory to the
/// user's PATH. Idempotent and safe to repeat; never requires administrator rights.
/// </summary>
public static class SelfInstall
{
    public static string ExeFileName => OperatingSystem.IsWindows() ? "savo.exe" : "savo";

    public static string DefaultDir => SavoPaths.BinDir;

    /// <summary>True when a <c>savo</c> executable is found on PATH.</summary>
    public static bool IsInstalled()
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator))
        {
            var trimmed = dir.Trim().Trim('"');
            if (trimmed.Length == 0)
                continue;
            try
            {
                if (File.Exists(Path.Combine(trimmed, ExeFileName)))
                    return true;
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }
        return false;
    }

    private static string ExeNameBesideSelf()
    {
        var candidate = ExeFileName;
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, candidate)))
            return candidate;
        var processPath = Environment.ProcessPath;
        return processPath is not null ? Path.GetFileName(processPath) : candidate;
    }

    /// <summary>
    /// Called on every run (except help/version/self-install). When Savo is not on
    /// PATH and the console is interactive, offers to install. When non-interactive
    /// (e.g. an LLM or script is driving), prints a one-line hint to stderr only.
    /// </summary>
    public static void EnsureInstalledOrHint(bool json)
    {
        if (json)
            return;
        if (Environment.GetEnvironmentVariable("SAVO_SKIP_SELF_INSTALL") == "1")
            return;
        if (IsInstalled())
            return;

        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            if (!File.Exists(SavoPaths.DeclinedMarkerPath))
            {
                Console.Error.WriteLine(
                    "savo: not installed on PATH yet — run 'savo self-install' to install.");
            }
            return;
        }

        Console.WriteLine("Savo does not appear to be installed on your PATH yet.");
        Console.Write(
            $"Install Savo to {DefaultDir}? Press Enter to use this location, " +
            "type a different path, or 'n' to skip: ");
        var input = Console.ReadLine()?.Trim();

        if (string.Equals(input, "n", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(SavoPaths.Home);
                File.WriteAllText(
                    SavoPaths.DeclinedMarkerPath,
                    DateTimeOffset.UtcNow.ToString("o"));
            }
            catch
            {
                // Remembering the decline is best-effort.
            }
            Console.WriteLine("Skipped. You can install later with 'savo self-install'.");
            return;
        }

        var dest = string.IsNullOrWhiteSpace(input) ? DefaultDir : ExpandHome(input);
        try
        {
            var exe = InstallTo(dest);
            Console.WriteLine($"Savo installed to {exe}.");
            Console.WriteLine("Please restart your terminal so the updated PATH takes effect.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: self-install failed: {ex.Message}");
        }
    }

    /// <summary>Copies Savo into <paramref name="destDir"/>, adds it to PATH and verifies the result.</summary>
    public static string InstallTo(string destDir)
    {
        var destFull = Path.GetFullPath(ExpandHome(destDir));
        Directory.CreateDirectory(destFull);

        var sourceDir = AppContext.BaseDirectory;
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var target = Path.Combine(destFull, Path.GetFileName(file));
            if (SamePath(file, target))
                continue;
            File.Copy(file, target, overwrite: true);
        }

        var exePath = Path.Combine(destFull, ExeNameBesideSelf());
        if (!File.Exists(exePath))
            throw new SavoException(
                $"Installation verification failed: '{exePath}' was not created. " +
                "Try publishing Savo as a single self-contained executable first " +
                "(see README), or choose a different install directory.");

        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(
                    exePath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            catch
            {
                // Best effort; the file may already be executable.
            }
        }

        AddToPath(destFull);
        return exePath;
    }

    /// <summary>Adds <paramref name="dir"/> to the user's PATH if not already present.</summary>
    public static void AddToPath(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            var current = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
            var entries = current.Split(';', StringSplitOptions.RemoveEmptyEntries);
            var alreadyThere = entries.Any(e =>
                string.Equals(NormalizeDir(e), NormalizeDir(dir), StringComparison.OrdinalIgnoreCase));
            if (!alreadyThere)
            {
                var updated = current.Length == 0 ? dir : current.TrimEnd(';') + ";" + dir;
                Environment.SetEnvironmentVariable("Path", updated, EnvironmentVariableTarget.User);
            }
            return;
        }

        // Linux / macOS: append a guarded export line to the user's shell rc files.
        const string marker = "# Added by Savo";
        var line = $"{marker}\nexport PATH=\"{dir}:$PATH\"";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var touched = false;
        foreach (var rcName in new[] { ".bashrc", ".zshrc", ".profile" })
        {
            var rcPath = Path.Combine(home, rcName);
            if (!File.Exists(rcPath))
                continue;
            var content = File.ReadAllText(rcPath);
            if (content.Contains(marker, StringComparison.Ordinal) || content.Contains(dir, StringComparison.Ordinal))
                continue;
            File.AppendAllText(rcPath, "\n" + line + "\n");
            touched = true;
        }
        if (!touched)
        {
            // No rc file existed yet (or all already mention Savo): make sure a
            // login shell profile carries the entry.
            var profilePath = Path.Combine(home, ".profile");
            var existing = File.Exists(profilePath) ? File.ReadAllText(profilePath) : "";
            if (!existing.Contains(marker, StringComparison.Ordinal))
                File.AppendAllText(profilePath, (existing.Length == 0 ? "" : "\n") + line + "\n");
        }
    }

    public static string ExpandHome(string path)
    {
        if (path == "~")
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                path[2..]);
        }
        return path;
    }

    private static string NormalizeDir(string dir) =>
        dir.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, ';');

    private static bool SamePath(string a, string b)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), comparison);
    }
}
