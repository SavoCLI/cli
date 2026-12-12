using System.Diagnostics;

namespace Savo;

/// <summary>Thin wrapper around the <c>git</c> executable.</summary>
public static class Git
{
    public static string Run(string? workingDir, params string[] args)
    {
        var (ok, stdout, stderr) = RunCapture(workingDir, args);
        if (!ok)
        {
            var detail = Trim(stderr.Length > 0 ? stderr : stdout);
            var cmd = "git " + string.Join(" ", args);
            throw new SavoException(detail.Length > 0 ? $"{cmd} failed: {detail}" : $"{cmd} failed.");
        }
        return stdout.Trim();
    }

    public static (bool Ok, string Stdout, string Stderr) RunCapture(string? workingDir, params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (!string.IsNullOrEmpty(workingDir))
            psi.WorkingDirectory = workingDir;
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new SavoException(
                $"Could not run 'git' ({ex.Message}). Git mode requires git on your PATH; " +
                "use --mode http for a snapshot install instead.");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.StandardInput.Close();
        process.WaitForExit();
        return (process.ExitCode == 0, stdoutTask.Result, stderrTask.Result);
    }

    public static string? TryRevParseHead(string dir)
    {
        var (ok, stdout, _) = RunCapture(dir, "rev-parse", "HEAD");
        var value = stdout.Trim();
        return ok && value.Length > 0 ? value : null;
    }

    /// <returns>The current branch name, or null when HEAD is detached.</returns>
    public static string? CurrentBranch(string dir)
    {
        var (ok, stdout, _) = RunCapture(dir, "rev-parse", "--abbrev-ref", "HEAD");
        var value = stdout.Trim();
        return ok && value.Length > 0 && value != "HEAD" ? value : null;
    }

    public static void Checkout(string dir, string revision) =>
        Run(dir, "checkout", "--quiet", revision);

    public static void Fetch(string dir) => Run(dir, "fetch", "--quiet", "origin");

    public static void Pull(string dir, string? branch)
    {
        if (!string.IsNullOrWhiteSpace(branch))
            Run(dir, "pull", "--ff-only", "--quiet", "origin", branch);
        else
            Run(dir, "pull", "--ff-only", "--quiet");
    }

    private static string Trim(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 500 ? trimmed : trimmed[..500];
    }
}
