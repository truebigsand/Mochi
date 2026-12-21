using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Tools;

namespace Mochi.App.Features.Settings.Pages;

public sealed partial class ToolPoliciesPageViewModel(ToolPolicyEngine policies) : ViewModelBase
{
    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _riskFilter = "";

    [ObservableProperty]
    private string _categoryFilter = "";

    public IReadOnlyList<(ToolDescriptor Tool, ToolPolicy? Override)> Query()
    {
        var query = SearchQuery.Trim();
        var overrides = policies.ListOverrides();
        return ToolCatalog.All
            .Where(t =>
                (query.Length == 0 || t.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || t.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
                && (RiskFilter.Length == 0 || t.Risk.ToString() == RiskFilter)
                && (CategoryFilter.Length == 0 || t.Category.ToString() == CategoryFilter))
            .Select(t => (t, overrides.TryGetValue(t.Name, out var ov) ? ov : (ToolPolicy?)null))
            .ToList();
    }

    public void SetOverride(string toolName, ToolPolicy? policy) => policies.SetOverride(toolName, policy);
    public void ClearAllOverrides() => policies.ClearAllOverrides();
}
