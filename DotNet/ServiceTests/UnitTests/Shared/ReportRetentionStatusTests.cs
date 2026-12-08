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

    // The models carry the status as the enum, so a name this build does not know used to throw and take the
    // whole response with it. The rest of the model must still be read.
    [Theory]
    [InlineData("\"Scrubbed\"", ReportRetentionStatus.Scrubbed)]
    [InlineData("\"pendingdeletion\"", ReportRetentionStatus.PendingDeletion)]
    [InlineData("2", ReportRetentionStatus.Scrubbed)]
    [InlineData("\"SomethingNewer\"", ReportRetentionStatus.None)]
    [InlineData("\"\"", ReportRetentionStatus.None)]
    [InlineData("99", ReportRetentionStatus.None)]
    [InlineData("1.5", ReportRetentionStatus.None)]
    [InlineData("null", ReportRetentionStatus.None)]
    [InlineData("true", ReportRetentionStatus.None)]
    [InlineData("{\"name\":\"Scrubbed\"}", ReportRetentionStatus.None)]
    [InlineData("[\"Scrubbed\"]", ReportRetentionStatus.None)]
    public void Models_ReadAnUnknownStatusAsNone_AndKeepTheRest(string statusJson, ReportRetentionStatus expected)
    {
        // The status comes first, so everything after it is read only if the status was stepped over cleanly.
        var json = "{\"retentionStatus\":" + statusJson +
                   ",\"id\":\"55555555-5555-5555-5555-555555555555\",\"facilityId\":\"facility-1\"}";

        var summary = JsonSerializer.Deserialize<ScheduledReportListSummary>(json, Web);
        var schedule = JsonSerializer.Deserialize<ReportScheduleApiModel>(json, Web);

        Assert.Equal(expected, summary!.RetentionStatus);
        Assert.Equal("facility-1", summary.FacilityId);
        Assert.Equal(expected, schedule!.RetentionStatus);
        Assert.Equal("facility-1", schedule.FacilityId);
    }

    // An HTTP response is read as it arrives, not from a finished string, and a reader that is not on its
    // last block refuses some operations. The padding makes the body longer than one block.
    [Theory]
    [InlineData("\"SomethingNewer\"")]
    [InlineData("null")]
    [InlineData("{\"name\":\"Scrubbed\",\"since\":[1,2,3]}")]
    [InlineData("[\"Scrubbed\",{\"a\":1}]")]
    public async System.Threading.Tasks.Task Models_ReadAnUnknownStatusAsNone_FromAResponseStillArriving(string statusJson)
    {
        var json = "{\"retentionStatus\":" + statusJson +
                   ",\"id\":\"55555555-5555-5555-5555-555555555555\",\"facilityId\":\"" + new string('f', 100_000) + "\"}";
        using var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));

        var summary = await JsonSerializer.DeserializeAsync<ScheduledReportListSummary>(body, Web);

        Assert.Equal(ReportRetentionStatus.None, summary!.RetentionStatus);
        Assert.Equal(100_000, summary.FacilityId.Length);
    }

    // The SDK client reads these models with the stock enum converter registered on its options, which
    // outranks a converter named on the enum. The one named on the property still wins.
    [Fact]
    public void Models_ReadAnUnknownStatusAsNone_WhenTheCallerRegistersTheStockEnumConverter()
    {
        var sdkLike = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };
        const string json = "{\"retentionStatus\":\"SomethingNewer\",\"id\":\"55555555-5555-5555-5555-555555555555\"}";

        Assert.Equal(ReportRetentionStatus.None, JsonSerializer.Deserialize<ReportScheduleApiModel>(json, sdkLike)!.RetentionStatus);
        Assert.Equal(ReportRetentionStatus.None, JsonSerializer.Deserialize<ScheduledReportListSummary>(json, sdkLike)!.RetentionStatus);
    }

    // A number that is not a status must not go out as a number: readers compare the name.
    [Fact]
    public void ReportSchedule_WritesAValueThatIsNotAStatusAsNone()
    {
        var json = JsonSerializer.Serialize(new ReportScheduleApiModel { RetentionStatus = (ReportRetentionStatus)99 }, Web);

        Assert.Contains("\"retentionStatus\":\"None\"", json);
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
