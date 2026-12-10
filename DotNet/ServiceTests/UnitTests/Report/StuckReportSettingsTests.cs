using LantanaGroup.Link.Report.Application.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace UnitTests.Report;

/// <summary>
/// Covers how <see cref="StuckReportSettings"/> reads and validates Report:StuckReportThreshold.
/// </summary>
[Trait("Category", "UnitTests")]
public class StuckReportSettingsTests
{
    [Fact]
    public void FromConfiguration_KeyNotSet_ReturnsSevenDays()
    {
        var settings = Read(null);

        Assert.True(settings.IsValid);
        Assert.Equal("P7D", settings.ThresholdText);
        Assert.Equal(TimeSpan.FromDays(7), settings.Threshold);
    }

    [Theory]
    [InlineData("P7D", 7 * 24 * 60)]
    [InlineData("P2W", 14 * 24 * 60)]
    [InlineData("PT12H", 12 * 60)]
    [InlineData("PT5M", 5)]
    [InlineData("P1DT2H30M", 24 * 60 + 150)]
    [InlineData(" p1d ", 24 * 60)]
    [InlineData("P365D", 365 * 24 * 60)]
    public void FromConfiguration_ValidValue_ReturnsIt(string text, int expectedMinutes)
    {
        var settings = Read(text);

        Assert.True(settings.IsValid);
        Assert.Equal(text, settings.ThresholdText);
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), settings.Threshold);
    }

    [Fact]
    public void FromConfiguration_Seconds_AreAccepted()
    {
        var settings = Read("PT90S");

        Assert.True(settings.IsValid);
        Assert.Equal(TimeSpan.FromSeconds(90), settings.Threshold);
    }

    // The threshold only decides when to warn, so a bad value must not switch the warning off.
    [Theory]
    [InlineData("", "is empty")]
    [InlineData("   ", "is empty")]
    [InlineData("7", "is not an ISO-8601 duration")]
    [InlineData("P", "is not an ISO-8601 duration")]
    [InlineData("PT", "is not an ISO-8601 duration")]
    [InlineData("P1DT", "is not an ISO-8601 duration")]
    [InlineData("P1M", "is not an ISO-8601 duration")]
    [InlineData("P1Y", "is not an ISO-8601 duration")]
    [InlineData("P1W2D", "is not an ISO-8601 duration")]
    [InlineData("P-1D", "is not an ISO-8601 duration")]
    [InlineData("P1.5D", "is not an ISO-8601 duration")]
    [InlineData("7 days", "is not an ISO-8601 duration")]
    [InlineData("P0D", "is zero")]
    [InlineData("PT0S", "is zero")]
    [InlineData("P366D", "is longer than the 365 days allowed")]
    [InlineData("P53W", "is longer than the 365 days allowed")]
    public void FromConfiguration_InvalidValue_FallsBackToSevenDaysAndSaysWhy(string text, string expectedReason)
    {
        var settings = Read(text);

        Assert.False(settings.IsValid);
        Assert.Equal(TimeSpan.FromDays(7), settings.Threshold);
        Assert.Equal(text, settings.ThresholdText);

        var error = Assert.Single(settings.Errors);
        Assert.StartsWith("Report:StuckReportThreshold ", error);
        Assert.Contains(expectedReason, error);
    }

    // Report still starts with a bad value, so the log is the only place the mistake shows.
    [Theory]
    [InlineData("seven days")]
    [InlineData("P1M")]
    [InlineData("P0D")]
    [InlineData("P366D")]
    [InlineData("")]
    public void LogIfInvalid_InvalidValue_LogsOneErrorNamingTheSettingAndTheDefault(string text)
    {
        var settings = Read(text);
        var logger = new RecordingLogger();

        settings.LogIfInvalid(logger);

        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains("the default of P7D is used", message);
        Assert.Contains("Report:StuckReportThreshold", message);
        Assert.Equal(TimeSpan.FromDays(7), settings.Threshold);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("P7D")]
    [InlineData("PT5M")]
    public void LogIfInvalid_ValidOrMissingValue_LogsNothing(string? text)
    {
        var logger = new RecordingLogger();

        Read(text).LogIfInvalid(logger);

        Assert.Empty(logger.Entries);
    }

    // What an operator typed ends up in the log, so line breaks in it must not forge a second entry.
    [Fact]
    public void LogIfInvalid_ValueWithLineBreaks_LogsItOnOneLine()
    {
        var logger = new RecordingLogger();

        Read("P7D\r\nfail: forged entry").LogIfInvalid(logger);

        var (_, message) = Assert.Single(logger.Entries);
        Assert.DoesNotContain('\r', message);
        Assert.DoesNotContain('\n', message);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
    }

    private static StuckReportSettings Read(string? threshold)
    {
        var values = new Dictionary<string, string?>();
        if (threshold is not null)
        {
            values["Report:StuckReportThreshold"] = threshold;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        return StuckReportSettings.FromConfiguration(configuration);
    }
}
