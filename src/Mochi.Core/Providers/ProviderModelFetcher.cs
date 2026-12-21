using Mochi.Core.Domain;

namespace Mochi.Core.Providers;

public static class ProviderModelFetcher
{
    public static Task<IReadOnlyList<string>> FetchModelsAsync(
        ProviderKind kind,
        string? baseUrl,
        string? apiKey,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
        => ProviderProtocols.Get(kind).FetchModelsAsync(
            httpClient ?? ProviderProtocols.SharedHttpClient,
            baseUrl,
            (apiKey ?? "").Trim(),
            cancellationToken);
}
