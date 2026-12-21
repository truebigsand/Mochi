using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Settings.Pages;

public sealed partial class SlashCommandsPageViewModel(SlashCommandRepository commands) : ViewModelBase
{
    [ObservableProperty]
    private string? _editingId;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _statusIsError;

    public List<SlashCommand> ListCommands() => commands.List();

    public bool TrySave(string name, string description, string prompt)
    {
        try
        {
            if (EditingId is null)
            {
                commands.Add(name, description, prompt);
                SetStatus("已新增指令。", isError: false);
            }
            else if (commands.Get(EditingId) is { } current)
            {
                commands.Update(current with
                {
                    Name = current.Builtin ? current.Name : name,
                    Description = description,
                    Prompt = prompt,
                });
                SetStatus("已更新指令。", isError: false);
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
            commands.Delete(id);
            if (EditingId == id)
            {
                EditingId = null;
            }

            SetStatus("已删除指令。", isError: false);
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
