using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;

namespace Mochi.Core.Tools;

public sealed class ShellToolSet(AgentBuildContext context)
{
    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return AIFunctionFactory.Create(typeof(ShellToolSet).GetMethod(nameof(RunShell))!, this, "run_shell", "在工作区根目录用 PowerShell 执行命令（默认需要审批；超时会终止整个进程树）");
    }

    public async Task<string> RunShell([Description("要执行的 PowerShell 命令")] string command, [Description("超时秒数，1-600")] int timeoutSeconds = 120, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return "错误：命令不能为空。";
        }

        var root = context.PathPolicy.WorkingRoot;
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception exception)
        {
            return "错误：无法创建工作区目录：" + exception.Message;
        }

        timeoutSeconds = Math.Clamp(timeoutSeconds, 1, 600);
        var script = "$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8; " + command;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        try
        {
            var result = await ProcessRunner.RunAsync(
                "powershell.exe",
                ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded],
                root,
                TimeSpan.FromSeconds(timeoutSeconds),
                cancellationToken);
            return ToolText.DescribeProcess(result, 12000, $"命令超时（{timeoutSeconds} 秒）或已取消，进程树已终止。");
        }
        catch (Exception exception)
        {
            return "错误：无法执行命令：" + exception.Message;
        }
    }
}