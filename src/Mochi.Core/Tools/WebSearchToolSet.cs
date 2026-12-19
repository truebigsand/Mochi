using System.ComponentModel;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;

namespace Mochi.Core.Tools;

public sealed class WebSearchToolSet(AgentBuildContext context)
{
    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return AIFunctionFactory.Create(typeof(WebSearchToolSet).GetMethod(nameof(WebSearch))!, this, "web_search", "使用已配置的搜索服务（Tavily / Brave / Serper）联网搜索，返回标题、链接和摘要");
    }

    public async Task<string> WebSearch([Description("搜索关键词")] string query, [Description("返回条数，1-10")] int maxResults = 5, CancellationToken cancellationToken = default)
        => context.WebSearch is null
            ? "错误：尚未配置搜索服务。"
            : await context.WebSearch.SearchAsync(query, maxResults, cancellationToken);
}
