using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Mochi.Core.Providers;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class ProviderAndFactoryTests
{
    private static AgentBuildContext CreateContext(AgentTestHost host, AgentMode mode = AgentMode.Daily) => new()
    {
        SessionId = "session-1",
        Mode = mode,
        Profile = host.Profile,
        ApiKey = "sk-test",
        WorkingRoot = host.Temp.Root,
        DataRoot = host.Temp.Root,
        ToolPolicies = host.Policies,
        Data = host.Data,
        Sessions = host.Sessions,
        Clipboard = host.Clipboard,
        PathPolicy = new Mochi.Core.Security.PathPolicy(host.Temp.Root),
    };

    [Fact]
    public void ProviderFactoryCreatesOpenAICompatibleClient()
    {
        using var host = new AgentTestHost();
        var client = ProviderFactory.CreateChatClient(host.Profile, "sk-test");
        Assert.NotNull(client);
        Assert.IsAssignableFrom<IChatClient>(client);
    }

    [Fact]
    public void ProviderFactoryRejectsUnsupportedKindsForNow()
    {
        using var host = new AgentTestHost();
        var profile = host.Providers.Add("Azure", ProviderKind.AzureOpenAI, "https://example.invalid", "deployment", "sk-test");
        Assert.Throws<NotSupportedException>(() => ProviderFactory.CreateChatClient(profile, "sk-test"));
    }

    [Fact]
    public void ToolFactoryAppliesModeAndPolicies()
    {
        using var host = new AgentTestHost();
        var context = CreateContext(host);
        var tools = ToolFactory.Build(context);
        var time = tools.OfType<AIFunction>().Single(tool => tool.Name == "get_current_time");
        Assert.IsNotType<ApprovalRequiredAIFunction>(time);
        Assert.Contains(tools.OfType<AIFunction>(), tool => tool.Name == "notes_list");
        Assert.Contains(tools, tool => tool is ApprovalRequiredAIFunction && ((AIFunction)tool).Name == "notes_create");

        host.Policies.SetOverride("get_current_time", ToolPolicyKind.Ask);
        var wrapped = ToolFactory.Build(context);
        Assert.Contains(wrapped, tool => tool is ApprovalRequiredAIFunction && ((AIFunction)tool).Name == "get_current_time");

        host.Policies.SetOverride("get_current_time", ToolPolicyKind.Deny);
        Assert.DoesNotContain(ToolFactory.Build(context), tool => ((AIFunction)tool).Name == "get_current_time");
    }

    [Fact]
    public void AgentFactoryBuildsHarnessAgent()
    {
        using var host = new AgentTestHost();
        var context = CreateContext(host, AgentMode.Work);
        host.Policies.SetOverride("get_current_time", ToolPolicyKind.Ask);
        var agent = AgentFactory.Create(context);
        Assert.Equal("Mochi", agent.Name);
        Assert.IsAssignableFrom<AIAgent>(agent);
    }
}