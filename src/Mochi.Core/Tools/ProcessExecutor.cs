using System.Diagnostics;
using System.Text;

namespace Mochi.Core.Tools;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut, bool Canceled = false);

public static class ProcessExecutor
{
    private const int MaxOutputChars = 256_000;
    private static readonly TimeSpan PostKillWaitTimeout = TimeSpan.FromSeconds(3);

    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        IDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                info.Environment[key] = value;
            }
        }

        using var process = new Process { StartInfo = info };
        if (!process.Start())
        {
            throw new InvalidOperationException("无法启动进程：" + fileName);
        }

        var stdoutTask = ReadLimitedAsync(process.StandardOutput, MaxOutputChars);
        var stderrTask = ReadLimitedAsync(process.StandardError, MaxOutputChars);
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutSource.Token, cancellationToken);
        var timedOut = false;
        var canceled = false;

        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = cancellationToken.IsCancellationRequested;
            timedOut = !canceled;
            TryKillTree(process);
            try
            {
                using var exitWait = new CancellationTokenSource(PostKillWaitTimeout);
                await process.WaitForExitAsync(exitWait.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        var stdout = await SafeReadAsync(stdoutTask).ConfigureAwait(false);
        var stderr = await SafeReadAsync(stderrTask).ConfigureAwait(false);
        var exitCode = timedOut || canceled ? -1 : process.ExitCode;
        return new ProcessResult(exitCode, stdout, stderr, timedOut, canceled);
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static async Task<string> ReadLimitedAsync(StreamReader reader, int maxChars)
    {
        var builder = new StringBuilder();
        var buffer = new char[4096];
        var truncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (builder.Length < maxChars)
            {
                var remaining = maxChars - builder.Length;
                builder.Append(buffer, 0, Math.Min(read, remaining));
                if (read > remaining)
                {
                    truncated = true;
                }
            }
            else
            {
                truncated = true;
            }
        }

        if (truncated)
        {
            builder.Append("\n…（输出过大，已截断）");
        }

        return builder.ToString();
    }

    private static async Task<string> SafeReadAsync(Task<string> task)
    {
        try
        {
            using var delayCts = new CancellationTokenSource();
            var delay = Task.Delay(PostKillWaitTimeout, delayCts.Token);
            var completed = await Task.WhenAny(task, delay).ConfigureAwait(false);
            if (completed == task)
            {
                delayCts.Cancel();
                return await task.ConfigureAwait(false);
            }

            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return "";
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            return "";
        }
    }
}
