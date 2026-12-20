using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Mochi.Core.AI;

public sealed class TelemetryHost(SettingsRepository settings) : IDisposable
{
    private TracerProvider? _provider;

    public void TryStart()
    {
        if (!settings.Get(SettingKeys.OtelEnabled, false))
        {
            return;
        }

        var endpoint = settings.Get<string?>(SettingKeys.OtelEndpoint, null);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            endpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        }

        if (!NetworkGuard.IsHttpOrHttps(endpoint, out var uri) || uri is null)
        {
            return;
        }

        try
        {
            _provider?.Dispose();
            _provider = Sdk.CreateTracerProviderBuilder()
                .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("Mochi"))
                .AddSource("Mochi")
                .AddOtlpExporter(options => options.Endpoint = uri)
                .Build();
        }
        catch (Exception)
        {
            _provider = null;
        }
    }

    public void Dispose()
    {
        _provider?.Dispose();
        _provider = null;
    }
}
