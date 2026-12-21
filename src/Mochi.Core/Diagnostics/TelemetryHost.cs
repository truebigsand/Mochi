using Microsoft.Extensions.Logging;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Mochi.Core.Diagnostics;

public sealed class TelemetryHost(SettingsRepository settings, ILogger<TelemetryHost>? logger = null) : IDisposable
{
    private readonly object _gate = new();
    private TracerProvider? _provider;

    public void TryStart()
    {
        lock (_gate)
        {
            if (!settings.Get(SettingKeys.OtelEnabled, false))
            {
                _provider?.Dispose();
                _provider = null;
                return;
            }

            var endpoint = settings.Get<string?>(SettingKeys.OtelEndpoint, null);
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                endpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
            }

            if (!NetworkGuard.IsHttpOrHttps(endpoint, out var uri) || uri is null)
            {
                _provider?.Dispose();
                _provider = null;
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
            catch (Exception ex)
            {
                _provider = null;
                logger?.LogWarning(ex, "初始化 OTLP 遥测失败：{Endpoint}", uri);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _provider?.Dispose();
            _provider = null;
        }
    }
}
