using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage.Repositories;
using ModelContextProtocol.Client;

namespace Mochi.Core.Tools;

public sealed class McpHost : IAsyncDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<McpClient> _clients = [];
    private IReadOnlyList<AIFunction> _tools = [];
    private HashSet<string> _autoAllow = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _errors = [];

    public IReadOnlyList<AIFunction> Tools => Volatile.Read(ref _tools);
    public IReadOnlySet<string> AutoAllowTools => Volatile.Read(ref _autoAllow);
    public IReadOnlyList<string> Errors => Volatile.Read(ref _errors);

    public async Task RefreshAsync(IEnumerable<McpConnectionConfig> configs, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var newClients = new List<McpClient>();
            var newTools = new List<AIFunction>();
            var newAutoAllow = new HashSet<string>(StringComparer.Ordinal);
            var newErrors = new List<string>();

            foreach (var config in configs.Where(item => item.Enabled))
            {
                if (config.Warnings is { Count: > 0 })
                {
                    foreach (var warning in config.Warnings)
                    {
                        newErrors.Add($"{config.Name}：{warning}");
                    }
                }

                McpClient? client = null;
                try
                {
                    using var serverTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    serverTimeout.CancelAfter(ConnectTimeout);
                    client = await McpClient.CreateAsync(CreateTransport(config), new McpClientOptions(), null, serverTimeout.Token).ConfigureAwait(false);
                    var serverTools = await client.ListToolsAsync(cancellationToken: serverTimeout.Token).ConfigureAwait(false);
                    newClients.Add(client);
                    client = null;

                    var prefix = $"mcp__{Sanitize(config.Name)}__";
                    foreach (var tool in serverTools)
                    {
                        var name = prefix + Sanitize(tool.Name);
                        var renamed = tool.WithName(name).WithDescription($"[{config.Name}] " + (tool.Description ?? tool.Name));
                        newTools.Add(renamed);
                        if (config.AutoAllowTools.Contains(tool.Name) || config.AutoAllowTools.Contains(name))
                        {
                            newAutoAllow.Add(name);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    if (client is not null)
                    {
                        await SafeDisposeClientAsync(client).ConfigureAwait(false);
                    }

                    await DisposeListAsync(newClients).ConfigureAwait(false);
                    throw;
                }
                catch (Exception ex)
                {
                    if (client is not null)
                    {
                        await SafeDisposeClientAsync(client).ConfigureAwait(false);
                    }

                    newErrors.Add($"{config.Name}：{ex.Message}");
                }
            }

            var oldClients = _clients;
            _clients = newClients;
            Volatile.Write(ref _tools, newTools);
            Volatile.Write(ref _autoAllow, newAutoAllow);
            Volatile.Write(ref _errors, newErrors);

            await DisposeListAsync(oldClients).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RefreshAsync(McpRepository repository, CancellationToken cancellationToken = default)
    {
        var configs = repository.List().Select(repository.Resolve).ToList();
        await RefreshAsync(configs, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        var acquired = await _gate.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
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
            if (acquired)
            {
                _gate.Release();
            }
        }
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

    private static async Task DisposeListAsync(List<McpClient> clients)
    {
        foreach (var client in clients)
        {
            await SafeDisposeClientAsync(client).ConfigureAwait(false);
        }

        clients.Clear();
    }

    private static async Task SafeDisposeClientAsync(McpClient client)
    {
        try
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }
}
