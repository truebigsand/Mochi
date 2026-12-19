using Microsoft.Extensions.AI;
using Mochi.Core.Agent;

namespace Mochi.Core.Tools;

public static class ToolFactory
{
    public static IList<AITool> Build(AgentBuildContext context)
    {
        var functions = new List<AIFunction>();
        functions.AddRange(new MochiToolSet(context).CreateFunctions());
        functions.AddRange(new FileToolSet(context).CreateFunctions());
        functions.AddRange(new ShellToolSet(context).CreateFunctions());
        functions.AddRange(new WebToolSet().CreateFunctions());
        if (context.Mode == AgentMode.Work)
        {
            functions.AddRange(new GitToolSet(context).CreateFunctions());
            functions.AddRange(new WebSearchToolSet(context).CreateFunctions());
        }


        functions.Add(AIFunctionFactory.Create((Func<string>)(() => DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")), "get_current_time", "获取当前本地日期、时间和时区"));

        var tools = new List<AITool>();
        foreach (var function in functions)
        {
            Add(tools, context, function);
        }

        if (context.Mode == AgentMode.Work)
        {
            foreach (var tool in context.McpTools)
            {
                var policy = context.ToolPolicies.GetEffective(tool.Name);
                if (policy == ToolPolicyKind.Deny)
                {
                    continue;
                }

                var autoAllowed = context.McpAutoAllowTools?.Contains(tool.Name) == true;
                tools.Add(policy == ToolPolicyKind.Allow || autoAllowed ? tool : new ApprovalRequiredAIFunction(tool));
            }
        }

        return tools;
    }

    private static void Add(List<AITool> tools, AgentBuildContext context, AIFunction function)
    {
        var descriptor = ToolCatalog.Find(function.Name);
        if (descriptor is not null)
        {
            if (context.Mode == AgentMode.Daily && !descriptor.Daily)
            {
                return;
            }

            if (context.Mode == AgentMode.Work && !descriptor.Work)
            {
                return;
            }
        }

        var policy = context.ToolPolicies.GetEffective(function.Name);
        if (policy == ToolPolicyKind.Deny)
        {
            return;
        }

        var requiresApproval = policy == ToolPolicyKind.Ask || descriptor?.PathSensitive == true;
        tools.Add(requiresApproval ? new ApprovalRequiredAIFunction(function) : function);
    }
}