using Microsoft.Extensions.Configuration;

namespace Link.UI.Services;

/// <summary>
/// The App Configuration label and the telemetry service name are separate reads.
/// ServiceName selects the shared label. ServiceConfigName is the OpenTelemetry name.
/// </summary>
public static class LinkUiHostIdentity
{
    public const string DefaultAppConfigurationLabel = "Link Automation UI";
    public const string DefaultTelemetryServiceName = "LinkUI";

    public static string AppConfigurationLabel(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetSection("ServiceInformation:ServiceName").Get<string>()
            ?? DefaultAppConfigurationLabel;
    }

    public static string TelemetryServiceName(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration["ServiceInformation:ServiceConfigName"]
            ?? DefaultTelemetryServiceName;
    }
}
