using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using ModelContextProtocol.Client;

namespace Mochi.Core.Tools;

public sealed class McpManager : IAsyncDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<McpClient> _clients = [];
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
            Volatile.Write(ref _tools, []);
            Volatile.Write(ref _autoAllow, new HashSet<string>(StringComparer.Ordinal));
            await DisposeClientsAsync().ConfigureAwait(false);

            var tools = new List<AIFunction>();
            var autoAllow = new HashSet<string>(StringComparer.Ordinal);
            var errors = new List<string>();
            foreach (var config in configs.Where(item => item.Enabled))
            {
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
                    _clients.Add(client);
                    client = null;

                    var prefix = $"mcp__{Sanitize(config.Name)}__";
                    foreach (var tool in serverTools)
                    {
                        var name = prefix + Sanitize(tool.Name);
                        var renamed = tool.WithName(name).WithDescription($"[{config.Name}] " + (tool.Description ?? tool.Name));
                        tools.Add(renamed);
                        if (config.AutoAllowTools.Contains(tool.Name) || config.AutoAllowTools.Contains(name))
                        {
                            autoAllow.Add(name);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    if (client is not null)
                    {
                        await SafeDisposeClientAsync(client).ConfigureAwait(false);
                    }

                    throw;
                }
                catch (Exception exception)
                {
                    if (client is not null)
                    {
                        await SafeDisposeClientAsync(client).ConfigureAwait(false);
                    }

                    errors.Add($"{config.Name}：{exception.Message}");
                }
            }

            Volatile.Write(ref _tools, tools);
            Volatile.Write(ref _autoAllow, autoAllow);
            Volatile.Write(ref _errors, errors);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RefreshAsync(McpServerStore store, CancellationToken cancellationToken = default)
    {
        var configs = store.List().Select(store.Resolve).ToList();
        await RefreshAsync(configs, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        var acquired = await _gate.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        try
        {
            Volatile.Write(ref _tools, []);
            Volatile.Write(ref _autoAllow, new HashSet<string>(StringComparer.Ordinal));
            await DisposeClientsAsync().ConfigureAwait(false);
        }
        finally
        {
            if (acquired)
            {
                _gate.Release();
            }
        }
    }

    private async Task DisposeClientsAsync()
    {
        List<McpClient> snapshot;
        snapshot = _clients.ToList();
        _clients.Clear();
        foreach (var client in snapshot)
        {
            await SafeDisposeClientAsync(client).ConfigureAwait(false);
        }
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

    private static IClientTransport CreateTransport(McpConnectionConfig config)
    {
        if (config.Transport == "stdio")
        {
            if (string.IsNullOrWhiteSpace(config.Command))
            {
                throw new InvalidOperationException("stdio 类型的 MCP 服务缺少命令。");
            }

            var options = new StdioClientTransportOptions
            {
                Name = config.Name,
                Command = config.Command,
                InheritEnvironmentVariables = true,
            };
            options.Arguments = config.Args.ToList();
            options.EnvironmentVariables = config.Env.ToDictionary(pair => pair.Key, pair => (string?)pair.Value);

            return new StdioClientTransport(options);
        }

        if (!Uri.TryCreate(config.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("HTTP 类型的 MCP 服务缺少有效的 http 或 https URL。");
        }

        var httpOptions = new HttpClientTransportOptions
        {
            Name = config.Name,
            Endpoint = uri,
            TransportMode = HttpTransportMode.StreamableHttp,
        };
        httpOptions.AdditionalHeaders = config.Headers.ToDictionary(pair => pair.Key, pair => pair.Value);

        return new HttpClientTransport(httpOptions);
    }

    public static string Sanitize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(char.IsLetterOrDigit(character) || character is '_' or '-' ? character : '_');
        }

        return builder.Length == 0 ? "server" : builder.ToString();
    }
}
