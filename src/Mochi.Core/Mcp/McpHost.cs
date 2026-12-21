using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage.Repositories;
using ModelContextProtocol.Client;

namespace Mochi.Core.Mcp;

public sealed class McpHost(ILogger<McpHost>? logger = null) : IAsyncDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DeferredDisposeDelay = TimeSpan.FromSeconds(10);
    private const int MaxConcurrentConnects = 4;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly List<Task> _pendingDisposals = [];
    private readonly object _disposalLock = new();
    private List<McpClient> _clients = [];
    private IReadOnlyList<AIFunction> _tools = [];
    private HashSet<string> _autoAllow = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _errors = [];
    private volatile bool _disposed;

    public IReadOnlyList<AIFunction> Tools => Volatile.Read(ref _tools);
    public IReadOnlySet<string> AutoAllowTools => Volatile.Read(ref _autoAllow);
    public IReadOnlyList<string> Errors => Volatile.Read(ref _errors);

    public async Task RefreshAsync(IEnumerable<McpConnectionConfig> configs, CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            var enabled = configs.Where(item => item.Enabled).ToList();
            using var concurrency = new SemaphoreSlim(MaxConcurrentConnects, MaxConcurrentConnects);
            var createdClients = new ConcurrentBag<McpClient>();
            var committed = false;
            try
            {
                var results = await Task.WhenAll(enabled.Select(async config =>
                {
                    await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var result = await ConnectSingleAsync(config, cancellationToken).ConfigureAwait(false);
                        if (result.Client is not null)
                        {
                            createdClients.Add(result.Client);
                        }

                        return result;
                    }
                    finally
                    {
                        concurrency.Release();
                    }
                })).ConfigureAwait(false);

                var newClients = new List<McpClient>();
                var newTools = new List<AIFunction>();
                var usedNames = new HashSet<string>(StringComparer.Ordinal);
                var newAutoAllow = new HashSet<string>(StringComparer.Ordinal);
                var newErrors = new List<string>();

                foreach (var result in results)
                {
                    newErrors.AddRange(result.Errors);
                    if (result.Client is not null)
                    {
                        newClients.Add(result.Client);
                    }

                    foreach (var (rawTool, nameCandidate, isAutoAllow) in result.Tools)
                    {
                        var uniqueName = MakeUniqueName(nameCandidate, usedNames);
                        var renamed = rawTool.WithName(uniqueName).WithDescription($"[{result.ServerName}] " + (rawTool.Description ?? rawTool.Name));
                        newTools.Add(renamed);
                        if (isAutoAllow)
                        {
                            newAutoAllow.Add(uniqueName);
                        }
                    }
                }

                var oldClients = _clients;
                _clients = newClients;
                Volatile.Write(ref _tools, newTools);
                Volatile.Write(ref _autoAllow, newAutoAllow);
                Volatile.Write(ref _errors, newErrors);
                committed = true;

                if (oldClients.Count > 0)
                {
                    ScheduleDeferredDispose(oldClients);
                }
            }
            finally
            {
                if (!committed && !createdClients.IsEmpty)
                {
                    await DisposeListAsync([.. createdClients]).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ServerConnectResult> ConnectSingleAsync(McpConnectionConfig config, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (config.Warnings is { Count: > 0 })
        {
            foreach (var warning in config.Warnings)
            {
                errors.Add($"{config.Name}：{warning}");
            }
        }

        McpClient? client = null;
        try
        {
            using var serverTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            serverTimeout.CancelAfter(ConnectTimeout);
            client = await McpClient.CreateAsync(CreateTransport(config), new McpClientOptions(), null, serverTimeout.Token).ConfigureAwait(false);
            var serverTools = await client.ListToolsAsync(cancellationToken: serverTimeout.Token).ConfigureAwait(false);
            var prefix = $"mcp__{Sanitize(config.Name)}__";
            var toolItems = new List<(McpClientTool Tool, string Name, bool AutoAllow)>(serverTools.Count);
            foreach (var tool in serverTools)
            {
                var name = prefix + Sanitize(tool.Name);
                var autoAllow = config.AutoAllowTools.Contains(tool.Name) || config.AutoAllowTools.Contains(name);
                toolItems.Add((tool, name, autoAllow));
            }

            var connected = client;
            client = null;
            return new ServerConnectResult(config.Name, connected, toolItems, errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (client is not null)
            {
                await SafeDisposeClientAsync(client).ConfigureAwait(false);
            }

            throw;
        }
        catch (Exception ex)
        {
            if (client is not null)
            {
                await SafeDisposeClientAsync(client).ConfigureAwait(false);
            }

            logger?.LogWarning(ex, "连接 MCP 服务 {ServerName} 失败。", config.Name);
            errors.Add($"{config.Name}：{ex.Message}");
            return new ServerConnectResult(config.Name, null, [], errors);
        }
    }

    public async Task RefreshAsync(McpRepository repository, CancellationToken cancellationToken = default)
    {
        var configs = repository.List().Select(repository.Resolve).ToList();
        await RefreshAsync(configs, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var oldClients = _clients;
            _clients = [];
            Volatile.Write(ref _tools, []);
            Volatile.Write(ref _autoAllow, new HashSet<string>(StringComparer.Ordinal));
            await DisposeListAsync(oldClients).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        Task[] pending;
        lock (_disposalLock)
        {
            pending = [.. _pendingDisposals];
            _pendingDisposals.Clear();
        }

        if (pending.Length > 0)
        {
            await Task.WhenAll(pending).ConfigureAwait(false);
        }

        _disposeCts.Dispose();
    }

    private void ScheduleDeferredDispose(List<McpClient> oldClients)
    {
        var token = _disposeCts.Token;
        var task = Task.Run(async () =>
        {
            if (!_disposed)
            {
                try
                {
                    await Task.Delay(DeferredDisposeDelay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            await DisposeListAsync(oldClients).ConfigureAwait(false);
        });
        lock (_disposalLock)
        {
            _pendingDisposals.RemoveAll(t => t.IsCompleted);
            _pendingDisposals.Add(task);
        }
    }

    private static string MakeUniqueName(string candidate, HashSet<string> used)
    {
        if (used.Add(candidate))
        {
            return candidate;
        }

        var suffix = 2;
        while (!used.Add($"{candidate}_{suffix}"))
        {
            suffix++;
        }

        return $"{candidate}_{suffix}";
    }

    public static string Sanitize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_');
        }

        return builder.Length == 0 ? "server" : builder.ToString();
    }

    private static IClientTransport CreateTransport(McpConnectionConfig config)
    {
        if (config.Transport == "stdio")
        {
            if (string.IsNullOrWhiteSpace(config.Command))
            {
                throw new InvalidOperationException("stdio 类型的 MCP 服务缺少启动命令。");
            }

            return new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = config.Name,
                Command = config.Command,
                InheritEnvironmentVariables = true,
                Arguments = config.Args.ToList(),
                EnvironmentVariables = config.Env.ToDictionary(pair => pair.Key, pair => (string?)pair.Value),
            });
        }

        if (!NetworkGuard.IsHttpOrHttps(config.Url, out var uri) || uri is null)
        {
            throw new InvalidOperationException("HTTP 类型的 MCP 服务缺少有效的 http 或 https 地址。");
        }

        return new HttpClientTransport(new HttpClientTransportOptions
        {
            Name = config.Name,
            Endpoint = uri,
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = config.Headers.ToDictionary(pair => pair.Key, pair => pair.Value),
        });
    }

    private async Task DisposeListAsync(List<McpClient> clients)
    {
        foreach (var client in clients)
        {
            await SafeDisposeClientAsync(client).ConfigureAwait(false);
        }

        clients.Clear();
    }

    private async Task SafeDisposeClientAsync(McpClient client)
    {
        try
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "释放 MCP 客户端连接失败。");
        }
    }

    private sealed record ServerConnectResult(
        string ServerName,
        McpClient? Client,
        List<(McpClientTool Tool, string Name, bool AutoAllow)> Tools,
        List<string> Errors);
}
