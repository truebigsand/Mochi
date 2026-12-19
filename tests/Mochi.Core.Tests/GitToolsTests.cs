using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class GitToolsTests
{
    private static AgentBuildContext Context(AgentTestHost host, string root) => new()
    {
        SessionId = "session-1",
        Mode = AgentMode.Work,
        Profile = host.Profile,
        ApiKey = "sk-test",
        WorkingRoot = root,
        DataRoot = host.Temp.Root,
        ToolPolicies = host.Policies,
        Data = host.Data,
        Sessions = host.Sessions,
        Clipboard = host.Clipboard,
        PathPolicy = new PathPolicy(root),
    };

    private static async Task<string> Invoke(AgentTestHost host, string root, string name, params (string Key, object? Value)[] args)
    {
        var function = ToolFactory.Build(Context(host, root)).OfType<AIFunction>().Single(tool => tool.Name == name);
        var arguments = new AIFunctionArguments();
        foreach (var (key, value) in args)
        {
            arguments[key] = value;
        }

        return (await function.InvokeAsync(arguments))?.ToString() ?? "";
    }

    private static async Task<string> Git(string root, params string[] args)
    {
        var result = await ProcessRunner.RunAsync("git", args, root, TimeSpan.FromSeconds(30));
        Assert.True(result.ExitCode == 0, result.StdOut + result.StdErr);
        return result.StdOut;
    }

    [Fact]
    public async Task GitStatusAddCommitLogDiffAndBranch()
    {
        using var host = new AgentTestHost();
        var root = Path.Combine(host.Temp.Root, "repo");
        Directory.CreateDirectory(root);
        await Git(root, "-c", "init.defaultBranch=main", "init", "-q");
        await Git(root, "config", "user.name", "Mochi Test");
        await Git(root, "config", "user.email", "mochi@example.test");
        await File.WriteAllTextAsync(Path.Combine(root, "README.md"), "hello\n");

        var status = await Invoke(host, root, "git_status");
        Assert.Contains("README.md", status);

        host.Policies.SetOverride("git_add", ToolPolicyKind.Allow);
        host.Policies.SetOverride("git_commit", ToolPolicyKind.Allow);
        host.Policies.SetOverride("git_branch_create", ToolPolicyKind.Allow);

        var add = await Invoke(host, root, "git_add", ("path", "."));
        Assert.Contains("退出码：0", add);
        var commit = await Invoke(host, root, "git_commit", ("message", "初始提交"));
        Assert.Contains("退出码：0", commit);
        Assert.Contains("初始提交", await Invoke(host, root, "git_log"));

        await File.WriteAllTextAsync(Path.Combine(root, "README.md"), "hello\nworld\n");
        var diff = await Invoke(host, root, "git_diff");
        Assert.Contains("+world", diff);

        var branch = await Invoke(host, root, "git_branch_create", ("name", "feature/test"));
        Assert.Contains("退出码：0", branch);
        Assert.Contains("feature/test", await Invoke(host, root, "git_status"));

        Assert.Contains("分支名无效", await Invoke(host, root, "git_branch_create", ("name", "-evil")));
    }
}
