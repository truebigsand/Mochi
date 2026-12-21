using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Work;

public sealed partial class AuditPanel : UserControl
{
    private readonly AppHost _host;

    public AuditPanel(AppHost host)
    {
        _host = host;
        ViewModel = new AuditPanelViewModel(host.Sessions, host.Events, host.Dispatcher);
        InitializeComponent();
    }

    public AuditPanelViewModel ViewModel { get; }

    public void SetConversation(string? conversationId) => ViewModel.SetConversation(conversationId);
    public void Refresh() => ViewModel.Refresh();
    public void DisposeSubscriptions() => ViewModel.Dispose();

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not AuditRowViewModel row || args.ItemContainer.ContentTemplateRoot is not Border border)
        {
            return;
        }

        if (border.FindName("RiskBadge") is Border badge && border.FindName("RiskLabel") is TextBlock label)
        {
            var (fgKey, bgKey) = row.Risk switch
            {
                ToolRisk.High => ("MochiDangerBrush", "MochiDangerSoftBrush"),
                ToolRisk.Low => ("MochiSuccessBrush", "MochiSuccessSoftBrush"),
                _ => ("MochiWarningBrush", "MochiWarningSoftBrush"),
            };
            badge.Background = _host.Theme.Brush(bgKey);
            label.Foreground = _host.Theme.Brush(fgKey);
        }

        if (border.FindName("DetailText") is TextBlock detail)
        {
            detail.Foreground = _host.Theme.Brush(row.IsError ? "MochiDangerBrush" : "MochiTextSecondaryBrush");
        }
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e) => ViewModel.Refresh();
}
