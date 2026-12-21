using System.Diagnostics;
using System.Text;

namespace AnticheatManager.Services;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Success => ExitCode == 0;

    public string Output => string.IsNullOrWhiteSpace(StdErr) ? StdOut : StdErr;
}

public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        string arguments,
        TimeSpan? timeout = null,
        CancellationToken ct = default,
        string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start {fileName}.");
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout is { } limit)
        {
            cts.CancelAfter(limit);
        }

        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }

            // Kill returns before the process is gone, and one stuck in a driver call may never
            // exit: wait so the caller does not start a second instance, but not forever.
            using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await process.WaitForExitAsync(grace.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { /* still stuck */ }

            ct.ThrowIfCancellationRequested();
            var output = await SafeReadAsync(stdout, grace.Token).ConfigureAwait(false);
            var error = await SafeReadAsync(stderr, grace.Token).ConfigureAwait(false);
            return new ProcessResult(-1, output, (error + " [timed out]").Trim());
        }

        return new ProcessResult(
            process.ExitCode,
            await SafeReadAsync(stdout, ct).ConfigureAwait(false),
            await SafeReadAsync(stderr, ct).ConfigureAwait(false));
    }

    private static async Task<string> SafeReadAsync(Task<string> read, CancellationToken ct)
    {
        try { return await read.WaitAsync(ct).ConfigureAwait(false); }
        catch { return string.Empty; }
    }

    public static string Trim(string text, int max = 400)
    {
        var value = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return value.Length <= max ? value : value[..max] + "…";
    }

    public static Encoding OemEncoding
    {
        get
        {
            try { return Encoding.GetEncoding(0); }
            catch { return Encoding.UTF8; }
        }
    }
}
