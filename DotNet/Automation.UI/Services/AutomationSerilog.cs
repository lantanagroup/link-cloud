using Serilog;
using Serilog.Enrichers.Span;
using Serilog.Events;
using Serilog.Exceptions;

namespace Automation.UI.Services;

/// <summary>
/// Serilog setup copied from the other .NET services. An empty Grafana Loki URI is a no-op
/// so a local run still starts. The sink is enabled only when some GrafanaLoki entry has a URI,
/// which is how App Configuration and compose already point the other services at Loki.
/// That console fallback does not read configuration, so it calls WithMachineName directly.
/// The other branch reads WithMachineName from appsettings.
/// </summary>
public static class AutomationSerilog
{
    public static bool HasLokiSink(IConfiguration configuration)
    {
        foreach (var child in configuration.GetSection("Serilog:WriteTo").GetChildren())
        {
            if (!string.Equals(child["Name"], "GrafanaLoki", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrWhiteSpace(child["Args:uri"]))
                return true;
        }

        return false;
    }

    public static void Use(WebApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();

        LoggerConfiguration loggerConfiguration;
        if (HasLokiSink(builder.Configuration))
        {
            loggerConfiguration = new LoggerConfiguration().ReadFrom.Configuration(builder.Configuration);
        }
        else
        {
            loggerConfiguration = ConsoleFallback();
        }

        Log.Logger = loggerConfiguration
            .Filter.ByExcluding("RequestPath like '/health%'")
            .Filter.ByExcluding("RequestPath like '/swagger%'")
            .Enrich.WithExceptionDetails()
            .Enrich.FromLogContext()
            .Enrich.WithSpan()
            .Enrich.With<ActivityEnricher>()
            .CreateLogger();

        builder.Logging.AddSerilog(Log.Logger, dispose: true);
    }

    /// <summary>
    /// Console logging for a run with no Grafana Loki URI. This branch does not read
    /// configuration, so the machine name has to be applied here.
    /// </summary>
    internal static LoggerConfiguration ConsoleFallback() =>
        new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.WithMachineName()
            .WriteTo.Console();
}
