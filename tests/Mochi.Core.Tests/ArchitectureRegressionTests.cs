using System.Net;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Mochi.Core.Diagnostics;
using Mochi.Core.Domain;
using Mochi.Core.Mcp;
using Mochi.Core.Providers;
using Mochi.Core.Security;
using Mochi.Core.Sessions;
using Mochi.Core.Storage;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public sealed class ArchitectureRegressionTests
{
    [Fact]
    public void RollingFileLoggerProviderWritesLogLines()
    {
        using var root = new TempDir();
        var logPath = AppPaths.LogFilePath(root.Path);
        using (var provider = new RollingFileLoggerProvider(logPath))
        {
            var logger = provider.CreateLogger("Mochi.Test");
            logger.LogInformation("hello {Value}", 42);
            logger.LogWarning(new InvalidOperationException("boom"), "warn-msg");
        }

        Assert.True(File.Exists(logPath));
        var content = File.ReadAllText(logPath, Encoding.UTF8);
        Assert.Contains("hello 42", content);
        Assert.Contains("warn-msg", content);
        Assert.Contains("boom", content);
    }

    [Fact]
    public void AppEventBusTypedSubscribeIsolatesErrorsAndUnsubscribes()
    {
        var bus = new AppEventBus();
        var hits = new List<string>();
        using var sub1 = bus.Subscribe<DataChangedEvent>(_ => throw new InvalidOperationException("subscriber error"));
        using var sub2 = bus.Subscribe<DataChangedEvent>(ev => hits.Add(ev.Kind));
        using var sub3 = bus.Subscribe<ConversationDeletedEvent>(_ => hits.Add("wrong-type"));

        bus.Publish(new DataChangedEvent("captures"));
        Assert.Equal(["captures"], hits);

        sub2.Dispose();
        bus.Publish(new DataChangedEvent("notes"));
        Assert.Equal(["captures"], hits);
    }

    [Fact]
    public void ProviderRepositorySetDefaultValidatesAndDeletePromotesOldest()
    {
        using var harness = new TestHarness();
        Assert.Throws<InvalidOperationException>(() => harness.Providers.SetDefault("nonexistent-id"));

        var p1 = harness.Providers.Add("P1", ProviderKind.OpenAICompatible, "https://a.invalid/v1", "m1", "k1");
        var p2 = harness.Providers.Add("P2", ProviderKind.OpenAICompatible, "https://b.invalid/v1", "m2", "k2");
        using (var conn = harness.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE providers SET created_at = 1000 WHERE id = $p1; UPDATE providers SET created_at = 2000 WHERE id = $p2;";
            cmd.Parameters.AddWithValue("$p1", p1.Id);
            cmd.Parameters.AddWithValue("$p2", p2.Id);
            cmd.ExecuteNonQuery();
        }

        harness.Providers.SetDefault(p2.Id);

        harness.Providers.Delete(p2.Id);
        Assert.Equal(p1.Id, harness.Providers.GetDefault()?.Id);
    }

    [Fact]
    public void SettingsRepositoryBlocksDataRootAndAncestorsOrDescendantsFromWhitelist()
    {
        using var harness = new TestHarness();
        var child = Path.Combine(harness.DataRoot, "sub");
        Directory.CreateDirectory(child);
        var parent = Path.GetDirectoryName(harness.DataRoot)!;

        Assert.Throws<InvalidOperationException>(() => harness.Settings.AddWhitelistDirectory(harness.DataRoot));
        Assert.Throws<InvalidOperationException>(() => harness.Settings.AddWhitelistDirectory(child));
        Assert.Throws<InvalidOperationException>(() => harness.Settings.AddWhitelistDirectory(parent));
    }

    [Fact]
    public void CaptureRepositoryListByLocalDayMatchesExactDayBounds()
    {
        using var harness = new TestHarness();
        var day = new DateTime(2026, 12, 20);
        var startMs = SqliteUtil.StartOfLocalDayMs(day);
        var endMs = SqliteUtil.EndOfLocalDayMs(day);
        var nextStartMs = SqliteUtil.StartOfLocalDayMs(day.AddDays(1));

        using (var conn = harness.Database.Open())
        {
            InsertCapture(conn, "c-before", "before", startMs - 1);
            InsertCapture(conn, "c-start", "at-start", startMs);
            InsertCapture(conn, "c-end", "at-end", endMs);
            InsertCapture(conn, "c-next", "next-day", nextStartMs);
        }

        var found = harness.Captures.ListByLocalDay(day).Select(c => c.Text).ToList();
        Assert.Contains("at-start", found);
        Assert.Contains("at-end", found);
        Assert.DoesNotContain("before", found);
        Assert.DoesNotContain("next-day", found);
    }

    [Fact]
    public void McpRepositoryImportManyRollsBackTransactionOnConflict()
    {
        using var harness = new TestHarness();
        harness.McpServers.Add("existing", "stdio", "node", ["a.js"], null, null, null, true, []);

        var batch = new List<McpImportEntry>
        {
            new("new-one", "stdio", "node", ["b.js"], null, new Dictionary<string, string>(), new Dictionary<string, string>(), true, []),
            new("existing", "stdio", "node", ["dup.js"], null, new Dictionary<string, string>(), new Dictionary<string, string>(), true, []),
        };

        Assert.ThrowsAny<Exception>(() => harness.McpServers.ImportMany(batch));
        Assert.Single(harness.McpServers.List());
    }

    [Fact]
    public void FileToolsReplaceInFilePreservesUtf8BomAndUtf16LeEncoding()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Encoding", AppMode.Work);
        var files = new FileTools(harness.CreateBuildContext(conv.Id, AppMode.Work));

        var utf8BomPath = Path.Combine(harness.WorkRoot, "bom.txt");
        File.WriteAllText(utf8BomPath, "alpha beta", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.Contains("已更新", files.ReplaceInFile("bom.txt", "alpha", "gamma"));
        var utf8Bytes = File.ReadAllBytes(utf8BomPath);
        Assert.True(utf8Bytes.Length >= 3 && utf8Bytes[0] == 0xEF && utf8Bytes[1] == 0xBB && utf8Bytes[2] == 0xBF);
        Assert.Contains("gamma beta", Encoding.UTF8.GetString(utf8Bytes));

        var utf16Path = Path.Combine(harness.WorkRoot, "u16.txt");
        File.WriteAllText(utf16Path, "hello 世界", new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        Assert.Contains("已更新", files.ReplaceInFile("u16.txt", "hello", "你好"));
        var utf16Bytes = File.ReadAllBytes(utf16Path);
        Assert.True(utf16Bytes.Length >= 2 && utf16Bytes[0] == 0xFF && utf16Bytes[1] == 0xFE);
        Assert.Contains("你好 世界", Encoding.Unicode.GetString(utf16Bytes));
    }

    [Fact]
    public void PromptComposerRejectsStoredPathOutsideAttachmentsRoot()
    {
        using var harness = new TestHarness();
        var secretPath = harness.Root.Child("outside-secret.txt");
        File.WriteAllText(secretPath, "TOP_SECRET_VALUE");

        var composer = new PromptComposer(harness.DataRoot, harness.Captures, harness.Notes, harness.Todos, harness.Conversations);
        var guard = new PathGuard(harness.WorkRoot);
        var msg = composer.BuildUserChatMessage(
            "看看附件",
            [],
            [new AttachmentInput("att1", "evil.txt", "text/plain", secretPath)],
            guard);

        var combined = string.Join("\n", msg.Contents.OfType<TextContent>().Select(t => t.Text));
        Assert.DoesNotContain("TOP_SECRET_VALUE", combined);
    }

    [Fact]
    public async Task ProviderModelFetcherGeminiHonorsCustomBaseUrl()
    {
        string? seenUrl = null;
        using var http = new HttpClient(new StubHandler(req =>
        {
            seenUrl = req.RequestUri!.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"models":[{"name":"models/gemini-custom","supportedGenerationMethods":["generateContent"]}]}""", Encoding.UTF8, "application/json"),
            };
        }));

        var models = await ProviderModelFetcher.FetchModelsAsync(ProviderKind.Gemini, "https://gemini-proxy.example", "g-key", http);
        Assert.Equal("https://gemini-proxy.example/v1beta/models", seenUrl);
        Assert.Equal(["gemini-custom"], models);
    }

    [Fact]
    public async Task WebSearchClientRejectsUnknownProvider()
    {
        var secrets = new SecretBox();
        var client = new WebSearchClient(new SearchConfig { Provider = "unknown-engine", ApiKeyProtected = secrets.Protect("k"), Enabled = true }, secrets);
        var result = await client.SearchAsync("test");
        Assert.StartsWith("错误：", result);
    }

    [Fact]
    public async Task CardAnswerRejectsMissingRequiredQuestionAndForkRemapsAttachments()
    {
        using var harness = new TestHarness();
        harness.Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-1", "k");
        var cardRequested = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var capturedConvId = "";

        var specJson = CardSpecCodec.Serialize(new CardSpec
        {
            Title = "必填测试",
            Questions =
            [
                new CardQuestion
                {
                    Id = "q_req",
                    Question = "选一项",
                    Type = "single",
                    Required = true,
                    Options = [new CardOption { Label = "A" }, new CardOption { Label = "B" }],
                },
            ],
        });

        var engine = harness.CreateEngine(ctx =>
        {
            var cardTool = AIFunctionFactory.Create(async (CancellationToken ct) =>
            {
                cardRequested.TrySetResult(capturedConvId);
                return await ctx.RequestCardAsync!("必填测试", specJson, ct);
            }, "ask_card", "ask");

            var client = new ScriptedChatClient((messages, _, _) =>
            {
                if (messages.Any(m => m.Contents.OfType<FunctionResultContent>().Any()))
                {
                    return SingleUpdate("已收到回答");
                }

                return SingleUpdate(new FunctionCallContent("fc1", "ask_card", new Dictionary<string, object?>()));
            });

            return client.AsHarnessAgent(new HarnessAgentOptions
            {
                Name = "Mock",
                ChatOptions = new ChatOptions { Tools = [cardTool] },
                DisableFileMemory = true,
                DisableWebSearch = true,
                DisableTodoProvider = true,
                DisableAgentModeProvider = true,
                DisableAgentSkillsProvider = true,
                DisableOpenTelemetry = true,
            });
        });

        var conv = harness.Conversations.Create("CardRace", AppMode.Daily);
        capturedConvId = conv.Id;
        var cardPersisted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cardSub = harness.Events.Subscribe<MessageUpsertedEvent>(ev =>
        {
            if (ev.Message.ConversationId == conv.Id)
            {
                var req = ev.Message.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Card && b.Decision == "pending")?.RequestId;
                if (!string.IsNullOrEmpty(req))
                {
                    cardPersisted.TrySetResult(req);
                }
            }
        });
        var sample = harness.Root.Child("note.txt");
        File.WriteAllText(sample, "attachment data");
        var att = await harness.Attachments.SaveFileAsync(conv.Id, sample);

        var turnTask = engine.RunTurnAsync(conv.Id, "开始", attachments: [att]);
        await cardRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var requestId = await cardPersisted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(requestId);
        await Assert.ThrowsAsync<ArgumentException>(() => engine.AnswerCardAsync(conv.Id, requestId, """{"answers":[]}"""));
        await engine.AnswerCardAsync(conv.Id, requestId, """{"answers":[{"id":"q_req","question":"选一项","type":"single","values":["A"]}]}""");
        await turnTask;

        var finalAssistant = harness.Conversations.GetMessages(conv.Id).Last();
        Assert.Equal(MessageStatus.Complete, finalAssistant.Status);

        var fork = await engine.ForkFromUserMessageAsync(conv.Id, 1);
        var forkAtt = harness.Conversations.GetMessages(fork.Id)[0].Blocks.First(b => b.Kind == BlockKind.Attachment);
        Assert.Contains(fork.Id, forkAtt.StoredPath);
        Assert.True(File.Exists(forkAtt.StoredPath));
    }

    private static void InsertCapture(Microsoft.Data.Sqlite.SqliteConnection conn, string id, string text, long createdAt)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO captures (id, text, source, tags, created_at, updated_at) VALUES ($id, $text, 'manual', '', $ts, $ts)";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$text", text);
        cmd.Parameters.AddWithValue("$ts", createdAt);
        cmd.ExecuteNonQuery();
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> SingleUpdate(object content)
    {
        await Task.Yield();
        if (content is string text)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
        }
        else if (content is AIContent aiContent)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, [aiContent]);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
