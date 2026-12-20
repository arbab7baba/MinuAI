using System.Diagnostics;

namespace MinuAI.Agent;

/// <summary>
/// Runs one command through cmd.exe inside a fixed working directory with a
/// hard timeout. Shared by the agent's shell tool and the terminal panel.
/// </summary>
public static class ShellRunner
{
    private const int MaxOutputChars = 20_000;

    public static async Task<(bool Ok, string Text)> RunAsync(
        string root, string command, CancellationToken ct, int timeoutSeconds = 60,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        if (command.Length == 0) return (false, "empty_command");
        if (command.Length > 2000) return (false, "command_too_long");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 600)));

        var start = new ProcessStartInfo("cmd.exe", "/d /c " + command)
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (environment is not null)
            foreach (var (key, value) in environment)
                start.Environment[key] = value;

        using var process = Process.Start(start);
        if (process is null) return (false, "shell_failed");

        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return (false, "shell_timeout");
        }

        var output = (await stdout) + (await stderr);
        if (output.Length > MaxOutputChars) output = output[..MaxOutputChars] + "\n…(truncated)";
        return (process.ExitCode == 0, $"exit={process.ExitCode}\n{output}".TrimEnd());
    }
}
