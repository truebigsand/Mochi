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
        var function = Assert.IsAssignableFrom<AIFunction>(Assert.Single(tools));
        Assert.Equal("get_current_time", function.Name);

        host.Policies.SetOverride("get_current_time", ToolPolicyKind.Ask);
        var wrapped = ToolFactory.Build(context);
        Assert.Single(wrapped);
        Assert.IsType<ApprovalRequiredAIFunction>(wrapped[0]);

        host.Policies.SetOverride("get_current_time", ToolPolicyKind.Deny);
        Assert.Empty(ToolFactory.Build(context));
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