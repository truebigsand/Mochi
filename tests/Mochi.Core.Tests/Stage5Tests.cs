using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class Stage5Tests
{
    private static AgentBuildContext CreateContext(AgentTestHost host, AgentMode mode = AgentMode.Work) => new()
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
        PathPolicy = new PathPolicy(host.Temp.Root),
    };

    [Fact]
    public void AgentTemplatesSeedDefaultsAndValidateNames()
    {
        using var temp = new TempDb();
        var store = new AgentTemplateStore(temp.Db);
        store.EnsureDefaults();
        store.EnsureDefaults();
        var templates = store.List();
        Assert.Equal(3, templates.Count);
        Assert.Equal(3, templates.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Throws<InvalidOperationException>(() => store.Add(templates[0].Name, "d", "instructions"));
        var custom = store.Add("自定义", "描述", "指令", "read");
        store.Update(custom with { Description = "新描述" });
        Assert.Equal("新描述", store.Get(custom.Id)!.Description);
        store.Delete(custom.Id);
        Assert.Null(store.Get(custom.Id));
        Assert.Throws<ArgumentException>(() => store.Add("", "d", "i"));
    }

    [Fact]
    public void McpServersStoreProtectsSecretsAndImportJson()
    {
        using var temp = new TempDb();
        var store = new McpServerStore(temp.Db);
        var record = store.Add("files", "stdio", "npx", ["-y", "server-filesystem", "."], null, null, new Dictionary<string, string> { ["TOKEN"] = "secret-env" }, true, ["read_file"]);
        Assert.Equal("stdio", record.Transport);
        Assert.DoesNotContain("secret-env", record.EnvProtectedJson ?? "");
        var config = store.Resolve(record);
        Assert.Equal("secret-env", config.Env["TOKEN"]);
        Assert.Equal(["read_file"], config.AutoAllowTools);
        Assert.Single(store.List());

        store.Update(record.Id, "files2", "http", null, null, "http://127.0.0.1:9000/mcp", new Dictionary<string, string> { ["Authorization"] = "Bearer x" }, null, false, null);
        var updated = store.Resolve(store.Get(record.Id)!);
        Assert.Equal("files2", updated.Name);
        Assert.Equal("http", updated.Transport);
        Assert.False(updated.Enabled);
        Assert.Equal("Bearer x", updated.Headers["Authorization"]);
        Assert.Equal("http", store.Get(record.Id)!.Transport);
        Assert.DoesNotContain("Bearer x", store.Get(record.Id)!.HeadersProtectedJson ?? "");

        Assert.Throws<ArgumentException>(() => store.Add("bad", "stdio", null, null, null, null, null, true, null));
        store.Delete(record.Id);
        Assert.Empty(store.List());

        var imported = McpJsonImporter.Parse("""{"mcpServers":{"local":{"command":"python","args":["server.py"],"env":{"A":"b"}},"remote":{"url":"https://example.test/mcp","headers":{"Authorization":"Bearer t"},"disabled":true}}}""");
        Assert.Equal(2, imported.Count);
        Assert.Equal("stdio", imported.Single(item => item.Name == "local").Transport);
        Assert.Equal("b", imported.Single(item => item.Name == "local").Env["A"]);
        var remote = imported.Single(item => item.Name == "remote");
        Assert.Equal("http", remote.Transport);
        Assert.False(remote.Enabled);
        Assert.Equal("Bearer t", remote.Headers["Authorization"]);
        Assert.Throws<ArgumentException>(() => McpJsonImporter.Parse("{}"));
        Assert.Equal("srv_name", McpManager.Sanitize("srv name"));
    }

    [Fact]
    public void SearchToolAppearsOnlyInWorkWhenConfigured()
    {
        using var host = new AgentTestHost();
        var config = new SearchConfig { Provider = "tavily", ApiKeyProtected = SecretProtector.Protect("search-key"), Enabled = true };
        var service = new WebSearchService(config);
        Assert.True(service.HasKey);
        host.Settings.SetSearchConfig(config);
        Assert.Equal("tavily", host.Settings.GetSearchConfig().Provider);
        Assert.Equal("search-key", SecretProtector.Unprotect(host.Settings.GetSearchConfig().ApiKeyProtected));

        var work = CreateContext(host, AgentMode.Work) with { WebSearch = service };
        var workTools = ToolFactory.Build(work).OfType<AIFunction>().Select(tool => tool.Name).ToList();
        Assert.Contains("web_search", workTools);
        Assert.Contains("web_fetch", workTools);
        Assert.Contains("git_status", workTools);
        var daily = CreateContext(host, AgentMode.Daily) with { WebSearch = service };
        var dailyTools = ToolFactory.Build(daily).OfType<AIFunction>().Select(tool => tool.Name).ToList();
        Assert.DoesNotContain("web_search", dailyTools);
        Assert.DoesNotContain("git_status", dailyTools);
        Assert.False(new WebSearchService(new SearchConfig()).HasKey);
    }

    [Fact]
    public void McpToolsRespectDenyAllowAndAutoAllow()
    {
        using var host = new AgentTestHost();
        var echo = AIFunctionFactory.Create((Func<string>)(() => "ok"), "mcp__fake__echo", "echo");
        var baseContext = CreateContext(host) with { McpTools = [echo] };
        var wrapped = ToolFactory.Build(baseContext).OfType<AIFunction>().Single(tool => tool.Name == "mcp__fake__echo");
        Assert.IsType<ApprovalRequiredAIFunction>(wrapped);

        var autoContext = CreateContext(host) with { McpTools = [echo], McpAutoAllowTools = new HashSet<string> { "mcp__fake__echo" } };
        Assert.IsNotType<ApprovalRequiredAIFunction>(ToolFactory.Build(autoContext).OfType<AIFunction>().Single(tool => tool.Name == "mcp__fake__echo"));

        host.Policies.SetOverride("mcp__fake__echo", ToolPolicyKind.Allow);
        var allowContext = CreateContext(host) with { McpTools = [echo] };
        Assert.IsNotType<ApprovalRequiredAIFunction>(ToolFactory.Build(allowContext).OfType<AIFunction>().Single(tool => tool.Name == "mcp__fake__echo"));
        host.Policies.SetOverride("mcp__fake__echo", ToolPolicyKind.Deny);
        var denyContext = CreateContext(host) with { McpTools = [echo] };
        Assert.DoesNotContain(ToolFactory.Build(denyContext).OfType<AIFunction>(), tool => tool.Name == "mcp__fake__echo");
    }

    [Fact]
    public void AgentFactoryBuildsWorkAgentWithTemplatesAndSkills()
    {
        using var host = new AgentTestHost();
        var templates = new AgentTemplateStore(host.Temp.Db);
        templates.EnsureDefaults();
        var skillsRoot = Path.Combine(host.Temp.Root, ".agents", "skills");
        var skillDir = Path.Combine(skillsRoot, "demo");
        Directory.CreateDirectory(skillDir);
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), "---\nname: demo\ndescription: demo skill\n---\n\n# Demo\n");
        var context = CreateContext(host) with
        {
            Templates = templates.List(),
            SkillDirectories = [skillsRoot],
        };
        var agent = AgentFactory.Create(context);
        Assert.Equal("Mochi", agent.Name);
    }
}