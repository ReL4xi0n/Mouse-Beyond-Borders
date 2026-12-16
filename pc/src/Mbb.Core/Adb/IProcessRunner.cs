using System.Diagnostics;
using System.Text;

namespace Mbb.Core.Adb;

public interface IProcessRunner
{
    /// <summary>Runs to completion and returns the exit code and combined stdout + stderr.</summary>
    Task<(int Exit, string Out)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct = default);

    /// <summary>Starts a long-running process and returns it without waiting.</summary>
    Process Start(string exe, IReadOnlyList<string> args);
}

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<(int Exit, string Out)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct = default)
    {
        using var process = Process.Start(Info(exe, args, redirect: true))
            ?? throw new InvalidOperationException($"Could not start {exe}");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // A timed-out adb call (e.g. the phone vanished mid-command) must not linger.
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            throw;
        }
        return (process.ExitCode, await stdout + await stderr);
    }

    public Process Start(string exe, IReadOnlyList<string> args) =>
        Process.Start(Info(exe, args, redirect: true)) ?? throw new InvalidOperationException($"Could not start {exe}");

    private static ProcessStartInfo Info(string exe, IReadOnlyList<string> args, bool redirect)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
            // adb writes UTF-8 (Windows' own error texts too), not the console's code page.
            StandardOutputEncoding = redirect ? Encoding.UTF8 : null,
            StandardErrorEncoding = redirect ? Encoding.UTF8 : null,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        return info;
    }
}
