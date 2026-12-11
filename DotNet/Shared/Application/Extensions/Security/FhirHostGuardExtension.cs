using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LantanaGroup.Link.Shared.Application.Extensions.Security;

public static class FhirHostGuardExtension
{
    /// <summary>
    /// Registers <see cref="IFhirHostGuard"/> and the settings it reads.
    /// </summary>
    public static IServiceCollection AddFhirHostGuard(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<FhirServerConnectionSettings>(
            configuration.GetSection(FhirServerConnectionSettings.SectionName));
        services.TryAddSingleton<IFhirHostGuard, FhirHostGuard>();

        return services;
    }
}
