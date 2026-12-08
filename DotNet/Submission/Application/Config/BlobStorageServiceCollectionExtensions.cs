using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LantanaGroup.Link.Submission.Application.Config;

/// <summary>
/// Registers the internal and external blob storage settings Submission reads and submits payloads with.
/// </summary>
public static class BlobStorageServiceCollectionExtensions
{
    /// <summary>
    /// Binds both blob storage sections and stops the host from starting without a connection string or
    /// container name in either.
    /// </summary>
    public static IServiceCollection AddBlobStorageSettings(this IServiceCollection services,
                                                            IConfiguration configuration)
    {
        AddRequiredBlobSettings<InternalBlobStorageSettings>(services, configuration, InternalBlobStorageSettings.Key);
        AddRequiredBlobSettings<ExternalBlobStorageSettings>(services, configuration, ExternalBlobStorageSettings.Key);

        return services;
    }

    private static void AddRequiredBlobSettings<TSettings>(IServiceCollection services,
                                                           IConfiguration configuration,
                                                           string key)
        where TSettings : BlobStorageSettings
    {
        // Without these the service starts and only fails on its first submission, which for a monthly report
        // can be weeks after the deploy. Fail at startup instead.
        services.AddOptions<TSettings>()
            .Bind(configuration.GetSection(key))
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.ConnectionString),
                      $"{key}:ConnectionString is required.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.BlobContainerName),
                      $"{key}:BlobContainerName is required.")
            .ValidateOnStart();
    }
}
