using System.Text.Json;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Report;

namespace UnitTests.Shared;

/// <summary>
/// The retention status as it crosses a service boundary. Submission, Tenant and the Java services read
/// Report's schedule as JSON and compare the status by name, so the name on the wire is the contract.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportRetentionStatusTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // Report registers no string-enum converter of its own. Without the attribute on the enum this is 2.
    [Theory]
    [InlineData(ReportRetentionStatus.None, "None")]
    [InlineData(ReportRetentionStatus.PendingDeletion, "PendingDeletion")]
    [InlineData(ReportRetentionStatus.Scrubbed, "Scrubbed")]
    public void ReportSchedule_SerializesTheStatusByName(ReportRetentionStatus status, string expected)
    {
        var json = JsonSerializer.Serialize(new ReportScheduleApiModel { RetentionStatus = status }, Web);

        Assert.Contains($"\"retentionStatus\":\"{expected}\"", json);
    }

    // This is the whole of the BFF's mapping: it reads Report's answer straight into its own model.
    [Fact]
    public void ListSummary_ReadsTheStatusFromAReportSchedule()
    {
        var json = JsonSerializer.Serialize(
            new ReportScheduleApiModel { Id = Guid.NewGuid(), RetentionStatus = ReportRetentionStatus.Scrubbed }, Web);

        var summary = JsonSerializer.Deserialize<ScheduledReportListSummary>(json, Web);

        Assert.Equal(ReportRetentionStatus.Scrubbed, summary!.RetentionStatus);
    }

    [Theory]
    [InlineData("{\"retentionStatus\":\"Scrubbed\"}", ReportRetentionStatus.Scrubbed)]
    [InlineData("{\"retentionStatus\":\"PendingDeletion\"}", ReportRetentionStatus.PendingDeletion)]
    [InlineData("{\"retentionStatus\":\"None\"}", ReportRetentionStatus.None)]
    [InlineData("{\"RetentionStatus\":\"scrubbed\"}", ReportRetentionStatus.Scrubbed)]
    [InlineData("{\"retentionStatus\":1}", ReportRetentionStatus.PendingDeletion)]
    [InlineData("{\"retentionStatus\":2}", ReportRetentionStatus.Scrubbed)]
    [InlineData("{\"retentionStatus\":\"2\"}", ReportRetentionStatus.Scrubbed)]
    public void ReadRetentionStatus_ReadsTheStatus(string json, ReportRetentionStatus expected)
    {
        using var schedule = JsonDocument.Parse(json);

        Assert.Equal(expected, ReportRetentionStatusExtensions.ReadRetentionStatus(schedule.RootElement));
    }

    // A Report that predates the field does not send it, and cannot have started a cleanup.
    [Theory]
    [InlineData("{\"payloadRootUri\":\"root\"}")]
    [InlineData("{\"retentionStatus\":null}")]
    [InlineData("{\"retentionStatus\":\"SomethingNewer\"}")]
    [InlineData("{\"retentionStatus\":99}")]
    [InlineData("[]")]
    public void ReadRetentionStatus_MissingOrUnknown_ReadsAsNone(string json)
    {
        using var schedule = JsonDocument.Parse(json);

        Assert.Equal(ReportRetentionStatus.None, ReportRetentionStatusExtensions.ReadRetentionStatus(schedule.RootElement));
    }

    [Fact]
    public void OnlyPendingDeletionAndScrubbed_CloseOffTheClinicalData()
    {
        Assert.False(ReportRetentionStatus.None.BlocksClinicalData());
        Assert.Null(ReportRetentionStatus.None.ClinicalDataUnavailableDetail());

        Assert.True(ReportRetentionStatus.PendingDeletion.BlocksClinicalData());
        Assert.Equal(ReportRetentionStatusExtensions.PendingDeletionDetail,
            ReportRetentionStatus.PendingDeletion.ClinicalDataUnavailableDetail());

        Assert.True(ReportRetentionStatus.Scrubbed.BlocksClinicalData());
        Assert.Equal(ReportRetentionStatusExtensions.ScrubbedDetail,
            ReportRetentionStatus.Scrubbed.ClinicalDataUnavailableDetail());
    }
}
