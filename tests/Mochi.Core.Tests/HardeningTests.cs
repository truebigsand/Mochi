using System.Net;
using System.Text;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Mochi.Core.Providers;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class HardeningTests
{
    [Fact]
    public void SlashCommandStoreHandlesDuplicatesAndRejectsDuplicateWrites()
    {
        using var temp = new TempDb();
        using (var connection = temp.Db.Open())
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO slash_commands (Id, Name, Description, Prompt, Builtin, CreatedAt, UpdatedAt)
                VALUES ('1', 'dup', 'd1', 'p1', 0, 1, 1), ('2', 'dup', 'd2', 'p2', 0, 2, 2);
                """;
            cmd.ExecuteNonQuery();
        }

        var store = new SlashCommandStore(temp.Db);
        store.EnsureBuiltins();
        Assert.Equal(5, store.List().Count);
        Assert.Throws<InvalidOperationException>(() => store.Add("DUP", "desc", "prompt"));
        var first = store.List().First(c => c.Name == "总结今天的记录");
        Assert.Throws<InvalidOperationException>(() => store.Update(first with { Name = "dup" }));
    }

    [Fact]
    public void SecretProtectorTryUnprotectHandlesCorruptedData()
    {
        Assert.True(SecretProtector.TryUnprotect("", out var empty, out var emptyErr));
        Assert.Equal("", empty);
        Assert.Null(emptyErr);

        Assert.False(SecretProtector.TryUnprotect("not-valid-base64!!!", out var bad, out var badErr));
        Assert.Equal("", bad);
        Assert.NotNull(badErr);

        var protectedValue = SecretProtector.Protect("secret-value");
        Assert.True(SecretProtector.TryUnprotect(protectedValue, out var plain, out var err));
        Assert.Equal("secret-value", plain);
        Assert.Null(err);
    }

    [Fact]
    public void ProviderAndWorkspaceDeleteCleanReferences()
    {
        using var temp = new TempDb();
        var providers = new ProviderStore(temp.Db);
        var workspaces = new WorkspaceStore(temp.Db);
        var sessions = new SessionStore(temp.Db);
        var templates = new AgentTemplateStore(temp.Db);
        var settings = new SettingsService(temp.Db, temp.Root);

        var profile = providers.Add("p1", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "m1", "sk-1");
        settings.SetDefaultModelProfileId(profile.Id);
        var ws = workspaces.Add("ws1", temp.Root);
        var session = sessions.CreateSession("s1", SessionOrigin.Work, ws.Id);
        session.LastModelProfileId = profile.Id;
        sessions.UpdateSession(session);
        var tpl = templates.Add("t1", "d", "ins", modelProfileId: profile.Id);

        providers.Delete(profile.Id);
        Assert.Null(sessions.GetSession(session.Id)!.LastModelProfileId);
        Assert.Null(templates.Get(tpl.Id)!.ModelProfileId);
        Assert.Null(settings.GetDefaultModelProfileId());

        workspaces.Delete(ws.Id);
        Assert.Null(sessions.GetSession(session.Id)!.WorkspaceId);
    }

    [Fact]
    public void McpJsonImporterRejectsMalformedStructures()
    {
        Assert.Throws<ArgumentException>(() => McpJsonImporter.Parse("""{"mcpServers":"bad"}"""));
        Assert.Throws<ArgumentException>(() => McpJsonImporter.Parse("""{"command":"npx"}"""));
        Assert.Throws<ArgumentException>(() => McpJsonImporter.Parse("""{"mcpServers":{"s1":{"type":"sse","url":"https://example.com"}}}"""));

        var entries = McpJsonImporter.Parse("""{"mcpServers":{"s1":{"type":"STREAMABLEHTTP","url":"https://example.com/mcp"}}}""");
        Assert.Single(entries);
        Assert.Equal("http", entries[0].Transport);
    }

    [Fact]
    public void McpServerStoreReportsDpapiWarningsInsteadOfSilentLoss()
    {
        using var temp = new TempDb();
        var store = new McpServerStore(temp.Db);
        var server = store.Add("srv", "http", null, null, "https://example.com/mcp", new Dictionary<string, string> { ["Authorization"] = "Bearer 1" }, null, true, null);
        using (var connection = temp.Db.Open())
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE mcp_servers SET HeadersProtectedJson = 'corrupted!!!' WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", server.Id);
            cmd.ExecuteNonQuery();
        }

        var resolved = store.Resolve(store.Get(server.Id)!);
        Assert.NotNull(resolved.Warnings);
        Assert.NotEmpty(resolved.Warnings);
        Assert.Empty(resolved.Headers);
    }

    [Fact]
    public void WebSearchServiceDoesNotThrowOnCorruptedKey()
    {
        var service = new WebSearchService(new SearchConfig { Provider = "tavily", ApiKeyProtected = "bad!!!", Enabled = true });
        Assert.False(service.HasKey);
        Assert.NotNull(service.KeyError);
    }

    [Fact]
    public void WebToolSetBlocksPrivateAddressesAndLimitsStreamSize()
    {
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.Loopback));
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.Parse("169.254.169.254")));
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.Parse("10.0.0.1")));
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.Parse("192.168.1.1")));
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.Parse("172.16.0.1")));
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.Parse("100.64.0.1")));
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.IPv6Loopback));
        Assert.True(WebToolSet.IsDisallowedAddress(IPAddress.Parse("fe80::1")));
        Assert.False(WebToolSet.IsDisallowedAddress(IPAddress.Parse("93.184.216.34")));
    }

    [Fact]
    public async Task WebToolSetReadLimitedContentRejectsOversizedStream()
    {
        using var content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(new string('a', 1024))));
        Assert.Null(await WebToolSet.ReadLimitedContentAsync(content, 512, CancellationToken.None));
    }

    [Fact]
    public void GitBranchValidationRejectsInvalidRefs()
    {
        Assert.Null(GitToolSet.ValidateBranch("feat/new-branch"));
        Assert.NotNull(GitToolSet.ValidateBranch(""));
        Assert.NotNull(GitToolSet.ValidateBranch("-flag"));
        Assert.NotNull(GitToolSet.ValidateBranch("a..b"));
        Assert.NotNull(GitToolSet.ValidateBranch("a@{0}"));
        Assert.NotNull(GitToolSet.ValidateBranch("a.lock"));
        Assert.NotNull(GitToolSet.ValidateBranch("a\\b"));
        Assert.NotNull(GitToolSet.ValidateBranch("a*b"));
        Assert.NotNull(GitToolSet.ValidateBranch("a//b"));
    }

    [Fact]
    public void SessionRecoveryExpiresPendingCardsAndDeletesAttachments()
    {
        using var temp = new TempDb();
        var sessions = new SessionStore(temp.Db);
        var attachments = new AttachmentStore(temp.Root);
        var session = sessions.CreateSession("s", SessionOrigin.Daily);
        var message = new MessageRecord
        {
            Id = "m1",
            SessionId = session.Id,
            Seq = 1,
            Role = MessageRole.Assistant,
            Status = MessageStatus.Streaming,
            CreatedAt = SessionStore.NowMs(),
            Blocks = [new MessageBlock { Kind = BlockKind.Card, RequestId = "r1", Decision = "pending", Status = "pending" }],
        };
        sessions.InsertMessage(message);
        sessions.RecoverStreamingMessages();

        var recovered = sessions.GetMessage("m1")!;
        Assert.Equal(MessageStatus.Interrupted, recovered.Status);
        Assert.Equal("expired", recovered.Blocks[0].Decision);

        var dir = MochiPaths.AttachmentsDirectory(temp.Root, session.Id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a1.txt"), "hello");
        sessions.DeleteSession(session.Id, temp.Root);
        Assert.False(Directory.Exists(dir));
        Assert.Equal(0, attachments.CountOrphanDirectories([]).OrphanDirectories);
    }

    [Fact]
    public void TelemetryServiceIgnoresInvalidEndpoints()
    {
        using var temp = new TempDb();
        var settings = new SettingsService(temp.Db, temp.Root);
        settings.Set(SettingKeys.OtelEnabled, true);
        settings.Set(SettingKeys.OtelEndpoint, "file:///C:/invalid");
        Assert.Null(TelemetryService.TryStart(settings));
    }

    [Fact]
    public void ProviderFactoryValidatesHttpUris()
    {
        var profile = new ProviderProfile
        {
            Id = "p1",
            Name = "bad",
            Kind = ProviderKind.OpenAICompatible,
            BaseUrl = "not-a-uri",
            Model = "m",
        };
        Assert.Throws<InvalidOperationException>(() => ProviderFactory.CreateChatClient(profile, "sk-test"));
    }

    [Fact]
    public void SessionEventBusIsolatesSubscriberExceptions()
    {
        var bus = new SessionEventBus();
        var reached = false;
        bus.Published += _ => throw new InvalidOperationException("boom");
        bus.Published += _ => reached = true;
        bus.Publish(new SessionDeletedEvent("s1"));
        Assert.True(reached);
    }

    [Fact]
    public void ToolPolicyStoreClearOverridesRemovesAll()
    {
        using var temp = new TempDb();
        var store = new ToolPolicyStore(temp.Db);
        store.SetOverride("read_file", ToolPolicyKind.Ask);
        store.SetOverride("run_shell", ToolPolicyKind.Allow);
        Assert.Equal(2, store.ClearOverrides());
        Assert.Empty(store.ListOverrides());
    }

    [Fact]
    public async Task ApprovalBuildFailureDoesNotPollutePoliciesOrApprovalState()
    {
        using var host = new AgentTestHost([new Microsoft.Extensions.AI.ApprovalRequiredAIFunction(TestTools.Echo("danger"))]);
        host.Policies.SetOverride("danger", ToolPolicyKind.Ask);
        host.Chat.Respond(TestTools.Call("c1", "danger", "hi"));
        var session = host.Sessions.CreateSession("s", SessionOrigin.Daily);
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "run");
        var pending = Assert.Single(host.Approvals.GetPendingForSession(session.Id));

        var failingRunner = new ChatRunner(
            host.Sessions,
            host.Approvals,
            host.Settings,
            host.Providers,
            host.Workspaces,
            host.Data,
            host.Clipboard,
            host.Policies,
            _ => throw new InvalidOperationException("builder boom"),
            host.Events);
        await failingRunner.ResolveApprovalAsync(session.Id, pending.RequestId, ApprovalDecision.Approved, ApprovalScope.Always);

        Assert.Equal(ToolPolicyKind.Ask, host.Policies.GetEffective("danger"));
    }

    [Fact]
    public void MochiToolsValidatesTodoStatusAndFragmentText()
    {
        using var host = new AgentTestHost();
        var context = new AgentBuildContext
        {
            SessionId = "s1",
            Mode = AgentMode.Daily,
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
        var tools = new MochiToolSet(context);
        var todo = host.Data.AddTodo("t1");
        Assert.Contains("错误", tools.TodosUpdate(todo.Id, status: "completed"));
        Assert.Equal(TodoStatuses.Open, host.Data.GetTodo(todo.Id)!.Status);

        var frag = host.Data.AddFragment(FragmentSource.Manual, "abc");
        Assert.Contains("错误", tools.FragmentsUpdate(frag.Id, "   "));
        Assert.Equal("abc", host.Data.GetFragment(frag.Id)!.Text);
    }

    [Fact]
    public void SessionStoreCountAllMessagesUsesAggregate()
    {
        using var temp = new TempDb();
        var sessions = new SessionStore(temp.Db);
        var s = sessions.CreateSession("s", SessionOrigin.Daily);
        sessions.InsertMessage(new MessageRecord { Id = "m1", SessionId = s.Id, Seq = 1, Role = MessageRole.User, Status = MessageStatus.Complete, CreatedAt = SessionStore.NowMs() });
        sessions.InsertMessage(new MessageRecord { Id = "m2", SessionId = s.Id, Seq = 2, Role = MessageRole.Assistant, Status = MessageStatus.Complete, CreatedAt = SessionStore.NowMs() });
        Assert.Equal(2, sessions.CountAllMessages());
    }

    [Fact]
    public void SessionExporterAddsBlankLinesAndCardState()
    {
        var session = new SessionRecord { Id = "s1", Title = "标题\n换行", Origin = SessionOrigin.Daily, UpdatedAt = SessionStore.NowMs() };
        var messages = new List<MessageRecord>
        {
            new()
            {
                Id = "m1",
                SessionId = "s1",
                Seq = 1,
                Role = MessageRole.Assistant,
                Status = MessageStatus.Complete,
                CreatedAt = SessionStore.NowMs(),
                Blocks =
                [
                    new MessageBlock { Kind = BlockKind.Card, Text = "确认", Decision = "expired" },
                    new MessageBlock { Kind = BlockKind.Text, Text = "正文" },
                ],
            },
        };
        var md = SessionExporter.ToMarkdown(session, messages);
        Assert.Contains("# 标题 换行", md);
        Assert.Contains("（已过期）", md);
        Assert.Contains(Environment.NewLine + Environment.NewLine + "正文", md);
    }

    [Fact]
    public async Task ProcessRunnerDistinguishesCancelAndTimeout()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var result = await ProcessRunner.RunAsync(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ["-NoProfile", "-Command", "Start-Sleep -Seconds 10"],
            Path.GetTempPath(),
            TimeSpan.FromSeconds(10),
            cts.Token);
        Assert.True(result.Canceled);
        Assert.False(result.TimedOut);
    }
}
