using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Mcp;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Settings.Pages;

public sealed partial class McpPageViewModel(McpRepository servers, McpHost mcp) : ViewModelBase
{
    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _statusIsError;

    public List<McpServerRecord> ListServers() => servers.List();
    public McpConnectionConfig Resolve(McpServerRecord record) => servers.Resolve(record);
    public int LoadedToolCount => mcp.Tools.Count;
    public IReadOnlyList<string> Errors => mcp.Errors;

    public bool TryAdd(string name, string transport, string target, string rawArgs, string rawAutoAllow)
    {
        var args = transport == "stdio" ? ParseQuotedArguments(rawArgs) : null;
        var autoAllow = rawAutoAllow.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try
        {
            servers.Add(
                name,
                transport,
                transport == "stdio" ? target.Trim() : null,
                args,
                transport == "http" ? target.Trim() : null,
                null,
                null,
                enabled: true,
                autoAllow);
            SetStatus("已保存，点击「立即重连刷新」生效。", isError: false);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
            return false;
        }
    }

    public void SetEnabled(McpServerRecord record, McpConnectionConfig resolved, bool enabled)
    {
        try
        {
            servers.Update(
                record.Id,
                record.Name,
                record.Transport,
                record.Command,
                resolved.Args,
                record.Url,
                resolved.Headers,
                resolved.Env,
                enabled,
                resolved.AutoAllowTools);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    public void Delete(string id)
    {
        try
        {
            servers.Delete(id);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    public bool TryImportJson(string json)
    {
        try
        {
            var entries = McpJsonImporter.Parse(json);
            var added = servers.ImportMany(entries);
            SetStatus($"已导入 {added.Count} 个 MCP 服务。", isError: false);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
            return false;
        }
    }

    public async Task RefreshRuntimeAsync(CancellationToken cancellationToken = default)
    {
        if (IsRefreshing)
        {
            return;
        }

        IsRefreshing = true;
        SetStatus("正在连接 MCP 服务…", isError: false);
        try
        {
            await mcp.RefreshAsync(servers, cancellationToken);
            SetStatus(mcp.Errors.Count == 0 ? "刷新完成。" : $"刷新完成，存在 {mcp.Errors.Count} 个错误。", isError: mcp.Errors.Count > 0);
        }
        catch (OperationCanceledException)
        {
            SetStatus("已取消刷新。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus("刷新失败：" + ex.Message, isError: true);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    public static string[] ParseQuotedArguments(string input)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        var current = new StringBuilder();
        char quote = '\0';
        var inToken = false;

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (quote != '\0')
            {
                if (ch == '\\' && i + 1 < input.Length && (input[i + 1] == quote || input[i + 1] == '\\'))
                {
                    current.Append(input[++i]);
                }
                else if (ch == quote)
                {
                    quote = '\0';
                }
                else
                {
                    current.Append(ch);
                }
            }
            else if (char.IsWhiteSpace(ch))
            {
                if (inToken)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    inToken = false;
                }
            }
            else if (ch is '"' or '\'')
            {
                quote = ch;
                inToken = true;
            }
            else
            {
                current.Append(ch);
                inToken = true;
            }
        }

        if (inToken)
        {
            result.Add(current.ToString());
        }

        return [.. result];
    }

    private void SetStatus(string text, bool isError)
    {
        StatusMessage = text;
        StatusIsError = isError;
    }
}
