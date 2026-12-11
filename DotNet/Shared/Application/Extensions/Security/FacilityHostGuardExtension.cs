using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LantanaGroup.Link.Shared.Application.Extensions.Security;

public static class FacilityHostGuardExtension
{
    /// <summary>
    /// Registers <see cref="IFacilityHostGuard"/> and the settings it reads.
    /// </summary>
    public static IServiceCollection AddFacilityHostGuard(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<FacilityConnectionSettings>(
            configuration.GetSection(FacilityConnectionSettings.SectionName));
        services.TryAddSingleton<IFacilityHostGuard, FacilityHostGuard>();

        return services;
    }
}
