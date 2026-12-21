using System.Net;
using System.Net.Sockets;
using System.Text;
using Mochi.Core.Domain;
using Mochi.Core.Tools;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tests;

public sealed class ToolsTests
{
    [Fact]
    public void FileToolsHandleCrudProtectionAndAmbiguousReplace()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Files", AppMode.Work);
        var ctx = harness.CreateBuildContext(conv.Id, AppMode.Work);
        var files = new FileTools(ctx);

        Assert.Contains("已写入", files.WriteFile("src/hello.txt", "line1\nhello world\nhello world\n"));
        Assert.Contains("hello.txt", files.Glob("**/*.txt"));
        Assert.Contains("hello world", files.Grep("hello"));
        Assert.Contains("1: line1", files.ReadFile("src/hello.txt"));
        Assert.Contains("多次", files.ReplaceInFile("src/hello.txt", "hello world", "updated"));
        Assert.Contains("已更新", files.ReplaceInFile("src/hello.txt", "line1", "header"));
        Assert.Contains("已移动", files.MovePath("src/hello.txt", "src/moved.txt"));
        Assert.Contains("不能删除", files.DeletePath("."));
        Assert.Contains("已删除", files.DeletePath("src/moved.txt"));
    }

    [Fact]
    public async Task ShellToolsExecuteUtf8AndCancelGracefully()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Shell", AppMode.Work);
        var shell = new ShellTools(harness.CreateBuildContext(conv.Id, AppMode.Work));

        var ok = await shell.RunShell("Write-Output '你好Mochi'", timeoutSeconds: 45);
        Assert.Contains("退出码：0", ok);
        Assert.Contains("你好Mochi", ok);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        var canceled = await shell.RunShell("Start-Sleep -Seconds 30", timeoutSeconds: 60, cts.Token);
        Assert.Contains("取消", canceled);
    }

    [Fact]
    public async Task GitToolsValidateBranchesAndInspectRepo()
    {
        Assert.NotNull(GitTools.ValidateBranch("-bad"));
        Assert.NotNull(GitTools.ValidateBranch("a..b"));
        Assert.NotNull(GitTools.ValidateBranch("feat.lock"));
        Assert.Null(GitTools.ValidateBranch("feat/new-ui"));

        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Git", AppMode.Work);
        var git = new GitTools(harness.CreateBuildContext(conv.Id, AppMode.Work));

        await ProcessExecutor.RunAsync("git", ["init"], harness.WorkRoot, TimeSpan.FromSeconds(15));
        await ProcessExecutor.RunAsync("git", ["config", "user.email", "test@example.com"], harness.WorkRoot, TimeSpan.FromSeconds(15));
        await ProcessExecutor.RunAsync("git", ["config", "user.name", "Mochi Test"], harness.WorkRoot, TimeSpan.FromSeconds(15));
        File.WriteAllText(Path.Combine(harness.WorkRoot, "a.txt"), "hello" + Environment.NewLine);

        Assert.Contains("a.txt", await git.GitStatus());
        Assert.Contains("退出码：0", await git.GitAdd("a.txt"));
        Assert.Contains("退出码：0", await git.GitCommit("init commit"));
        Assert.Contains("init commit", await git.GitLog(5));
    }

    [Fact]
    public async Task InternalDataToolsOperateOnRepositoriesAndValidateShowCard()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Data", AppMode.Daily);
        var dataChanged = new List<string>();
        var ctx = harness.CreateBuildContext(conv.Id, AppMode.Daily, requestCard: (_, json, _) => Task.FromResult(json));
        var tools = new InternalDataTools(new Mochi.Core.Sessions.AgentBuildContext
        {
            ConversationId = ctx.ConversationId,
            Mode = ctx.Mode,
            Profile = ctx.Profile,
            ApiKey = ctx.ApiKey,
            PathGuard = ctx.PathGuard,
            ToolPolicies = ctx.ToolPolicies,
            EnabledToolGroups = ctx.EnabledToolGroups,
            Captures = ctx.Captures,
            Notes = ctx.Notes,
            Todos = ctx.Todos,
            Conversations = ctx.Conversations,
            Clipboard = ctx.Clipboard,
            Secrets = ctx.Secrets,
            RequestCardAsync = ctx.RequestCardAsync,
            NotifyDataChanged = kind => dataChanged.Add(kind),
        });

        Assert.Contains("已新增速记", tools.CapturesCreate("买牛奶", "生活"));
        Assert.Contains("已创建笔记", tools.NotesCreate("读书笔记", "第一章摘要"));
        Assert.Contains("已创建待办", tools.TodosCreate("交报告", "周五前", "2026-12-25"));
        Assert.Contains("买牛奶", tools.MochiSearch("牛奶"));
        Assert.Equal(["captures", "notes", "todos"], dataChanged);

        var badCard = await tools.ShowCard("bad", []);
        Assert.StartsWith("错误：", badCard);
        var goodCard = await tools.ShowCard("选一个", [new CardQuestion { Question = "选方案", Type = "single", Options = [new CardOption { Label = "A" }, new CardOption { Label = "B" }] }]);
        Assert.Contains("选方案", goodCard);
    }

    [Fact]
    public async Task WebToolsBlockLoopbackByDefaultAndAllowWhenRequested()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync(serverCts.Token);
                await using var stream = client.GetStream();
                var buffer = new byte[1024];
                _ = await stream.ReadAsync(buffer, serverCts.Token);
                var response = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 27\r\nConnection: close\r\n\r\n<html><body>Hi!</body></html>");
                await stream.WriteAsync(response, serverCts.Token);
            }
            catch (OperationCanceledException)
            {
            }
        });

        var url = $"http://127.0.0.1:{port}/";
        var safeWeb = new WebTools(allowPrivateNetwork: false);
        var blocked = await safeWeb.WebFetch(url, cancellationToken: serverCts.Token);
        Assert.Contains("错误：", blocked);

        var allowedWeb = new WebTools(allowPrivateNetwork: true);
        var allowed = await allowedWeb.WebFetch(url, cancellationToken: serverCts.Token);
        Assert.Contains("200 OK", allowed);
        Assert.Contains("Hi!", allowed);

        await serverTask;
    }
}
