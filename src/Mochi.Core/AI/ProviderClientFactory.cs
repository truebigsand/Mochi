using System.ClientModel;
using Anthropic;
using Anthropic.Core;
using Azure;
using Azure.AI.OpenAI;
using Google.GenAI;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using OllamaSharp;
using OpenAI;

namespace Mochi.Core.AI;

public static class ProviderClientFactory
{
    public static IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
    {
        switch (profile.Kind)
        {
            case ProviderKind.OpenAICompatible:
                Require(profile.BaseUrl, "Base URL");
                Require(profile.Model, "模型名称");
                var openAiUri = RequireHttpUri(profile.BaseUrl, "Base URL");
                var client = new OpenAIClient(
                    new ApiKeyCredential(string.IsNullOrEmpty(apiKey) ? "none" : apiKey),
                    new OpenAIClientOptions { Endpoint = openAiUri });
                return client.GetChatClient(profile.Model).AsIChatClient();

            case ProviderKind.AzureOpenAI:
                Require(profile.BaseUrl, "Azure 端点");
                Require(profile.Model, "部署名称");
                Require(apiKey, "API Key");
                var azureUri = RequireHttpUri(profile.BaseUrl, "Azure 端点");
                var azureClient = new AzureOpenAIClient(azureUri, new AzureKeyCredential(apiKey));
                return azureClient.GetChatClient(profile.Model).AsIChatClient();

            case ProviderKind.Anthropic:
                Require(profile.Model, "模型名称");
                Require(apiKey, "API Key");
                var anthropicOptions = new ClientOptions { ApiKey = apiKey };
                if (!string.IsNullOrWhiteSpace(profile.BaseUrl))
                {
                    anthropicOptions.BaseUrl = RequireHttpUri(profile.BaseUrl, "Base URL").ToString().TrimEnd('/');
                }

                return new AnthropicClient(anthropicOptions).AsIChatClient(profile.Model);

            case ProviderKind.Gemini:
                Require(profile.Model, "模型名称");
                Require(apiKey, "API Key");
                return new Client(apiKey: apiKey).AsIChatClient(profile.Model);

            case ProviderKind.Ollama:
                Require(profile.BaseUrl, "Ollama 地址");
                Require(profile.Model, "模型名称");
                return new OllamaApiClient(RequireHttpUri(profile.BaseUrl, "Ollama 地址"), profile.Model);

            default:
                throw new NotSupportedException($"暂不支持的模型提供方类型：{profile.Kind}");
        }
    }

    private static Uri RequireHttpUri(string value, string name)
    {
        if (!NetworkGuard.IsHttpOrHttps(value, out var uri) || uri is null)
        {
            throw new InvalidOperationException($"模型配置的{name}必须是有效的 http 或 https 地址。");
        }

        return uri;
    }

    private static void Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"模型配置缺少{name}。");
        }
    }
}
