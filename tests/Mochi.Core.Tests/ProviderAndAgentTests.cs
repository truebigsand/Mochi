using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Tools;
using Mochi.Core.Providers;
using Mochi.Core.Sessions;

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

    [Fact]
    public void ProviderPresetsMatchExactAndDefaultUrls()
    {
        Assert.True(ProviderPresets.All.Count >= 10);
        Assert.Equal("deepseek", ProviderPresets.Match(ProviderKind.OpenAICompatible, "https://api.deepseek.com/v1/")?.Id);
        Assert.Equal("anthropic", ProviderPresets.Match(ProviderKind.Anthropic, "")?.Id);
        Assert.Equal("gemini", ProviderPresets.Match(ProviderKind.Gemini, "https://generativelanguage.googleapis.com")?.Id);
        Assert.Equal("ollama", ProviderPresets.Match(ProviderKind.Ollama, "http://localhost:11434")?.Id);
        Assert.Null(ProviderPresets.Match(ProviderKind.OpenAICompatible, "https://custom.example.com/v1"));
    }

    [Fact]
    public async Task ProviderModelFetcherParsesAllSupportedProtocols()
    {
        var requests = new List<(string Url, HttpRequestMessage Req)>();
        using var openAiHttp = new HttpClient(new StubHandler(req =>
        {
            requests.Add((req.RequestUri!.ToString(), req));
            if (req.RequestUri.AbsolutePath == "/models")
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return JsonResponse("""{"data":[{"id":"gpt-4o-mini"},{"id":"gpt-4o"},{"id":"gpt-4o"}]}""");
        }));

        var openAiModels = await ProviderModelFetcher.FetchModelsAsync(ProviderKind.OpenAICompatible, "https://proxy.example", "sk-test", openAiHttp);
        Assert.Equal(["gpt-4o", "gpt-4o-mini"], openAiModels);
        Assert.Equal("Bearer", requests[^1].Req.Headers.Authorization?.Scheme);
        Assert.Equal("sk-test", requests[^1].Req.Headers.Authorization?.Parameter);

        using var anthropicHttp = new HttpClient(new StubHandler(req =>
        {
            Assert.Equal("https://api.anthropic.com/v1/models", req.RequestUri!.ToString());
            Assert.Equal("sk-ant", req.Headers.GetValues("x-api-key").Single());
            Assert.Equal("2023-06-01", req.Headers.GetValues("anthropic-version").Single());
            return JsonResponse("""{"data":[{"id":"claude-sonnet-4-20250514"}]}""");
        }));
        var claudeModels = await ProviderModelFetcher.FetchModelsAsync(ProviderKind.Anthropic, "", "sk-ant", anthropicHttp);
        Assert.Equal(["claude-sonnet-4-20250514"], claudeModels);

        using var geminiHttp = new HttpClient(new StubHandler(req =>
        {
            Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models", req.RequestUri!.ToString());
            Assert.Equal("g-key", req.Headers.GetValues("x-goog-api-key").Single());
            return JsonResponse("""
                {"models":[
                  {"name":"models/gemini-2.5-flash","supportedGenerationMethods":["generateContent"]},
                  {"name":"models/text-embedding-004","supportedGenerationMethods":["embedContent"]}
                ]}
                """);
        }));
        var geminiModels = await ProviderModelFetcher.FetchModelsAsync(ProviderKind.Gemini, "", "g-key", geminiHttp);
        Assert.Equal(["gemini-2.5-flash"], geminiModels);

        using var ollamaHttp = new HttpClient(new StubHandler(req =>
        {
            Assert.Equal("http://localhost:11434/api/tags", req.RequestUri!.ToString());
            return JsonResponse("""{"models":[{"name":"qwen2.5:7b"},{"name":"llama3.2"}]}""");
        }));
        var ollamaModels = await ProviderModelFetcher.FetchModelsAsync(ProviderKind.Ollama, "http://localhost:11434", "", ollamaHttp);
        Assert.Equal(["llama3.2", "qwen2.5:7b"], ollamaModels);

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            ProviderModelFetcher.FetchModelsAsync(ProviderKind.AzureOpenAI, "https://x.openai.azure.com", "k"));
    }

    private static HttpResponseMessage JsonResponse(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
