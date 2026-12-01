using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace HelloOrleons.Tests;

public class ServiceDefaultsTests
{
    [Test]
    public async Task AddServiceDefaultsRegistersDependencyHealthChecks()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.AddServiceDefaults(options =>
            options.ConfigureDependencyChecks = checks =>
                checks.AddCheck("dependency", () => HealthCheckResult.Unhealthy()));

        await using var app = builder.Build();
        var health = await app.Services
            .GetRequiredService<HealthCheckService>()
            .CheckHealthAsync();

        await Assert.That(health.Status).IsEqualTo(HealthStatus.Unhealthy);
        await Assert.That(health.Entries.ContainsKey("dependency")).IsTrue();
    }
}
