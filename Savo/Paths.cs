using System.Text.Json;

namespace Savo;

/// <summary>Filesystem locations used by Savo.</summary>
public static class SavoPaths
{
    /// <summary>
    /// Savo's home directory: <c>$SAVO_HOME</c> when set, otherwise <c>~/.savo</c>.
    /// Holds global skills, the global manifest and (after self-install) the executable.
    /// </summary>
    public static string Home
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("SAVO_HOME");
            if (!string.IsNullOrWhiteSpace(env))
                return Path.GetFullPath(env);
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".savo");
        }
    }

    public static string BinDir => Path.Combine(Home, "bin");

    public static string GlobalSkillsDir => Path.Combine(Home, "skills");

    public static string GlobalManifestPath => Path.Combine(Home, "global.json");

    public static string DeclinedMarkerPath => Path.Combine(Home, ".declined-self-install");

    public static string ProjectSkillsDir(string projectRoot) =>
        Path.Combine(projectRoot, ".savo", "skills");

    public static string ProjectManifestPath(string projectRoot) =>
        Path.Combine(projectRoot, "savo.json");

    /// <summary>
    /// Walks up from <paramref name="startDir"/> looking for a <c>savo.json</c>.
    /// Returns the directory containing it, or null when the start directory is
    /// not inside a Savo project.
    /// </summary>
    public static string? FindProjectRoot(string startDir)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(startDir));
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "savo.json")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    public static void EnsureDir(string path) => Directory.CreateDirectory(path);
}

/// <summary>Loading and atomic saving of the project and global manifests.</summary>
public static class ManifestStore
{
    public static ProjectManifest LoadProject(string projectRoot)
    {
        var path = SavoPaths.ProjectManifestPath(projectRoot);
        if (!File.Exists(path))
            return new ProjectManifest { Name = new DirectoryInfo(projectRoot).Name };

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ProjectManifest>(json, JsonIO.ReadOptions)
                   ?? new ProjectManifest { Name = new DirectoryInfo(projectRoot).Name };
        }
        catch (JsonException ex)
        {
            throw new SavoException($"'{path}' is not valid JSON: {ex.Message}");
        }
    }

    public static void SaveProject(string projectRoot, ProjectManifest manifest)
    {
        var path = SavoPaths.ProjectManifestPath(projectRoot);
        WriteAtomic(path, JsonSerializer.Serialize(manifest, JsonIO.WriteOptions));
    }

    public static GlobalManifest LoadGlobal()
    {
        var path = SavoPaths.GlobalManifestPath;
        if (!File.Exists(path))
            return new GlobalManifest();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<GlobalManifest>(json, JsonIO.ReadOptions)
                   ?? new GlobalManifest();
        }
        catch (JsonException ex)
        {
            throw new SavoException($"'{path}' is not valid JSON: {ex.Message}");
        }
    }

    public static void SaveGlobal(GlobalManifest manifest)
    {
        WriteAtomic(
            SavoPaths.GlobalManifestPath,
            JsonSerializer.Serialize(manifest, JsonIO.WriteOptions));
    }

    private static void WriteAtomic(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
