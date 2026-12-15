using FluentAssertions;
using Link.UI.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Link.UI.Tests;

public class LinkUiHostIdentityTests
{
    [Fact]
    public void Shipped_settings_select_the_shared_label_and_keep_LinkUI_telemetry()
    {
        var configuration = Config(
            ("ServiceInformation:ServiceName", "Link Automation UI"),
            ("ServiceInformation:ServiceConfigName", "LinkUI"));

        LinkUiHostIdentity.AppConfigurationLabel(configuration).Should().Be("Link Automation UI");
        LinkUiHostIdentity.TelemetryServiceName(configuration).Should().Be("LinkUI");
    }

    [Fact]
    public void Changing_the_label_does_not_change_the_telemetry_name()
    {
        var configuration = Config(
            ("ServiceInformation:ServiceName", "Other Label"),
            ("ServiceInformation:ServiceConfigName", "LinkUI"));

        LinkUiHostIdentity.AppConfigurationLabel(configuration).Should().Be("Other Label");
        LinkUiHostIdentity.TelemetryServiceName(configuration).Should().Be("LinkUI");
    }

    [Fact]
    public void Changing_the_telemetry_name_does_not_change_the_label()
    {
        var configuration = Config(
            ("ServiceInformation:ServiceName", "Link Automation UI"),
            ("ServiceInformation:ServiceConfigName", "OtherUI"));

        LinkUiHostIdentity.AppConfigurationLabel(configuration).Should().Be("Link Automation UI");
        LinkUiHostIdentity.TelemetryServiceName(configuration).Should().Be("OtherUI");
    }

    [Fact]
    public void Missing_values_use_the_fallbacks()
    {
        var configuration = Config();

        LinkUiHostIdentity.AppConfigurationLabel(configuration).Should().Be(LinkUiHostIdentity.DefaultAppConfigurationLabel);
        LinkUiHostIdentity.TelemetryServiceName(configuration).Should().Be(LinkUiHostIdentity.DefaultTelemetryServiceName);
    }

    private static IConfiguration Config(params (string Key, string? Value)[] entries)
    {
        var values = entries.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
