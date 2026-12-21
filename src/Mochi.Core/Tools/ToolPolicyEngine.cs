using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage.Repositories;

namespace Mochi.Core.Tools;

public sealed class ToolPolicyEngine(ToolRuleRepository rules)
{
    public ToolPolicy GetEffective(string toolName, IReadOnlySet<string>? sessionAllow = null, IReadOnlySet<string>? mcpAutoAllow = null)
    {
        if (rules.GetOverride(toolName) is { } explicitPolicy)
        {
            return explicitPolicy;
        }

        if (sessionAllow is not null && sessionAllow.Contains(toolName))
        {
            return ToolPolicy.Allow;
        }

        if (mcpAutoAllow is not null && mcpAutoAllow.Contains(toolName))
        {
            return ToolPolicy.Allow;
        }

        return ToolCatalog.Find(toolName)?.DefaultPolicy ?? ToolPolicy.Ask;
    }

    public ToolPolicy GetDefault(string toolName)
        => ToolCatalog.Find(toolName)?.DefaultPolicy ?? ToolPolicy.Ask;

    public ToolPolicy? GetOverride(string toolName) => rules.GetOverride(toolName);

    public Dictionary<string, ToolPolicy> ListOverrides() => rules.List();

    public void SetOverride(string toolName, ToolPolicy? policy) => rules.SetOverride(toolName, policy);

    public void ClearAllOverrides() => rules.ClearAll();

    public static ToolRisk GetRisk(string toolName)
        => ToolCatalog.Find(toolName)?.Risk ?? (toolName.StartsWith("mcp__", StringComparison.Ordinal) ? ToolRisk.Medium : ToolRisk.Medium);

    public static ToolCategory GetCategory(string toolName)
        => ToolCatalog.Find(toolName)?.Category ?? (toolName.StartsWith("mcp__", StringComparison.Ordinal) ? ToolCategory.Mcp : ToolCategory.Data);

    public bool ShouldAutoApprove(
        FunctionCallContent call,
        PathGuard pathGuard,
        IReadOnlySet<string>? sessionAllow = null,
        IReadOnlySet<string>? mcpAutoAllow = null)
    {
        var policy = GetEffective(call.Name, sessionAllow, mcpAutoAllow);
        if (policy != ToolPolicy.Allow)
        {
            return false;
        }

        if (!PathGuard.IsPathSensitiveTool(call.Name))
        {
            return true;
        }

        var paths = PathGuard.ExtractPaths(call.Name, call.Arguments);
        return paths.Count > 0 && paths.All(pathGuard.IsInsideAllowedRoots);
    }
}
