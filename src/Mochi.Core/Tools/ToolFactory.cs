using Microsoft.Extensions.AI;
using Mochi.Core.Agent;

namespace Mochi.Core.Tools;

public static class ToolFactory
{
    public static IList<AITool> Build(AgentBuildContext context)
    {
        var tools = new List<AITool>();
        foreach (var function in new MochiToolSet(context).CreateFunctions())
        {
            Add(tools, context, function);
        }

        var time = AIFunctionFactory.Create((Func<string>)(() => DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")), "get_current_time", "获取当前本地日期、时间和时区");
        Add(tools, context, time);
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

        tools.Add(policy == ToolPolicyKind.Ask ? new ApprovalRequiredAIFunction(function) : function);
    }
}
