using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Microsoft.Extensions.Hosting;

public sealed class ServiceDefaultsOptions
{
    public Action<OpenApiOptions>? ConfigureOpenApi { get; set; }

    public Action<MeterProviderBuilder>? ConfigureMetrics { get; set; }

    public Action<TracerProviderBuilder>? ConfigureTracing { get; set; }

    public Action<IHealthChecksBuilder>? ConfigureDependencyChecks { get; set; }
}
