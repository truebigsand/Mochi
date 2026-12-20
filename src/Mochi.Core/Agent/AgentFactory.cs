using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Providers;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Agent;

public static class AgentFactory
{
    public static AIAgent Create(AgentBuildContext context)
    {
        var chatClient = ProviderFactory.CreateChatClient(context.Profile, context.ApiKey);
        if (chatClient is IDisposable disposable)
        {
            context.RegisterDisposable?.Invoke(disposable);
        }

        var tools = ToolFactory.Build(context);
        var providers = new List<AIContextProvider>();
        if (context.Mode == AgentMode.Work)
        {
            providers.Add(context.TodoProvider ?? new TodoProvider());
            providers.Add(context.ModeProvider ?? new AgentModeProvider(new AgentModeProviderOptions()));
            if (context.Templates.Count > 0)
            {
                var subAgents = context.Templates
                    .Select(template => chatClient.AsAIAgent(instructions: template.Instructions, name: template.Name, description: template.Description))
                    .ToList();
                providers.Add(new BackgroundAgentsProvider(subAgents, new BackgroundAgentsProviderOptions()));
            }
        }

        var skillsEnabled = context.Mode == AgentMode.Work && context.SkillDirectories.Count > 0;
        var options = new HarnessAgentOptions
        {
            Name = "Mochi",
            HarnessInstructions = HarnessInstructions,
            ChatOptions = new ChatOptions
            {
                Instructions = context.Mode == AgentMode.Work ? WorkInstructions : DailyInstructions,
                Tools = tools,
            },
            AIContextProviders = providers.Count == 0 ? null : providers,
            MaximumIterationsPerRequest = 24,
            DisableFileMemory = true,
            DisableWebSearch = !(context.Mode == AgentMode.Work && context.Profile.HostedSearch),
            DisableTodoProvider = true,
            DisableAgentModeProvider = true,
            DisableAgentSkillsProvider = !skillsEnabled,
            AgentSkillsSource = skillsEnabled ? new AgentFileSkillsSource(context.SkillDirectories) : null,
            DisableOpenTelemetry = context.Mode != AgentMode.Work,
            OpenTelemetrySourceName = "Mochi",
            ToolApprovalAgentOptions = new ToolApprovalAgentOptions
            {
                AutoApprovalRules =
                [
                    rule => ValueTask.FromResult(ShouldAutoApprove(rule.FunctionCallContent, context)),
                ],
            },
        };
        return chatClient.AsHarnessAgent(options);
    }

    public static bool ShouldAutoApprove(FunctionCallContent call, AgentBuildContext context)
    {
        var policy = context.ToolPolicies.GetEffective(call.Name);
        if (policy != ToolPolicyKind.Allow)
        {
            return false;
        }

        if (!PathPolicy.IsPathSensitiveTool(call.Name))
        {
            return true;
        }

        var paths = PathPolicy.ExtractPaths(call.Name, call.Arguments);
        return paths.Count > 0 && paths.All(path => context.PathPolicy.IsInsideAllowedRoots(path));
    }

    private const string HarnessInstructions = "你通过工具完成用户的请求。先理解目标，必要时用只读工具收集信息；有副作用的操作会请求用户授权，被拒绝时换一种方式或向用户说明。回答使用简体中文，简洁直接，不编造工具没有返回的结果。";

    private const string DailyInstructions = "当前是日常模式：帮助用户管理记录、笔记和待办，也可以读写文件和执行命令。查询、整理、总结优先使用应用内工具；创建或修改数据前说明要做什么。需要用户明确选择或确认时用 show_card 展示卡片并等待回答。涉及工作区代码、Git、MCP 或子代理的任务，建议用户切到工作模式。";

    private const string WorkInstructions = "当前是工作模式：围绕工作区完成代码与文件任务，可以使用文件、Shell、Git、联网、MCP、技能（load_skill）和子代理（background_agents_start_task 等）。修改前先阅读相关代码，命令与改动保持最小且可验证，完成后报告实际执行的命令和结果。可以先制定待办计划，按需要切换计划/执行模式。需要用户明确选择或确认时用 show_card 展示卡片。";
}
