using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Settings.Pages;

public sealed partial class TemplatesPageViewModel(
    AgentTemplateRepository templates,
    ProviderRepository providers) : ViewModelBase
{
    [ObservableProperty]
    private string? _editingId;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _statusIsError;

    public List<AgentTemplate> ListTemplates() => templates.List();
    public List<ProviderProfile> ListProviders() => providers.List();
    public ProviderProfile? GetProvider(string id) => providers.Get(id);

    public bool TrySave(string name, string description, string instructions, string? providerId)
    {
        try
        {
            var normalizedProv = string.IsNullOrWhiteSpace(providerId) ? null : providerId;
            if (EditingId is null)
            {
                templates.Add(name, description, instructions, normalizedProv);
                SetStatus("已新增模板。", isError: false);
            }
            else if (templates.Get(EditingId) is { } current)
            {
                templates.Update(current with
                {
                    Name = name,
                    Description = description,
                    Instructions = instructions,
                    ProviderId = normalizedProv,
                });
                SetStatus("已更新模板。", isError: false);
            }
            else
            {
                SetStatus("记录已不存在，请刷新后重试。", isError: true);
                return false;
            }

            EditingId = null;
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
            return false;
        }
    }

    public void Delete(string id)
    {
        try
        {
            templates.Delete(id);
            if (EditingId == id)
            {
                EditingId = null;
            }

            SetStatus("已删除模板。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    public void SetStatus(string text, bool isError)
    {
        StatusMessage = text;
        StatusIsError = isError;
    }
}
