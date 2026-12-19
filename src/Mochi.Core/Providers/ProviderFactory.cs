using System.ClientModel;
using Anthropic;
using Anthropic.Core;
using Azure;
using Azure.AI.OpenAI;
using Google.GenAI;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using OllamaSharp;
using OpenAI;

namespace Mochi.Core.Providers;

public static class ProviderFactory
{
    public static IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
    {
        switch (profile.Kind)
        {
            case ProviderKind.OpenAICompatible:
                Require(profile.BaseUrl, "Base URL");
                Require(profile.Model, "模型名称");
                var client = new OpenAIClient(
                    new ApiKeyCredential(string.IsNullOrEmpty(apiKey) ? "none" : apiKey),
                    new OpenAIClientOptions { Endpoint = new Uri(profile.BaseUrl) });
                return client.GetChatClient(profile.Model).AsIChatClient();
            case ProviderKind.AzureOpenAI:
                Require(profile.BaseUrl, "Azure 端点");
                Require(profile.Model, "部署名称");
                Require(apiKey, "API Key");
                var azureClient = new AzureOpenAIClient(new Uri(profile.BaseUrl), new AzureKeyCredential(apiKey));
                return azureClient.GetChatClient(profile.Model).AsIChatClient();
            case ProviderKind.Anthropic:
                Require(profile.Model, "模型名称");
                Require(apiKey, "API Key");
                var anthropicOptions = new ClientOptions { ApiKey = apiKey };
                if (!string.IsNullOrWhiteSpace(profile.BaseUrl))
                {
                    anthropicOptions.BaseUrl = profile.BaseUrl.TrimEnd('/');
                }

                var anthropicClient = new AnthropicClient(anthropicOptions);
                return anthropicClient.AsIChatClient(profile.Model);
            case ProviderKind.Gemini:
                Require(profile.Model, "模型名称");
                Require(apiKey, "API Key");
                var geminiClient = new Client(apiKey: apiKey);
                return geminiClient.AsIChatClient(profile.Model);
            case ProviderKind.Ollama:
                Require(profile.BaseUrl, "Ollama 地址");
                Require(profile.Model, "模型名称");
                return new OllamaApiClient(new Uri(profile.BaseUrl), profile.Model);
            default:
                throw new NotSupportedException($"暂不支持的模型提供方类型：{profile.Kind}");
        }
    }

    private static void Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"模型配置缺少{name}");
        }
    }
}
