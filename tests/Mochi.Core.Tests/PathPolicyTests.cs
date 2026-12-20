using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class PathPolicyTests
{
    private static AgentBuildContext CreateContext(AgentTestHost host) => new()
    {
        SessionId = "session-1",
        Mode = AgentMode.Work,
        Profile = host.Profile,
        ApiKey = "sk-test",
        WorkingRoot = host.Temp.Root,
        DataRoot = host.Temp.Root,
        ToolPolicies = host.Policies,
        Data = host.Data,
        Sessions = host.Sessions,
        Clipboard = host.Clipboard,
        PathPolicy = new PathPolicy(host.Temp.Root),
    };

    [Fact]
    public void ResolveKeepsPathsInsideOrDetectsEscape()
    {
        using var host = new AgentTestHost();
        var root = host.Temp.Root;
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        var policy = new PathPolicy(root);

        Assert.True(policy.IsInsideAllowedRoots("sub/new.txt"));
        Assert.True(policy.IsInsideAllowedRoots(Path.Combine(root, "sub")));
        Assert.False(policy.IsInsideAllowedRoots("../escape.txt"));
        Assert.False(policy.IsInsideAllowedRoots(Path.Combine(root, "..", "escape.txt")));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(root)!, "escape.txt"), policy.Resolve("../escape.txt"));
        Assert.True(PathPolicy.IsWithin(Path.Combine(root, "sub", "x.txt"), root));
        Assert.False(PathPolicy.IsWithin(root + "-sibling", root));

        var outside = root + "-outside";
        Directory.CreateDirectory(outside);
        try
        {
            var withWhitelist = new PathPolicy(root, [outside]);
            Assert.False(policy.IsInsideAllowedRoots(Path.Combine(outside, "x.txt")));
            Assert.True(withWhitelist.IsInsideAllowedRoots(Path.Combine(outside, "x.txt")));
            Assert.Equal(2, withWhitelist.AllowedRoots.Count);
        }
        finally
        {
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public void ExtractsPathsFromArguments()
    {
        var read = new Dictionary<string, object?> { ["path"] = "a.txt" };
        Assert.Equal(["a.txt"], PathPolicy.ExtractPaths("read_file", read));
        Assert.Equal(["."], PathPolicy.ExtractPaths("list_dir", new Dictionary<string, object?>()));
        var moved = new Dictionary<string, object?> { ["from"] = "a", ["to"] = "b" };
        Assert.Equal(["a", "b"], PathPolicy.ExtractPaths("move_path", moved));
        Assert.Empty(PathPolicy.ExtractPaths("run_shell", new Dictionary<string, object?> { ["command"] = "dir" }));
        Assert.True(PathPolicy.IsPathSensitiveTool("write_file"));
        Assert.False(PathPolicy.IsPathSensitiveTool("run_shell"));
    }

    [Fact]
    public void AutoApprovalRulesRespectPoliciesAndRoots()
    {
        using var host = new AgentTestHost();
        var context = CreateContext(host);
        FunctionCallContent Call(string name, params (string Key, object Value)[] args)
        {
            var dict = new Dictionary<string, object?>();
            foreach (var (key, value) in args)
            {
                dict[key] = value;
            }

            return new FunctionCallContent("call-1", name, dict);
        }

        Assert.True(AgentFactory.ShouldAutoApprove(Call("read_file", ("path", "inside.txt")), context));
        Assert.False(AgentFactory.ShouldAutoApprove(Call("read_file", ("path", "../outside.txt")), context));
        Assert.True(AgentFactory.ShouldAutoApprove(Call("list_dir"), context));
        Assert.True(AgentFactory.ShouldAutoApprove(Call("get_current_time"), context));
        Assert.False(AgentFactory.ShouldAutoApprove(Call("write_file", ("path", "inside.txt")), context));

        host.Policies.SetOverride("read_file", ToolPolicyKind.Ask);
        Assert.False(AgentFactory.ShouldAutoApprove(Call("read_file", ("path", "inside.txt")), context));
        host.Policies.SetOverride("read_file", ToolPolicyKind.Allow);
        Assert.True(AgentFactory.ShouldAutoApprove(Call("read_file", ("path", "inside.txt")), context));

        host.Policies.SetOverride("write_file", ToolPolicyKind.Allow);
        Assert.True(AgentFactory.ShouldAutoApprove(Call("write_file", ("path", "inside.txt")), context));
        Assert.False(AgentFactory.ShouldAutoApprove(Call("write_file", ("path", "../outside.txt")), context));

        host.Policies.SetOverride("move_path", ToolPolicyKind.Allow);
        Assert.True(AgentFactory.ShouldAutoApprove(Call("move_path", ("from", "a.txt"), ("to", "b.txt")), context));
        Assert.False(AgentFactory.ShouldAutoApprove(Call("move_path", ("from", "a.txt"), ("to", "../b.txt")), context));

        Assert.False(AgentFactory.ShouldAutoApprove(Call("run_shell", ("command", "echo hi")), context));
        host.Policies.SetOverride("run_shell", ToolPolicyKind.Allow);
        Assert.True(AgentFactory.ShouldAutoApprove(Call("run_shell", ("command", "echo hi")), context));

        host.Policies.SetOverride("notes_create", ToolPolicyKind.Allow);
        Assert.True(AgentFactory.ShouldAutoApprove(Call("notes_create"), context));
        host.Policies.SetOverride("notes_create", ToolPolicyKind.Deny);
        Assert.False(AgentFactory.ShouldAutoApprove(Call("notes_create"), context));
    }

    [Fact]
    public void SymlinkOutsideRootIsNotInsideAllowedRoots()
    {
        using var host = new AgentTestHost();
        var root = Path.Combine(host.Temp.Root, "work");
        var outside = Path.Combine(host.Temp.Root, "outside");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        var secret = Path.Combine(outside, "secret.txt");
        File.WriteAllText(secret, "SECRET");
        var link = Path.Combine(root, "link.txt");
        try
        {
            File.CreateSymbolicLink(link, secret);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        var policy = new PathPolicy(root);
        Assert.False(policy.IsInsideAllowedRoots(link));
        Assert.False(policy.IsInsideAllowedRoots("link.txt"));
        Assert.Equal(Path.GetFullPath(secret).ToUpperInvariant(), policy.Resolve("link.txt").ToUpperInvariant());
    }
}
