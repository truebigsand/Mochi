using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using ModelContextProtocol.Client;

namespace Mochi.Core.Tools;

public sealed class McpManager : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<McpClient> _clients = [];
    private IReadOnlyList<AIFunction> _tools = [];
    private HashSet<string> _autoAllow = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _errors = [];

    public IReadOnlyList<AIFunction> Tools => _tools;

    public IReadOnlySet<string> AutoAllowTools => _autoAllow;

    public IReadOnlyList<string> Errors => _errors;

    public async Task RefreshAsync(IEnumerable<McpConnectionConfig> configs, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await DisposeClientsAsync();
            var tools = new List<AIFunction>();
            var autoAllow = new HashSet<string>(StringComparer.Ordinal);
            var errors = new List<string>();
            foreach (var config in configs.Where(item => item.Enabled))
            {
                try
                {
                    var client = await McpClient.CreateAsync(CreateTransport(config), new McpClientOptions(), null, cancellationToken);
                    _clients.Add(client);
                    var serverTools = await client.ListToolsAsync(cancellationToken: cancellationToken);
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
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    errors.Add($"{config.Name}：{exception.Message}");
                }
            }

            _tools = tools;
            _autoAllow = autoAllow;
            _errors = errors;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RefreshAsync(McpServerStore store, CancellationToken cancellationToken = default)
    {
        var configs = store.List().Select(store.Resolve).ToList();
        await RefreshAsync(configs, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await DisposeClientsAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DisposeClientsAsync()
    {
        foreach (var client in _clients)
        {
            try
            {
                await client.DisposeAsync();
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException)
            {
            }
        }

        _clients.Clear();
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

        if (!Uri.TryCreate(config.Url, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException("HTTP 类型的 MCP 服务缺少有效的 URL。");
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