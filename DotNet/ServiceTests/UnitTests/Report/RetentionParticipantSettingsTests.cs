using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using UnitTests.Shared.Auditing;

namespace UnitTests.Report;

/// <summary>
/// Covers how the participant's settings are read, and that the name Report answers under is the one the
/// default participant list expects.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionParticipantSettingsTests
{
    [Fact]
    public void ServiceName_Always_IsInTheDefaultParticipantList()
    {
        Assert.Equal("Report", ReportConstants.RetentionParticipantServiceName);
        Assert.Contains(RetentionParticipants.Default,
                        p => p.ServiceName == ReportConstants.RetentionParticipantServiceName);
    }

    [Theory]
    [InlineData(null, 16)]
    [InlineData("1", 1)]
    [InlineData(" 32 ", 32)]
    [InlineData("128", 128)]
    public void FromConfiguration_ValidOrMissing_ReturnsItWithoutAnError(string? configured, int expected)
    {
        var settings = Read(configured);

        Assert.Equal(expected, settings.BlobDeleteParallelism);
        Assert.Null(settings.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("129")]
    [InlineData("many")]
    public void FromConfiguration_Invalid_UsesTheDefaultAndLogsAnError(string configured)
    {
        var logger = new CapturingLogger<RetentionParticipantSettings>();

        var settings = Read(configured);
        settings.LogIfInvalid(logger);

        Assert.Equal(16, settings.BlobDeleteParallelism);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("Retention:Participant:BlobDeleteParallelism", entry.Message);
    }

    private static RetentionParticipantSettings Read(string? configured)
    {
        var values = new Dictionary<string, string?>();
        if (configured is not null)
        {
            values["Retention:Participant:BlobDeleteParallelism"] = configured;
        }

        return RetentionParticipantSettings.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }
}
