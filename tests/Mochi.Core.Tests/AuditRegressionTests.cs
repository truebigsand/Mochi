using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Diagnostics;
using Mochi.Core.Domain;
using Mochi.Core.Mcp;
using Mochi.Core.Providers;
using Mochi.Core.Security;
using Mochi.Core.Sessions;
using Mochi.Core.Storage;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public sealed class AuditRegressionTests
{
    [Theory]
    [InlineData("::192.0.2.1", true)]
    [InlineData("2001::1", true)]
    [InlineData("2001:2::1", true)]
    [InlineData("2001:10::1", true)]
    [InlineData("2001:20::1", true)]
    [InlineData("2606:4700:4700::1111", false)]
    public void NetworkGuardBlocksNewlyAddedReservedIpv6Prefixes(string ip, bool expectedBlocked)
    {
        Assert.Equal(expectedBlocked, NetworkGuard.IsDisallowedAddress(IPAddress.Parse(ip)));
    }

    [Fact]
    public async Task WebToolsRejectsNonTextAndDecodesGbkCharset()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var serverTask = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = client.GetStream();
                var reqBuf = new byte[1024];
                var read = await stream.ReadAsync(reqBuf, cts.Token);
                var reqLine = Encoding.ASCII.GetString(reqBuf, 0, read);
                byte[] response;
                if (reqLine.Contains("/bin ", StringComparison.Ordinal))
                {
                    response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: 4\r\nConnection: close\r\n\r\n\x01\x02\x03\x04");
                }
                else
                {
                    // "你好" in GBK: C4 E3 BA C3
                    byte[] body = [0xC4, 0xE3, 0xBA, 0xC3];
                    var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=gbk\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                    response = [.. header, .. body];
                }

                await stream.WriteAsync(response, cts.Token);
            }
        });

        var web = new WebTools(allowPrivateNetwork: true);
        var binRes = await web.WebFetch($"http://127.0.0.1:{port}/bin", cancellationToken: cts.Token);
        Assert.Contains("不支持读取非文本内容", binRes);
        Assert.Contains("application/octet-stream", binRes);

        var gbkRes = await web.WebFetch($"http://127.0.0.1:{port}/gbk", cancellationToken: cts.Token);
        Assert.Contains("你好", gbkRes);
        await serverTask;
    }

    [Fact]
    public void McpSetEnabledPreservesCorruptSecretsAndImporterValidatesKeys()
    {
        using var harness = new TestHarness();
        var added = harness.McpServers.Add(
            "srv",
            "http",
            null,
            null,
            "https://example.invalid/mcp",
            new Dictionary<string, string> { ["Authorization"] = "Bearer secret" },
            null,
            enabled: true,
            ["tool_a"]);

        // 模拟 DPAPI 解密失败的损坏密文。
        using (var conn = harness.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE mcp_servers SET headers_enc = 'corrupt-cipher!!!' WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", added.Id);
            cmd.ExecuteNonQuery();
        }

        var before = harness.McpServers.Resolve(harness.McpServers.Get(added.Id)!);
        Assert.NotNull(before.Warnings);

        harness.McpServers.SetEnabled(added.Id, false);
        var after = harness.McpServers.Get(added.Id)!;
        Assert.False(after.Enabled);
        Assert.Equal("corrupt-cipher!!!", after.HeadersProtectedJson);

        Assert.Throws<ArgumentException>(() => McpJsonImporter.Parse("""
            {"mcpServers":{"s":{"url":"https://example.invalid/mcp","headers":{"Authorization":"a","authorization":"b"}}}}
            """));

        var imported = McpJsonImporter.Parse("""
            {"mcpServers":{"s":{"url":"https://example.invalid/mcp","headers":{"X-Keep":"1","X-Null":null}}}}
            """);
        Assert.Single(imported[0].Headers);
        Assert.Equal("1", imported[0].Headers["x-keep"]);
    }

    [Fact]
    public void SettingsValidatesDefaultWorkingDirAndNormalizesWhitelistRemoval()
    {
        using var harness = new TestHarness();
        Assert.Throws<InvalidOperationException>(() => harness.Settings.SetDefaultWorkingDirectory(Path.GetPathRoot(harness.DataRoot)!));
        Assert.Throws<InvalidOperationException>(() => harness.Settings.SetDefaultWorkingDirectory(harness.DataRoot));
        Assert.Throws<InvalidOperationException>(() => harness.Settings.SetDefaultWorkingDirectory(Path.GetDirectoryName(harness.DataRoot)!));

        var extra = harness.Root.Child("wl-dir");
        Directory.CreateDirectory(extra);
        Assert.True(harness.Settings.AddWhitelistDirectory(extra));
        harness.Settings.RemoveWhitelistDirectory(extra + Path.DirectorySeparatorChar);
        Assert.Empty(harness.Settings.GetWhitelistDirectories());
    }

    [Fact]
    public async Task ProviderModelFetcherHandlesQueryUrlHttpErrorsAndMalformedJson()
    {
        using var queryHttp = new HttpClient(new StubHandler(req =>
        {
            Assert.Equal("https://proxy.example/v1/models?api-version=2025", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"id":"m1"},{"id":123},null]}""", Encoding.UTF8, "application/json"),
            };
        }));
        var models = await ProviderModelFetcher.FetchModelsAsync(ProviderKind.Anthropic, "https://proxy.example/v1?api-version=2025", "key", queryHttp);
        Assert.Equal(["m1"], models);

        using var bigErrHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(new string('x', ProviderProtocols.MaxModelListBytes + 100)),
        }));
        var err = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ProviderModelFetcher.FetchModelsAsync(ProviderKind.OpenAICompatible, "https://proxy.example/v1", "key", bigErrHttp));
        Assert.Contains("HTTP 500", err.Message);

        using var arrayHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[]", Encoding.UTF8, "application/json"),
        }));
        var empty = await ProviderModelFetcher.FetchModelsAsync(ProviderKind.OpenAICompatible, "https://proxy.example/v1", "key", arrayHttp);
        Assert.Empty(empty);
    }

    [Fact]
    public async Task SessionEngineHoldsResumeUntilAllPendingApprovalsDecided()
    {
        using var harness = new TestHarness();
        harness.Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-1", "k");
        var toolA = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(() => "A-ok", "op_a", "a"));
        var toolB = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(() => "B-ok", "op_b", "b"));
        var turnCount = 0;

        var engine = harness.CreateEngine(_ =>
        {
            var client = new ScriptedChatClient((messages, _, _) =>
            {
                turnCount++;
                if (messages.Any(m => m.Contents.OfType<FunctionResultContent>().Any()))
                {
                    return AsyncUpdates(new ChatResponseUpdate(ChatRole.Assistant, "done-both"));
                }

                return AsyncUpdates(new ChatResponseUpdate(ChatRole.Assistant, "paused"));
            });
            return client.AsHarnessAgent(new HarnessAgentOptions
            {
                Name = "Mock",
                ChatOptions = new ChatOptions { Tools = [toolA, toolB] },
                DisableFileMemory = true,
                DisableWebSearch = true,
                DisableTodoProvider = true,
                DisableAgentModeProvider = true,
                DisableAgentSkillsProvider = true,
                DisableOpenTelemetry = true,
            });
        });

        var conv = harness.Conversations.Create("Multi", AppMode.Work);
        await engine.RunTurnAsync(conv.Id, "init");
        Assert.Equal(1, turnCount);
        var snapshotJson = harness.Conversations.Get(conv.Id)!.SnapshotJson!;
        var assistant = harness.Conversations.AppendMessage(conv.Id, MessageRole.Assistant, MessageStatus.Streaming,
        [
            new MessageBlock { Kind = BlockKind.ApprovalRequest, RequestId = "req-a", CallId = "c1", ToolName = "op_a", Decision = "pending", Status = "pending" },
            new MessageBlock { Kind = BlockKind.ApprovalRequest, RequestId = "req-b", CallId = "c2", ToolName = "op_b", Decision = "pending", Status = "pending" },
        ]);
        var reqA = new ToolApprovalRequestContent("req-a", new FunctionCallContent("c1", "op_a", new Dictionary<string, object?>()));
        var reqB = new ToolApprovalRequestContent("req-b", new FunctionCallContent("c2", "op_b", new Dictionary<string, object?>()));
        var now = SqliteUtil.NowMs();
        harness.Conversations.PauseTurnForApproval(
            assistant with { Status = MessageStatus.WaitingApproval },
            snapshotJson,
            [
                new ApprovalEntry("id-a", conv.Id, assistant.Id, "req-a", "op_a", ToolRisk.Medium, "{}", System.Text.Json.JsonSerializer.Serialize(reqA, AIJsonUtilities.DefaultOptions), AppMode.Work, null, null, null, now, null),
                new ApprovalEntry("id-b", conv.Id, assistant.Id, "req-b", "op_b", ToolRisk.Medium, "{}", System.Text.Json.JsonSerializer.Serialize(reqB, AIJsonUtilities.DefaultOptions), AppMode.Work, null, null, null, now + 1, null),
            ],
            harness.Approvals);

        Assert.Equal(2, harness.Approvals.ListPending(conv.Id).Count);

        await engine.ResolveApprovalAsync(conv.Id, "req-a", ApprovalDecision.Approved, ApprovalScope.Once);
        Assert.Single(harness.Approvals.ListPending(conv.Id));
        Assert.Equal(1, turnCount);
        Assert.Equal(MessageStatus.WaitingApproval, harness.Conversations.GetMessages(conv.Id).Last().Status);

        await engine.ResolveApprovalAsync(conv.Id, "req-b", ApprovalDecision.Denied, ApprovalScope.Once, "no");
        Assert.Empty(harness.Approvals.ListPending(conv.Id));
        Assert.True(turnCount >= 2);
        var finalMsg = harness.Conversations.GetMessages(conv.Id).Last();
        Assert.Equal(MessageStatus.Complete, finalMsg.Status);
        Assert.Equal("approved", finalMsg.Blocks.Single(b => b.RequestId == "req-a").Decision);
        Assert.Equal("denied", finalMsg.Blocks.Single(b => b.RequestId == "req-b").Decision);
    }

    [Fact]
    public void ConversationSearchIgnoresJsonKeysAndMatchesCrossLineText()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Plain", AppMode.Daily);
        harness.Conversations.AppendMessage(conv.Id, MessageRole.Assistant, MessageStatus.Complete,
        [
            new MessageBlock { Kind = BlockKind.ToolCall, CallId = "c1", ToolName = "secret_tool_name", Status = "done" },
            new MessageBlock { Kind = BlockKind.Text, Text = "第一行内容\n第二行目标" },
        ]);

        Assert.Empty(harness.Conversations.Search("toolName"));
        Assert.Empty(harness.Conversations.Search("secret_tool_name"));
        Assert.Single(harness.Conversations.Search("第一行内容\n第二行目标"));
    }

    [Fact]
    public void CardCodecAndExporterHandleNullValuesAndEmptyArray()
    {
        var parsed = CardSpecCodec.TryParseAnswers("""{"answers":[null,{"id":"q1","question":"Q","type":"multi","values":null}]}""");
        Assert.Single(parsed);
        Assert.Empty(parsed[0].Values);

        var conv = new Conversation("c1", "Demo", AppMode.Daily, ConversationOrigin.Main, null, null, false, null, null, 0, 0);
        var msg = new MessageEntry("m1", "c1", 1, MessageRole.Assistant, MessageStatus.Complete,
        [
            new MessageBlock { Kind = BlockKind.Card, Text = "卡片", Decision = "answered", Result = """{"answers":[{"id":"q1","question":"Q","type":"multi","values":null}]}""" },
        ], null, 0);
        var md = SessionExporter.ToMarkdown(conv, [msg]);
        Assert.Contains("卡片", md);
    }

    [Fact]
    public void AttachmentStoreCountsAndCleansOrphanDirectoriesAndBackupReopens()
    {
        using var harness = new TestHarness();
        var valid = harness.Conversations.Create("Keep", AppMode.Daily);
        var orphanDir = AppPaths.ConversationAttachmentsDirectory(harness.DataRoot, "orphan-conv");
        Directory.CreateDirectory(orphanDir);
        File.WriteAllBytes(Path.Combine(orphanDir, "a.bin"), new byte[128]);

        var (count, bytes) = harness.Attachments.CountOrphanDirectories([valid.Id]);
        Assert.Equal(1, count);
        Assert.Equal(128, bytes);

        var (removed, freed) = harness.Attachments.CleanupOrphanDirectories([valid.Id]);
        Assert.Equal(1, removed);
        Assert.Equal(128, freed);
        Assert.False(Directory.Exists(orphanDir));

        var backupPath = harness.Root.Child("backup-check.db");
        harness.Database.BackupTo(backupPath);
        var reopened = new Database(backupPath);
        reopened.Initialize();
        using var conn = reopened.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM conversations";
        Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
    }

    [Fact]
    public void TelemetryHostIgnoresDisabledAndInvalidEndpoints()
    {
        using var harness = new TestHarness();
        using var telemetry = new TelemetryHost(harness.Settings);
        telemetry.TryStart();
        harness.Settings.Set(SettingKeys.OtelEnabled, true);
        harness.Settings.Set(SettingKeys.OtelEndpoint, "not-a-valid-url");
        telemetry.TryStart();
    }

    [Fact]
    public void SearchProviderParseResultsHandlesNonObjectJson()
    {
        using var arrayDoc = System.Text.Json.JsonDocument.Parse("[]");
        var tavily = SearchProviders.Find("tavily")!;
        Assert.Empty(tavily.ParseResults(arrayDoc.RootElement, 5));
        using var badBrave = System.Text.Json.JsonDocument.Parse("""{"web":123}""");
        var brave = SearchProviders.Find("brave")!;
        Assert.Empty(brave.ParseResults(badBrave.RootElement, 5));
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> AsyncUpdates(params ChatResponseUpdate[] items)
    {
        foreach (var item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
