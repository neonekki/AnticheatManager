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

        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);

        if (timeout is { } limit)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(limit);
            try
            {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
                return new ProcessResult(-1, await SafeReadAsync(stdout), (await SafeReadAsync(stderr) + " [timed out]").Trim());
            }
        }
        else
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }

        return new ProcessResult(process.ExitCode, await SafeReadAsync(stdout), await SafeReadAsync(stderr));
    }

    private static async Task<string> SafeReadAsync(Task<string> read)
    {
        try { return await read.ConfigureAwait(false); }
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
