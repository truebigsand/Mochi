using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tools;

public sealed class ShellTools(AgentBuildContext context)
{
    private const int MaxEncodedLength = 28_000;
    private static readonly string PowerShellPath = ResolvePowerShellPath();

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return AIFunctionFactory.Create(
            typeof(ShellTools).GetMethod(nameof(RunShell))!,
            this,
            "run_shell",
            "在工作区根目录执行 PowerShell 命令（默认需要审批，超时会终止整个进程树）");
    }

    public async Task<string> RunShell(
        [Description("要执行的 PowerShell 命令")] string command,
        [Description("超时秒数，1-600")] int timeoutSeconds = 120,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return "错误：命令不能为空。";
        }

        var root = context.PathGuard.WorkingRoot;
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception ex)
        {
            return "错误：无法创建工作区目录：" + ex.Message;
        }

        timeoutSeconds = Math.Clamp(timeoutSeconds, 1, 600);
        var script = "$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8; " + command;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        if (encoded.Length > MaxEncodedLength)
        {
            return "错误：命令过长，请拆分执行或写入脚本文件后运行。";
        }

        try
        {
            var result = await ProcessExecutor.RunAsync(
                PowerShellPath,
                ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded],
                root,
                TimeSpan.FromSeconds(timeoutSeconds),
                cancellationToken);
            if (result.Canceled)
            {
                return ToolText.DescribeProcess(result, 12_000, "命令已取消，进程树已终止。");
            }

            return ToolText.DescribeProcess(result, 12_000, $"命令超时（{timeoutSeconds} 秒），进程树已终止。");
        }
        catch (Exception ex)
        {
            return "错误：无法执行命令：" + ex.Message;
        }
    }

    private static string ResolvePowerShellPath()
    {
        var candidate = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        return File.Exists(candidate) ? candidate : "powershell.exe";
    }
}
