// Extensions.cs — ServiceDefaults: OpenTelemetry, health checks, resilience.
// Aspire convention: AddServiceDefaults() + MapDefaultEndpoints().
// Uses Azure.Monitor.OpenTelemetry.AspNetCore distro (UseAzureMonitor).

using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Scalar.AspNetCore;

namespace Microsoft.Extensions.Hosting;

public static class ServiceDefaultsExtensions
{
    const string ApiDocsEnabledConfigKey = "AlwaysOn:ApiDocsEnabled";

    public static IHostApplicationBuilder AddServiceDefaults(
        this IHostApplicationBuilder builder,
        Action<ServiceDefaultsOptions>? configure = null)
    {
        var options = new ServiceDefaultsOptions();
        configure?.Invoke(options);

        builder.ConfigureOpenTelemetry(options);
        builder.AddDefaultHealthChecks(options);
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });

        if (options.ConfigureOpenApi is null)
        {
            builder.Services.AddOpenApi();
        }
        else
        {
            builder.Services.AddOpenApi(options.ConfigureOpenApi);
        }

        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = r => r.Tags.Contains("live") });
        }

        if (app.IsApiDocsEnabled())
        {
            app.MapOpenApi();
            app.MapScalarApiReference();
        }

        app.MapHealthChecks("/health");

        return app;
    }

    public static bool IsApiDocsEnabled(this WebApplication app)
    {
        return app.Environment.IsDevelopment() ||
               app.Configuration.GetValue(ApiDocsEnabledConfigKey, false);
    }

    static IHostApplicationBuilder ConfigureOpenTelemetry(
        this IHostApplicationBuilder builder,
        ServiceDefaultsOptions options)
    {
        var connStr = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        var otel = builder.Services.AddOpenTelemetry();

        if (options.ConfigureMetrics is not null)
        {
            otel.WithMetrics(options.ConfigureMetrics);
        }

        if (options.ConfigureTracing is not null)
        {
            otel.WithTracing(options.ConfigureTracing);
        }

        if (!string.IsNullOrEmpty(connStr))
        {
            builder.Logging.AddFilter("Azure.Core", LogLevel.Warning);
            builder.Logging.AddFilter("Azure.Messaging.EventHubs", LogLevel.Warning);

            otel.UseAzureMonitor(options =>
            {
                options.ConnectionString = connStr;
                options.Credential = new DefaultAzureCredential();
                options.SamplingRatio = (float)builder.Configuration.GetValue("OTEL_TRACES_SAMPLER_ARG", 0.01);
            });
        }

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            otel.UseOtlpExporter();
        }

        return builder;
    }

    static IHostApplicationBuilder AddDefaultHealthChecks(
        this IHostApplicationBuilder builder,
        ServiceDefaultsOptions options)
    {
        var healthChecks = builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);
        options.ConfigureDependencyChecks?.Invoke(healthChecks);

        return builder;
    }
}
