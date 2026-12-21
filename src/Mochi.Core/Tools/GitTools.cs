using System.ComponentModel;
using Microsoft.Extensions.AI;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tools;

public sealed class GitTools(AgentBuildContext context)
{
    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return Create(nameof(GitStatus), "git_status", "查看 Git 状态");
        yield return Create(nameof(GitDiff), "git_diff", "查看 Git 差异");
        yield return Create(nameof(GitLog), "git_log", "查看 Git 提交记录");
        yield return Create(nameof(GitAdd), "git_add", "暂存文件（需要审批）");
        yield return Create(nameof(GitCommit), "git_commit", "提交改动（需要审批）");
        yield return Create(nameof(GitCheckout), "git_checkout", "切换分支（需要审批）");
        yield return Create(nameof(GitBranchCreate), "git_branch_create", "创建并切换到新分支（需要审批）");
    }

    private AIFunction Create(string methodName, string toolName, string description)
        => AIFunctionFactory.Create(typeof(GitTools).GetMethod(methodName)!, this, toolName, description);

    public Task<string> GitStatus(CancellationToken cancellationToken = default)
        => RunGitAsync(["status", "--porcelain=v1", "-b"], readOnly: true, cancellationToken);

    public Task<string> GitDiff([Description("只查看指定路径的差异，可留空")] string path = "", [Description("是否查看已暂存改动")] bool cached = false, CancellationToken cancellationToken = default)
    {
        var args = new List<string> { "diff" };
        if (cached)
        {
            args.Add("--cached");
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            args.Add("--");
            args.Add(path);
        }

        return RunGitAsync(args, readOnly: true, cancellationToken);
    }

    public Task<string> GitLog([Description("最多返回条数，1-100")] int limit = 10, CancellationToken cancellationToken = default)
        => RunGitAsync(["log", $"-n{Math.Clamp(limit, 1, 100)}", "--oneline", "--decorate"], readOnly: true, cancellationToken);

    public Task<string> GitAdd([Description("要暂存的路径，默认当前目录")] string path = ".", CancellationToken cancellationToken = default)
        => string.IsNullOrWhiteSpace(path)
            ? Task.FromResult("错误：路径不能为空。")
            : RunGitAsync(["add", "--", path], readOnly: false, cancellationToken);

    public Task<string> GitCommit([Description("提交信息")] string message, CancellationToken cancellationToken = default)
        => string.IsNullOrWhiteSpace(message)
            ? Task.FromResult("错误：提交信息不能为空。")
            : RunGitAsync(["commit", "-m", message], readOnly: false, cancellationToken);

    public Task<string> GitCheckout([Description("目标分支名")] string branch, CancellationToken cancellationToken = default)
    {
        var error = ValidateBranch(branch);
        return error is not null ? Task.FromResult(error) : RunGitAsync(["checkout", branch.Trim()], readOnly: false, cancellationToken);
    }

    public Task<string> GitBranchCreate([Description("新分支名")] string name, CancellationToken cancellationToken = default)
    {
        var error = ValidateBranch(name);
        return error is not null ? Task.FromResult(error) : RunGitAsync(["checkout", "-b", name.Trim()], readOnly: false, cancellationToken);
    }

    internal static string? ValidateBranch(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "错误：分支名不能为空。";
        }

        var trimmed = name.Trim();
        if (trimmed is "@" or "/"
            || trimmed.StartsWith('-')
            || trimmed.StartsWith('/')
            || trimmed.EndsWith('/')
            || trimmed.EndsWith('.')
            || trimmed.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains("@{", StringComparison.Ordinal)
            || trimmed.Contains("//", StringComparison.Ordinal)
            || trimmed.Any(ch => char.IsControl(ch) || ch is ' ' or '~' or '^' or ':' or '?' or '*' or '[' or '\\'))
        {
            return "错误：分支名无效。";
        }

        return null;
    }

    private async Task<string> RunGitAsync(IEnumerable<string> arguments, bool readOnly, CancellationToken cancellationToken)
    {
        var root = context.PathGuard.WorkingRoot;
        if (!Directory.Exists(root))
        {
            return "错误：工作区目录不存在：" + root;
        }

        var all = new List<string> { "--no-pager", "-c", "core.quotepath=false", "-c", "core.fsmonitor=false" };
        if (readOnly)
        {
            all.Add("-c");
            all.Add("core.pager=cat");
        }

        all.AddRange(arguments);
        try
        {
            var result = await ProcessExecutor.RunAsync(
                "git",
                all,
                root,
                TimeSpan.FromSeconds(60),
                cancellationToken,
                new Dictionary<string, string> { ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_PAGER"] = "cat" });
            return ToolText.DescribeProcess(result, 12_000, result.Canceled ? "Git 命令已取消，进程树已终止。" : "Git 命令超时，进程树已终止。");
        }
        catch (Exception ex)
        {
            return "错误：无法运行 git：" + ex.Message;
        }
    }
}
