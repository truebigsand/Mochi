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
                var openAiUri = ParseHttpUri(profile.BaseUrl, "Base URL");
                var client = new OpenAIClient(
                    new ApiKeyCredential(string.IsNullOrEmpty(apiKey) ? "none" : apiKey),
                    new OpenAIClientOptions { Endpoint = openAiUri });
                return client.GetChatClient(profile.Model).AsIChatClient();
            case ProviderKind.AzureOpenAI:
                Require(profile.BaseUrl, "Azure 端点");
                Require(profile.Model, "部署名称");
                Require(apiKey, "API Key");
                var azureUri = ParseHttpUri(profile.BaseUrl, "Azure 端点");
                var azureClient = new AzureOpenAIClient(azureUri, new AzureKeyCredential(apiKey));
                return azureClient.GetChatClient(profile.Model).AsIChatClient();
            case ProviderKind.Anthropic:
                Require(profile.Model, "模型名称");
                Require(apiKey, "API Key");
                var anthropicOptions = new ClientOptions { ApiKey = apiKey };
                if (!string.IsNullOrWhiteSpace(profile.BaseUrl))
                {
                    anthropicOptions.BaseUrl = ParseHttpUri(profile.BaseUrl, "Base URL").ToString().TrimEnd('/');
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
                var ollamaUri = ParseHttpUri(profile.BaseUrl, "Ollama 地址");
                return new OllamaApiClient(ollamaUri, profile.Model);
            default:
                throw new NotSupportedException($"暂不支持的模型提供方类型：{profile.Kind}");
        }
    }

    private static Uri ParseHttpUri(string value, string name)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException($"模型配置的{name}必须是有效的 http 或 https 地址");
        }

        return uri;
    }

    private static void Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"模型配置缺少{name}");
        }
    }
}
