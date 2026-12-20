using System.ComponentModel;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Security;

namespace Mochi.Core.Tools;

public sealed class GitToolSet(AgentBuildContext context)
{
    private readonly PathPolicy _policy = context.PathPolicy;

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return Create(nameof(GitStatus), "git_status", "查看工作区 Git 状态（只读）");
        yield return Create(nameof(GitDiff), "git_diff", "查看 Git 差异（只读）");
        yield return Create(nameof(GitLog), "git_log", "查看最近的提交记录（只读）");
        yield return Create(nameof(GitAdd), "git_add", "暂存文件（需要审批）");
        yield return Create(nameof(GitCommit), "git_commit", "提交已暂存的改动（需要审批）");
        yield return Create(nameof(GitCheckout), "git_checkout", "切换分支（需要审批）");
        yield return Create(nameof(GitBranchCreate), "git_branch_create", "创建并切换到新分支（需要审批）");
    }

    private AIFunction Create(string methodName, string toolName, string description)
        => AIFunctionFactory.Create(typeof(GitToolSet).GetMethod(methodName)!, this, toolName, description);

    public Task<string> GitStatus(CancellationToken cancellationToken = default)
        => RunGitAsync(["status", "--porcelain=v1", "-b"], readOnly: true, cancellationToken);

    public Task<string> GitDiff([Description("只查看指定路径的差异，可留空")] string path = "", [Description("是否查看已暂存的改动")] bool cached = false, CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "diff" };
        if (cached)
        {
            arguments.Add("--cached");
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            arguments.Add("--");
            arguments.Add(path);
        }

        return RunGitAsync(arguments, readOnly: true, cancellationToken);
    }

    public Task<string> GitLog([Description("最多返回条数，1-100")] int limit = 10, CancellationToken cancellationToken = default)
        => RunGitAsync(["log", $"-n{Math.Clamp(limit, 1, 100)}", "--oneline", "--decorate"], readOnly: true, cancellationToken);

    public Task<string> GitAdd([Description("要暂存的路径，默认当前目录")] string path = ".", CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult("错误：路径不能为空。");
        }

        return RunGitAsync(["add", "--", path], readOnly: false, cancellationToken);
    }

    public Task<string> GitCommit([Description("提交信息")] string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return Task.FromResult("错误：提交信息不能为空。");
        }

        return RunGitAsync(["commit", "-m", message], readOnly: false, cancellationToken);
    }

    public Task<string> GitCheckout([Description("要切换到的分支名")] string branch, CancellationToken cancellationToken = default)
    {
        var error = ValidateBranch(branch);
        if (error is not null)
        {
            return Task.FromResult(error);
        }

        return RunGitAsync(["checkout", branch], readOnly: false, cancellationToken);
    }

    public Task<string> GitBranchCreate([Description("新分支名")] string name, CancellationToken cancellationToken = default)
    {
        var error = ValidateBranch(name);
        if (error is not null)
        {
            return Task.FromResult(error);
        }

        return RunGitAsync(["checkout", "-b", name], readOnly: false, cancellationToken);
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
        var root = _policy.WorkingRoot;
        if (!Directory.Exists(root))
        {
            return "错误：工作区目录不存在：" + root;
        }

        var allArguments = new List<string> { "--no-pager", "-c", "core.quotepath=false", "-c", "core.fsmonitor=false" };
        if (readOnly)
        {
            allArguments.Add("-c");
            allArguments.Add("core.pager=cat");
        }

        allArguments.AddRange(arguments);
        try
        {
            var result = await ProcessRunner.RunAsync(
                "git",
                allArguments,
                root,
                TimeSpan.FromSeconds(60),
                cancellationToken,
                new Dictionary<string, string> { ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_PAGER"] = "cat" });
            return ToolText.DescribeProcess(result, 12000, result.Canceled ? "Git 命令已取消，进程树已终止。" : "Git 命令超时，进程树已终止。");
        }
        catch (Exception exception)
        {
            return "错误：无法运行 git：" + exception.Message;
        }
    }
}
