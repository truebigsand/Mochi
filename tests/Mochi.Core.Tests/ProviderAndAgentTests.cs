using Microsoft.Extensions.AI;
using Mochi.Core.AI;
using Mochi.Core.Domain;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public sealed class ProviderAndAgentTests
{
    [Fact]
    public void ProviderClientFactoryValidatesAllFiveKinds()
    {
        Assert.Throws<InvalidOperationException>(() => ProviderClientFactory.CreateChatClient(new ProviderProfile { Kind = ProviderKind.OpenAICompatible, BaseUrl = "ftp://bad", Model = "m" }, "k"));
        Assert.Throws<InvalidOperationException>(() => ProviderClientFactory.CreateChatClient(new ProviderProfile { Kind = ProviderKind.AzureOpenAI, BaseUrl = "https://x.openai.azure.com", Model = "dep" }, ""));
        Assert.Throws<InvalidOperationException>(() => ProviderClientFactory.CreateChatClient(new ProviderProfile { Kind = ProviderKind.Anthropic, Model = "claude" }, ""));
        Assert.Throws<InvalidOperationException>(() => ProviderClientFactory.CreateChatClient(new ProviderProfile { Kind = ProviderKind.Gemini, Model = "gemini" }, ""));
        Assert.Throws<InvalidOperationException>(() => ProviderClientFactory.CreateChatClient(new ProviderProfile { Kind = ProviderKind.Ollama, BaseUrl = "", Model = "llama3" }, ""));

        using var openai = ProviderClientFactory.CreateChatClient(new ProviderProfile { Kind = ProviderKind.OpenAICompatible, BaseUrl = "https://example.com/v1", Model = "gpt-test" }, "k") as IDisposable;
        Assert.NotNull(openai);
    }

    [Fact]
    public void ToolPolicyEngineChecksOverridesSessionAllowMcpAndPathBounds()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Policy", AppMode.Work);
        var ctx = harness.CreateBuildContext(conv.Id, AppMode.Work);

        Assert.Equal(ToolRisk.High, ToolPolicyEngine.GetRisk("run_shell"));
        Assert.Equal(ToolRisk.Low, ToolPolicyEngine.GetRisk("read_file"));

        var insideRead = new FunctionCallContent("1", "read_file", new Dictionary<string, object?> { ["path"] = "readme.md" });
        var outsideRead = new FunctionCallContent("2", "read_file", new Dictionary<string, object?> { ["path"] = "../other/secret.txt" });
        Assert.True(harness.Policies.ShouldAutoApprove(insideRead, ctx.PathGuard));
        Assert.False(harness.Policies.ShouldAutoApprove(outsideRead, ctx.PathGuard));

        var shellCall = new FunctionCallContent("3", "run_shell", new Dictionary<string, object?> { ["command"] = "echo hi" });
        Assert.False(harness.Policies.ShouldAutoApprove(shellCall, ctx.PathGuard));
        Assert.True(harness.Policies.ShouldAutoApprove(shellCall, ctx.PathGuard, sessionAllow: new HashSet<string> { "run_shell" }));

        harness.Policies.SetOverride("run_shell", ToolPolicy.Deny);
        Assert.Equal(ToolPolicy.Deny, harness.Policies.GetEffective("run_shell", sessionAllow: new HashSet<string> { "run_shell" }));
    }

    [Fact]
    public void ToolAssemblerFiltersByModeGroupsAndDenyRules()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Assemble", AppMode.Daily);
        harness.Policies.SetOverride("notes_delete", ToolPolicy.Deny);

        var dailyCtx = harness.CreateBuildContext(conv.Id, AppMode.Daily, enabledGroups: new HashSet<string> { ToolGroups.Data });
        var dailyNames = ToolAssembler.Build(dailyCtx).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("captures_list", dailyNames);
        Assert.Contains("show_card", dailyNames);
        Assert.DoesNotContain("read_file", dailyNames);
        Assert.DoesNotContain("git_status", dailyNames);
        Assert.DoesNotContain("notes_delete", dailyNames);

        var workCtx = harness.CreateBuildContext(conv.Id, AppMode.Work, enabledGroups: ToolGroups.DefaultFor(AppMode.Work));
        var workNames = ToolAssembler.Build(workCtx).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("git_status", workNames);
        Assert.Contains("read_file", workNames);
    }

    [Fact]
    public void AgentBuilderSupportsSubAgentProviderOverrideWithFallback()
    {
        using var harness = new TestHarness();
        var main = harness.Providers.Add("Main", ProviderKind.OpenAICompatible, "https://main.invalid/v1", "main-model", "k1");
        var sub = harness.Providers.Add("Sub", ProviderKind.OpenAICompatible, "https://sub.invalid/v1", "sub-model", "k2");
        harness.Templates.Add("Research", "desc", "inst", sub.Id);

        var conv = harness.Conversations.Create("SubAgent", AppMode.Work, providerId: main.Id);
        var disposables = new List<IDisposable>();
        var ctx = new AgentBuildContext
        {
            ConversationId = conv.Id,
            Mode = AppMode.Work,
            Profile = main,
            ApiKey = "k1",
            PathGuard = new Mochi.Core.Security.PathGuard(harness.WorkRoot),
            ToolPolicies = harness.Policies,
            EnabledToolGroups = ToolGroups.DefaultFor(AppMode.Work),
            Captures = harness.Captures,
            Notes = harness.Notes,
            Todos = harness.Todos,
            Conversations = harness.Conversations,
            Clipboard = new ClipboardAdapter(),
            Secrets = harness.Secrets,
            Templates = harness.Templates.List(),
            ProviderOverrides = new Dictionary<string, (ProviderProfile, string)> { [sub.Id] = (sub, "k2") },
            RegisterDisposable = d => disposables.Add(d),
        };

        var agent = AgentBuilder.Create(ctx);
        Assert.NotNull(agent);
        Assert.True(disposables.Count >= 2);
        foreach (var d in disposables)
        {
            d.Dispose();
        }
    }
}
