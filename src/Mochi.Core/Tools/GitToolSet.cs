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
        => RunGitAsync(["status", "--porcelain=v1", "-b"], cancellationToken);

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

        return RunGitAsync(arguments, cancellationToken);
    }

    public Task<string> GitLog([Description("最多返回条数，1-100")] int limit = 10, CancellationToken cancellationToken = default)
        => RunGitAsync(["log", $"-n{Math.Clamp(limit, 1, 100)}", "--oneline", "--decorate"], cancellationToken);

    public Task<string> GitAdd([Description("要暂存的路径，默认当前目录")] string path = ".", CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult("错误：路径不能为空。");
        }

        return RunGitAsync(["add", "--", path], cancellationToken);
    }

    public Task<string> GitCommit([Description("提交信息")] string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return Task.FromResult("错误：提交信息不能为空。");
        }

        return RunGitAsync(["commit", "-m", message], cancellationToken);
    }

    public Task<string> GitCheckout([Description("要切换到的分支名")] string branch, CancellationToken cancellationToken = default)
    {
        var error = ValidateBranch(branch);
        if (error is not null)
        {
            return Task.FromResult(error);
        }

        return RunGitAsync(["checkout", branch], cancellationToken);
    }

    public Task<string> GitBranchCreate([Description("新分支名")] string name, CancellationToken cancellationToken = default)
    {
        var error = ValidateBranch(name);
        if (error is not null)
        {
            return Task.FromResult(error);
        }

        return RunGitAsync(["checkout", "-b", name], cancellationToken);
    }

    private static string? ValidateBranch(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "错误：分支名不能为空。";
        }

        var trimmed = name.Trim();
        if (trimmed.StartsWith('-') || trimmed.Contains(' ') || trimmed.Contains("..") || trimmed.Contains('~') || trimmed.Contains('^') || trimmed.Contains(':'))
        {
            return "错误：分支名无效。";
        }

        return null;
    }

    private async Task<string> RunGitAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var root = _policy.WorkingRoot;
        if (!Directory.Exists(root))
        {
            return "错误：工作区目录不存在：" + root;
        }

        var allArguments = new List<string> { "--no-pager", "-c", "core.quotepath=false" };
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
            return ToolText.DescribeProcess(result, 12000, "Git 命令超时或已取消，进程树已终止。");
        }
        catch (Exception exception)
        {
            return "错误：无法运行 git：" + exception.Message;
        }
    }
}
