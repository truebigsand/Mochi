using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Providers;
using Mochi.Core.Security;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Settings.Pages;

public sealed partial class ModelsPageViewModel(
    ProviderRepository providers,
    AppEventBus events,
    IDialogService dialogs) : ViewModelBase
{
    private CancellationTokenSource? _fetchCts;

    [ObservableProperty]
    private string? _editingId;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _statusIsError;

    [ObservableProperty]
    private bool _statusIsMuted;

    [ObservableProperty]
    private bool _isFetching;

    public List<ProviderProfile> ListProviders() => providers.List();

    public ProviderProfile? GetProvider(string id) => providers.Get(id);

    public string? GetStoredApiKeyWarning(string id)
        => !providers.TryGetApiKey(id, out _, out var error) && !string.IsNullOrWhiteSpace(error)
            ? $"已保存的 API Key 无法解密：{error}"
            : null;

    public bool WillReuseKeyOnChangedOrigin(string baseUrl, string enteredApiKey)
    {
        if (EditingId is null || !string.IsNullOrWhiteSpace(enteredApiKey))
        {
            return false;
        }

        var existing = providers.Get(EditingId);
        if (existing is null || string.IsNullOrWhiteSpace(existing.BaseUrl) || string.IsNullOrWhiteSpace(baseUrl))
        {
            return false;
        }

        if (!providers.TryGetApiKey(existing.Id, out var savedKey, out _) || string.IsNullOrEmpty(savedKey))
        {
            return false;
        }

        if (!Uri.TryCreate(existing.BaseUrl, UriKind.Absolute, out var oldUri) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var newUri))
        {
            return false;
        }

        return !string.Equals(oldUri.Scheme, newUri.Scheme, StringComparison.OrdinalIgnoreCase)
               || !string.Equals(oldUri.Host, newUri.Host, StringComparison.OrdinalIgnoreCase)
               || oldUri.Port != newUri.Port;
    }

    public Task<bool> ConfirmAsync(string title, string message, string primaryText = "继续")
        => dialogs.ConfirmAsync(title, message, primaryText, "取消", danger: true);

    public string? CheckEndpointWarnings(ProviderKind kind, string baseUrl, string newApiKey)
    {
        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(baseUrl) && Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) && !uri.IsLoopback)
            {
                warnings.Add("警告：非本机 HTTP 地址会明文传输 API Key，建议改用 HTTPS。");
            }

            if (EditingId is not null
                && string.IsNullOrWhiteSpace(newApiKey)
                && providers.Get(EditingId) is { } existing
                && !string.IsNullOrWhiteSpace(existing.BaseUrl)
                && Uri.TryCreate(existing.BaseUrl, UriKind.Absolute, out var oldUri))
            {
                if (!string.Equals(oldUri.Scheme, uri.Scheme, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(oldUri.Host, uri.Host, StringComparison.OrdinalIgnoreCase)
                    || oldUri.Port != uri.Port)
                {
                    warnings.Add("警告：Base URL 的协议或主机已变更，仍将沿用原已保存的 API Key，请确认目标可信。");
                }
            }
        }

        return warnings.Count == 0 ? null : string.Join(" ", warnings);
    }

    public void SetDefault(string id)
    {
        try
        {
            providers.SetDefault(id);
            events.Publish(new DataChangedEvent("providers"));
            SetStatus("已设为默认模型。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    public async Task<bool> DeleteAsync(ProviderProfile profile)
    {
        if (!await dialogs.ConfirmAsync("删除模型配置", $"确定删除「{profile.Name}」吗？", "删除", "取消", danger: true))
        {
            return false;
        }

        try
        {
            providers.Delete(profile.Id);
            if (EditingId == profile.Id)
            {
                CancelFetch();
                EditingId = null;
            }

            events.Publish(new DataChangedEvent("providers"));
            SetStatus($"已删除「{profile.Name}」。", isError: false);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus("删除失败：" + ex.Message, isError: true);
            return false;
        }
    }

    public async Task<IReadOnlyList<string>?> FetchModelsAsync(
        ProviderKind kind,
        string baseUrl,
        bool requiresKey,
        string enteredApiKey)
    {
        var apiKey = enteredApiKey.Trim();
        var endpointWarning = CheckEndpointWarnings(kind, baseUrl, apiKey);

        if (apiKey.Length == 0 && EditingId is not null)
        {
            if (!providers.TryGetApiKey(EditingId, out apiKey, out var err) && err is not null)
            {
                SetStatus(err, isError: true);
                return null;
            }
        }

        if (requiresKey && apiKey.Length == 0)
        {
            SetStatus("请先填写 API Key 再获取模型列表。", isError: true);
            return null;
        }

        if (kind is ProviderKind.OpenAICompatible or ProviderKind.Ollama && baseUrl.Length == 0)
        {
            SetStatus("请先填写 Base URL。", isError: true);
            return null;
        }

        if (baseUrl.Length > 0 && !NetworkGuard.IsHttpOrHttps(baseUrl, out Uri? _))
        {
            SetStatus("Base URL 必须是有效的 http:// 或 https:// 地址。", isError: true);
            return null;
        }

        CancelFetch();
        var cts = new CancellationTokenSource();
        _fetchCts = cts;
        IsFetching = true;
        SetStatus(endpointWarning is null ? "正在获取模型列表…" : $"{endpointWarning} 正在获取模型列表…", isError: false);

        try
        {
            var models = await ProviderModelFetcher.FetchModelsAsync(kind, baseUrl, apiKey, cancellationToken: cts.Token);
            if (models.Count == 0)
            {
                SetStatus("接口未返回可用模型，请手动填写。", isError: true);
                return [];
            }

            var prefix = endpointWarning is null ? "" : endpointWarning + " ";
            SetStatus($"{prefix}已获取 {models.Count} 个模型。", isError: false);
            return models;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
            return [];
        }
        finally
        {
            if (ReferenceEquals(_fetchCts, cts))
            {
                _fetchCts = null;
                IsFetching = false;
            }

            cts.Dispose();
        }
    }

    public bool TrySave(
        ProviderKind kind,
        string baseUrl,
        bool requiresKey,
        string name,
        string model,
        string enteredApiKey,
        bool hostedSearch)
    {
        if (name.Length == 0 || model.Length == 0)
        {
            SetStatus("请填写配置名称与模型名称。", isError: true);
            return false;
        }

        if (kind is ProviderKind.OpenAICompatible or ProviderKind.Ollama or ProviderKind.AzureOpenAI && baseUrl.Length == 0)
        {
            SetStatus("请填写 Base URL / 端点。", isError: true);
            return false;
        }

        if (baseUrl.Length > 0 && !NetworkGuard.IsHttpOrHttps(baseUrl, out Uri? _))
        {
            SetStatus("Base URL 必须是有效的 http:// 或 https:// 地址。", isError: true);
            return false;
        }

        if (EditingId is null && requiresKey && string.IsNullOrWhiteSpace(enteredApiKey))
        {
            SetStatus("请填写 API Key。", isError: true);
            return false;
        }

        var warning = CheckEndpointWarnings(kind, baseUrl, enteredApiKey.Trim());
        try
        {
            string message;
            if (EditingId is null)
            {
                providers.Add(name, kind, baseUrl, model, enteredApiKey.Trim(), hostedSearch);
                message = "已添加模型配置。";
            }
            else if (providers.Get(EditingId) is { } current)
            {
                if (requiresKey && string.IsNullOrWhiteSpace(enteredApiKey))
                {
                    var hasSavedKey = providers.TryGetApiKey(current.Id, out var savedKey, out _) && !string.IsNullOrWhiteSpace(savedKey);
                    if (!hasSavedKey)
                    {
                        SetStatus("当前协议需要填写 API Key。", isError: true);
                        return false;
                    }
                }

                current.Name = name;
                current.Kind = kind;
                current.BaseUrl = baseUrl;
                current.Model = model;
                current.HostedSearch = hostedSearch;
                providers.Update(current, string.IsNullOrEmpty(enteredApiKey) ? null : enteredApiKey.Trim());
                message = "已更新模型配置。";
            }
            else
            {
                SetStatus("记录已不存在，请刷新后重试。", isError: true);
                return false;
            }

            CancelFetch();
            EditingId = null;
            events.Publish(new DataChangedEvent("providers"));
            SetStatus(warning is null ? message : $"{message} {warning}", isError: false);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
            return false;
        }
    }

    public void CancelFetch()
    {
        var previous = Interlocked.Exchange(ref _fetchCts, null);
        if (previous is not null)
        {
            previous.Cancel();
            IsFetching = false;
        }
    }

    public void SetStatus(string text, bool isError, bool isMuted = false)
    {
        StatusMessage = text;
        StatusIsError = isError;
        StatusIsMuted = isMuted;
    }

    public override void Dispose()
    {
        CancelFetch();
        base.Dispose();
    }
}
