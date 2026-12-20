using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class FileAndShellToolsTests
{
    private static AgentBuildContext Context(AgentTestHost host, string root) => new()
    {
        SessionId = "session-1",
        Mode = AgentMode.Work,
        Profile = host.Profile,
        ApiKey = "sk-test",
        WorkingRoot = root,
        DataRoot = host.Temp.Root,
        ToolPolicies = host.Policies,
        Data = host.Data,
        Sessions = host.Sessions,
        Clipboard = host.Clipboard,
        PathPolicy = new PathPolicy(root),
    };

    private static AIFunction Function(AgentTestHost host, string root, string name)
        => ToolFactory.Build(Context(host, root)).OfType<AIFunction>().Single(tool => tool.Name == name);

    private static async Task<string> Invoke(AgentTestHost host, string root, string name, params (string Key, object? Value)[] args)
    {
        var arguments = new AIFunctionArguments();
        foreach (var (key, value) in args)
        {
            arguments[key] = value;
        }

        var result = await Function(host, root, name).InvokeAsync(arguments);
        return result?.ToString() ?? "";
    }

    [Fact]
    public async Task FileToolsReadWriteSearchMoveDelete()
    {
        using var host = new AgentTestHost();
        var root = Path.Combine(host.Temp.Root, "work");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "hello world\nsecond line\n");
        await File.WriteAllBytesAsync(Path.Combine(root, "data.bin"), [0, 1, 2, 3]);

        var list = await Invoke(host, root, "list_dir");
        Assert.Contains("目录：" + root, list);
        Assert.Contains("[目录] sub/", list);
        Assert.Contains("[文件] a.txt", list);

        var read = await Invoke(host, root, "read_file", ("path", "a.txt"), ("offset", 2), ("limit", 1));
        Assert.Contains("second line", read);
        Assert.DoesNotContain("hello world", read);
        Assert.Contains("2:", read);

        var binary = await Invoke(host, root, "read_file", ("path", "data.bin"));
        Assert.Contains("二进制", binary);

        var write = await Invoke(host, root, "write_file", ("path", "sub/new.txt"), ("content", "第一行\n第二行"));
        Assert.Contains("已写入", write);
        Assert.Equal("第一行\n第二行", await File.ReadAllTextAsync(Path.Combine(root, "sub", "new.txt")));

        var replace = await Invoke(host, root, "replace_in_file", ("path", "sub/new.txt"), ("oldText", "第一行"), ("newText", "首行"));
        Assert.Contains("已替换 1 处", replace);
        Assert.Equal("首行\n第二行", await File.ReadAllTextAsync(Path.Combine(root, "sub", "new.txt")));

        var glob = await Invoke(host, root, "glob", ("pattern", "**/*.txt"));
        Assert.Contains("a.txt", glob);
        Assert.Contains("sub/new.txt", glob);
        Assert.DoesNotContain("data.bin", glob);

        var grep = await Invoke(host, root, "grep", ("pattern", "首行"), ("include", "*.txt"));
        Assert.Contains("sub/new.txt:1:", grep);

        var move = await Invoke(host, root, "move_path", ("from", "sub/new.txt"), ("to", "moved.txt"));
        Assert.Contains("已移动", move);
        Assert.True(File.Exists(Path.Combine(root, "moved.txt")));
        Assert.False(File.Exists(Path.Combine(root, "sub", "new.txt")));

        var delete = await Invoke(host, root, "delete_path", ("path", "moved.txt"));
        Assert.Contains("已删除文件", delete);
        Assert.False(File.Exists(Path.Combine(root, "moved.txt")));

        var protect = await Invoke(host, root, "delete_path", ("path", "."));
        Assert.Contains("不能删除", protect);
        Assert.True(Directory.Exists(root));
    }

    [Fact]
    public async Task ShellRunsInRootWithUtf8AndKillsOnTimeout()
    {
        using var host = new AgentTestHost();
        var root = Path.Combine(host.Temp.Root, "work");
        Directory.CreateDirectory(root);
        host.Policies.SetOverride("run_shell", ToolPolicyKind.Allow);

        var output = await Invoke(host, root, "run_shell", ("command", "Write-Output '工作区-ok'; (Get-Location).Path"));
        Assert.Contains("退出码：0", output);
        Assert.Contains("工作区-ok", output);
        Assert.Contains(root, output);

        var timed = await Invoke(host, root, "run_shell", ("command", "Start-Sleep -Seconds 15"), ("timeoutSeconds", 1));
        Assert.Contains("超时", timed);
    }

    [Fact]
    public async Task WebFetchRejectsNonHttpAndConvertsHtml()
    {
        using var host = new AgentTestHost();
        var root = Path.Combine(host.Temp.Root, "work");
        Directory.CreateDirectory(root);
        var result = await Invoke(host, root, "web_fetch", ("url", "file:///C:/Windows/win.ini"));
        Assert.Contains("只支持 http/https", result);
        Assert.Equal("标题 Hello", WebToolSet.HtmlToText("<html><head><style>x{}</style><script>alert(1)</script></head><body><h1>标题</h1><p>Hello</p></body></html>"));
        Assert.DoesNotContain("alert", WebToolSet.HtmlToText("<script>alert(1)</script><p>Hello</p>"));
    }

    [Fact]
    public async Task WebFetchBlocksLoopbackByDefaultAndAllowsWhenExplicit()
    {
        using var host = new AgentTestHost();
        var root = Path.Combine(host.Temp.Root, "work");
        Directory.CreateDirectory(root);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var server = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                while (await reader.ReadLineAsync(cts.Token) is { Length: > 0 })
                {
                }

                var body = Encoding.UTF8.GetBytes("<html><head><title>本地页</title></head><body><h1>抓取成功</h1><p>LOCAL-HTTP-OK</p></body></html>");
                var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, cts.Token);
                await stream.WriteAsync(body, cts.Token);
                await stream.FlushAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (SocketException)
            {
            }
        });

        try
        {
            var blocked = await Invoke(host, root, "web_fetch", ("url", $"http://127.0.0.1:{port}/local"));
            Assert.Contains("已阻止访问非公网地址", blocked);

            var allowed = await new WebToolSet(allowPrivateNetwork: true).WebFetch($"http://127.0.0.1:{port}/local");
            Assert.Contains("状态码：200 OK", allowed);
            Assert.Contains("本地页", allowed);
            Assert.Contains("LOCAL-HTTP-OK", allowed);
        }
        finally
        {
            await cts.CancelAsync();
            listener.Stop();
            await server;
        }
    }
}
