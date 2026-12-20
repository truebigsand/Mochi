using Mochi.Core.Data;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Mochi.Core;

public static class TelemetryService
{
    public static TracerProvider? TryStart(SettingsService settings)
    {
        if (!settings.Get(SettingKeys.OtelEnabled, false))
        {
            return null;
        }

        var endpoint = settings.Get<string?>(SettingKeys.OtelEndpoint, null);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            endpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        }

        if (string.IsNullOrWhiteSpace(endpoint)
            || !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        try
        {
            return Sdk.CreateTracerProviderBuilder()
                .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("Mochi"))
                .AddSource("Mochi")
                .AddOtlpExporter(options => options.Endpoint = uri)
                .Build();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
