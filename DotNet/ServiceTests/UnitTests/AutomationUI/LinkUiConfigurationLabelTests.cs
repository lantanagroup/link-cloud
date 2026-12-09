using System.Text.Json;
using FluentAssertions;

namespace UnitTests.AutomationUI;

/// <summary>
/// Link.UI selects the same App Configuration label as Automation.UI.
/// Telemetry stays on ServiceConfigName and the Loki component label, which differ.
/// </summary>
[Trait("Category", "UnitTests")]
public class LinkUiConfigurationLabelTests
{
    private const string SharedLabel = "Link Automation UI";

    [Theory]
    [InlineData("DotNet/Link.UI/appsettings.json")]
    [InlineData("DotNet/Link.UI/appsettings.Docker.json")]
    public void ShippedServiceName_IsTheSharedAppConfigurationLabel(string relativePath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoFile(relativePath)));
        var info = document.RootElement.GetProperty("ServiceInformation");

        info.GetProperty("ServiceName").GetString().Should().Be(SharedLabel);
        info.GetProperty("ServiceConfigName").GetString().Should().Be("LinkUI");
    }

    [Fact]
    public void ShippedLinkUiSettings_LeaveTestRailOff()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoFile("DotNet/Link.UI/appsettings.json")));
        var enabled = document.RootElement
            .GetProperty("Automation")
            .GetProperty("TestRail")
            .GetProperty("Enabled")
            .GetBoolean();

        enabled.Should().BeFalse();
    }

    [Fact]
    public void ShippedLokiComponent_StaysDistinctFromAutomationUi()
    {
        LokiComponent(RepoFile("DotNet/Link.UI/appsettings.json")).Should().Be("LinkUI");
        LokiComponent(RepoFile("DotNet/Automation.UI/appsettings.json")).Should().Be("AutomationUI");

        using var automation = JsonDocument.Parse(File.ReadAllText(RepoFile("DotNet/Automation.UI/appsettings.json")));
        var info = automation.RootElement.GetProperty("ServiceInformation");
        info.GetProperty("ServiceName").GetString().Should().Be(SharedLabel);
        info.GetProperty("ServiceConfigName").GetString().Should().Be("AutomationUI");
    }

    [Fact]
    public void Startup_ReadsServiceNameOnce_AndTelemetryReadsServiceConfigName()
    {
        var program = File.ReadAllText(RepoFile("DotNet/Link.UI/Program.cs"));

        CountLiteral(program, "ServiceInformation:ServiceName").Should().Be(1);
        program.Should().Contain(".GetSection(\"ServiceInformation:ServiceName\")");
        program.Should().Contain("?? \"Link Automation UI\"");

        var telemetryAt = program.IndexOf("builder.Services.AddLinkTelemetry(", StringComparison.Ordinal);
        telemetryAt.Should().BeGreaterThanOrEqualTo(0);
        var telemetry = program[telemetryAt..];
        var close = telemetry.IndexOf("});", StringComparison.Ordinal);
        close.Should().BeGreaterThan(0);
        var call = telemetry[..(close + 3)];
        call.Should().Contain("ServiceInformation:ServiceConfigName");
        call.Should().NotContain("ServiceInformation:ServiceName");
    }

    [Fact]
    public void Catalog_SharesTheLabelAndLeavesTestRailOffWithoutAccess()
    {
        var catalog = File.ReadAllText(RepoFile("app-config.yaml"));

        catalog.Should().Contain("AutomationUI:          { label: \"Link Automation UI\"");
        catalog.Should().Contain("LinkUI:                { label: \"Link Automation UI\"");
        catalog.Should().NotContain("label: \"Link UI\"");

        var count = 0;
        var index = 0;
        const string key = "key: \"Automation:TestRail:Enabled\"";
        while ((index = catalog.IndexOf(key, index, StringComparison.Ordinal)) >= 0)
        {
            var next = catalog.IndexOf("\n    - key:", index + key.Length, StringComparison.Ordinal);
            var window = catalog[index..(next < 0 ? catalog.Length : next)];
            window.Should().Contain("defaultValue: \"false\"");
            window.Should().Contain("false by default");
            window.Should().Contain("should be left false in environments that have no TestRail access");
            count++;
            index += key.Length;
        }

        count.Should().Be(2);
    }

    private static int CountLiteral(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static string LokiComponent(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var sink in document.RootElement.GetProperty("Serilog").GetProperty("WriteTo").EnumerateArray())
        {
            if (sink.GetProperty("Name").GetString() != "GrafanaLoki")
                continue;

            foreach (var label in sink.GetProperty("Args").GetProperty("labels").EnumerateArray())
            {
                if (label.GetProperty("key").GetString() == "component")
                    return label.GetProperty("value").GetString() ?? "";
            }
        }

        throw new InvalidOperationException($"No Loki component label in {path}.");
    }

    private static string RepoFile(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not find {relativePath} by walking up from {AppContext.BaseDirectory}.");
    }
}
