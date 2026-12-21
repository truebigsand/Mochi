using Microsoft.Extensions.AI;
using Mochi.Core.Domain;

namespace Mochi.Core.Providers;

public static class ProviderClientFactory
{
    public static IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
        => ProviderProtocols.Get(profile.Kind).CreateChatClient(profile, apiKey);
}
