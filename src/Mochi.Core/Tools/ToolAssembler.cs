using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tools;

public static class ToolAssembler
{
    public static List<AITool> Build(AgentBuildContext context)
    {
        var enabledGroups = context.EnabledToolGroups;
        var candidates = new List<AIFunction>();

        if (enabledGroups.Contains(ToolGroups.Data))
        {
            candidates.AddRange(new InternalDataTools(context).CreateFunctions());
        }
        else if (context.RequestCardAsync is not null)
        {
            var dataTools = new InternalDataTools(context);
            candidates.Add(AIFunctionFactory.Create(
                typeof(InternalDataTools).GetMethod(nameof(InternalDataTools.ShowCard))!,
                dataTools,
                "show_card",
                "向用户展示交互卡片并等待作答"));
        }

        if (enabledGroups.Contains(ToolGroups.Files))
        {
            candidates.AddRange(new FileTools(context).CreateFunctions());
        }

        if (enabledGroups.Contains(ToolGroups.Shell))
        {
            candidates.AddRange(new ShellTools(context).CreateFunctions());
        }

        if (enabledGroups.Contains(ToolGroups.Web))
        {
            candidates.AddRange(new WebTools().CreateFunctions());
            if (context.Mode == AppMode.Work && context.SearchConfig is { Enabled: true } search && !string.IsNullOrEmpty(search.ApiKeyProtected))
            {
                candidates.AddRange(new WebSearchClient(search, context.Secrets).CreateFunctions());
            }
        }

        if (context.Mode == AppMode.Work && enabledGroups.Contains(ToolGroups.Git))
        {
            candidates.AddRange(new GitTools(context).CreateFunctions());
        }

        if (context.Mode == AppMode.Work && enabledGroups.Contains(ToolGroups.Mcp) && context.Mcp is not null)
        {
            candidates.AddRange(context.Mcp.Tools);
        }

        var result = new List<AITool>();
        var mcpAutoAllow = context.Mcp?.AutoAllowTools;
        foreach (var function in candidates)
        {
            var descriptor = ToolCatalog.Find(function.Name);
            if (descriptor is not null)
            {
                if (context.Mode == AppMode.Daily && !descriptor.Daily)
                {
                    continue;
                }

                if (context.Mode == AppMode.Work && !descriptor.Work)
                {
                    continue;
                }
            }

            if (context.ToolPolicies.GetEffective(function.Name, context.SessionAllowTools, mcpAutoAllow) == ToolPolicy.Deny)
            {
                continue;
            }

            if (function.Name == "show_card")
            {
                result.Add(function);
                continue;
            }

            result.Add(new ApprovalRequiredAIFunction(function));
        }

        return result;
    }
}
