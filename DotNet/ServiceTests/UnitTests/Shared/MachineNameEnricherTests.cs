using System.Xml.Linq;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Events;

namespace UnitTests.Shared;

/// <summary>
/// The machine name is a JSON property on each .NET service log, loaded from appsettings.
/// The enricher assembly is Serilog:Using:2 and WithMachineName is Serilog:Enrich.
/// Development and Docker files must not drop either one.
/// </summary>
[Trait("Category", "UnitTests")]
public class MachineNameEnricherTests
{
    private const string EnricherAssembly = "Serilog.Enrichers.Environment";

    private static readonly string[] ServiceAppSettingsRelative =
    [
        Path.Combine("DotNet", "Account", "appsettings.json"),
        Path.Combine("DotNet", "Admin.BFF", "appsettings.json"),
        Path.Combine("DotNet", "Audit", "appsettings.json"),
        Path.Combine("DotNet", "Automation.UI", "appsettings.json"),
        Path.Combine("DotNet", "Census", "appsettings.json"),
        Path.Combine("DotNet", "DataAcquisition", "appsettings.json"),
        Path.Combine("DotNet", "DataAcquisition.AcquisitionWorker", "appsettings.json"),
        Path.Combine("DotNet", "Normalization", "appsettings.json"),
        Path.Combine("DotNet", "Notification", "appsettings.json"),
        Path.Combine("DotNet", "QueryDispatch", "appsettings.json"),
        Path.Combine("DotNet", "Report", "appsettings.json"),
        Path.Combine("DotNet", "Submission", "appsettings.json"),
        Path.Combine("DotNet", "Tenant", "appsettings.json"),
        Path.Combine("DotNet", "Terminology", "appsettings.json"),
        Path.Combine("nhsn", "NHSN-App-BFF", "appsettings.json")
    ];

    public static IEnumerable<object[]> ServiceAppSettings()
    {
        foreach (var relative in ServiceAppSettingsRelative)
            yield return [relative];
    }

    public static IEnumerable<object[]> EnvironmentOverlays()
    {
        var root = RepoRoot();
        foreach (var relative in ServiceAppSettingsRelative)
        {
            var directory = Path.GetDirectoryName(relative)!;
            foreach (var name in new[] { "appsettings.Development.json", "appsettings.Docker.json" })
            {
                var overlay = Path.Combine(directory, name);
                if (File.Exists(Path.Combine(root, overlay)))
                    yield return [relative, overlay];
            }
        }
    }

    [Fact]
    public void Service_list_is_the_logging_services()
    {
        var root = RepoRoot();
        ServiceAppSettingsRelative.Should().HaveCount(15);
        foreach (var relative in ServiceAppSettingsRelative)
            File.Exists(Path.Combine(root, relative)).Should().BeTrue(relative);
    }

    [Fact]
    public void Package_version_is_pinned_centrally()
    {
        var props = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Packages.props"));
        props.Should().Contain("""<PackageVersion Include="Serilog.Enrichers.Environment" Version="2.3.0" />""");
    }

    [Theory]
    [MemberData(nameof(ServiceAppSettings))]
    public void Appsettings_add_machine_name_without_making_it_a_label(string relativePath)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(RepoRoot(), relativePath))
            .Build();

        AssertMachineName(configuration, relativePath);
        ProjectReferencesTheEnricher(relativePath);
    }

    [Theory]
    [MemberData(nameof(EnvironmentOverlays))]
    public void Environment_file_does_not_drop_the_enricher(string baseRelative, string overlayRelative)
    {
        var root = RepoRoot();
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(root, baseRelative))
            .AddJsonFile(Path.Combine(root, overlayRelative))
            .Build();

        AssertMachineName(configuration, overlayRelative);
    }

    private static void AssertMachineName(IConfiguration configuration, string source)
    {
        configuration["Serilog:Using:0"].Should().Be("Serilog.Sinks.Console", source);
        configuration["Serilog:Using:1"].Should().Be("Serilog.Sinks.Grafana.Loki", source);
        configuration["Serilog:Using:2"].Should().Be(EnricherAssembly, source);

        configuration.GetSection("Serilog:Enrich").GetChildren()
            .Select(child => child.Value)
            .Should().ContainSingle(source)
            .Which.Should().Be("WithMachineName");

        var labelValues = configuration.AsEnumerable()
            .Where(pair => pair.Key.Contains("propertiesAsLabels", StringComparison.Ordinal))
            .Select(pair => pair.Value)
            .Where(value => value is not null)
            .ToList();
        labelValues.Should().NotContain("MachineName");
        labelValues.Should().OnlyContain(value => value == "app" || value == "component");

        configuration.AsEnumerable()
            .Where(pair => pair.Key.Contains(":labels:", StringComparison.Ordinal)
                && pair.Key.EndsWith(":key", StringComparison.Ordinal))
            .Select(pair => pair.Value)
            .Should().NotContain("MachineName");

        var slim = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Serilog:Using:0"] = configuration["Serilog:Using:2"],
                ["Serilog:Enrich:0"] = "WithMachineName"
            })
            .Build();

        LogEvent? captured = null;
        using var logger = new LoggerConfiguration()
            .ReadFrom.Configuration(slim)
            .WriteTo.Sink(new CaptureSink(logEvent => captured = logEvent))
            .CreateLogger();

        logger.Information("machine name check");

        captured.Should().NotBeNull(source);
        var machineName = captured!.Properties["MachineName"].Should().BeOfType<ScalarValue>().Subject;
        machineName.Value.Should().Be(Environment.MachineName);
    }

    private static void ProjectReferencesTheEnricher(string appSettingsRelative)
    {
        var directory = Path.GetDirectoryName(Path.Combine(RepoRoot(), appSettingsRelative))!;
        var project = Directory.GetFiles(directory, "*.csproj").Single();
        ReferencesTheEnricher(project, depth: 0).Should().BeTrue(appSettingsRelative);
    }

    private static bool ReferencesTheEnricher(string projectPath, int depth)
    {
        var document = XDocument.Load(projectPath);
        if (document.Descendants().Any(element =>
                element.Name.LocalName == "PackageReference"
                && string.Equals((string?)element.Attribute("Include"), EnricherAssembly, StringComparison.Ordinal)))
            return true;

        if (depth >= 1)
            return false;

        var directory = Path.GetDirectoryName(projectPath)!;
        foreach (var reference in document.Descendants().Where(element => element.Name.LocalName == "ProjectReference"))
        {
            var include = (string?)reference.Attribute("Include");
            if (string.IsNullOrWhiteSpace(include))
                continue;

            // These project files store the path with backslashes. That is not a separator on Linux.
            var normalized = include.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            var referenced = Path.GetFullPath(Path.Combine(directory, normalized));
            if (File.Exists(referenced) && ReferencesTheEnricher(referenced, depth + 1))
                return true;
        }

        return false;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props"))
                && Directory.Exists(Path.Combine(dir.FullName, "DotNet")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not find the repository root from the test output directory.");
    }
}
