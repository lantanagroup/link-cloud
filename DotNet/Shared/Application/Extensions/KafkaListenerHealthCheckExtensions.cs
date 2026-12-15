using LantanaGroup.Link.Shared.Application.Health;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace LantanaGroup.Link.Shared.Application.Extensions;

/// <summary>
/// Registers the Kafka listener health check and maps the liveness endpoint that runs it.
/// See dev-docs/kafka-listener-loops.md.
/// </summary>
public static class KafkaListenerHealthCheckExtensions
{
    /// <summary>
    /// The route of the liveness endpoint. Point a Kubernetes liveness probe here, never at <c>/health</c>.
    /// </summary>
    public const string LivenessPath = "/health/live";

    /// <summary>
    /// Adds the Kafka listener check, tagged for liveness, and binds its settings from the
    /// <c>KafkaListenerHealth</c> section.
    /// </summary>
    public static IHealthChecksBuilder AddKafkaListenersHealthCheck(this IHealthChecksBuilder builder,
                                                                    IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        builder.Services
            .AddOptions<KafkaListenerHealthSettings>()
            .Bind(configuration.GetSection(ConfigurationConstants.AppSettings.KafkaListenerHealth))
            .Validate(settings => settings.TryGetMaxBusyTime(out _),
                      "KafkaListenerHealth:MaxBusyTime must be an ISO 8601 duration greater than zero, " +
                      "such as PT10M.")
            .ValidateOnStart();

        builder.Services.TryAddSingleton(TimeProvider.System);

        return builder.AddCheck<KafkaListenersHealthCheck>(HealthCheckNames.KafkaListeners,
                                                           tags: [HealthCheckTags.Liveness]);
    }

    /// <summary>
    /// Maps <see cref="LivenessPath"/> to run only the checks tagged for liveness, so a database or broker outage
    /// doesn't fail it.
    /// </summary>
    public static IEndpointConventionBuilder MapLivenessHealthChecks(
        this IEndpointRouteBuilder endpoints,
        Func<HttpContext, HealthReport, Task> responseWriter)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(responseWriter);

        return endpoints.MapHealthChecks(LivenessPath,
                                         new HealthCheckOptions
                                         {
                                             Predicate = registration =>
                                                 registration.Tags.Contains(HealthCheckTags.Liveness),
                                             ResponseWriter = responseWriter
                                         });
    }
}
