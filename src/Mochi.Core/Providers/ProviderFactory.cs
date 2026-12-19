using System.ClientModel;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using OpenAI;

namespace Mochi.Core.Providers;

public static class ProviderFactory
{
    public static IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
    {
        switch (profile.Kind)
        {
            case ProviderKind.OpenAICompatible:
                if (string.IsNullOrWhiteSpace(profile.BaseUrl))
                {
                    throw new InvalidOperationException("模型配置缺少 Base URL");
                }

                if (string.IsNullOrWhiteSpace(profile.Model))
                {
                    throw new InvalidOperationException("模型配置缺少模型名称");
                }

                var client = new OpenAIClient(
                    new ApiKeyCredential(string.IsNullOrEmpty(apiKey) ? "none" : apiKey),
                    new OpenAIClientOptions { Endpoint = new Uri(profile.BaseUrl) });
                return client.GetChatClient(profile.Model).AsIChatClient();
            default:
                throw new NotSupportedException($"暂不支持的模型提供方类型：{profile.Kind}");
        }
    }
}
