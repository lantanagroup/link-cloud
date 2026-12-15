using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;

namespace UnitTests.Report;

/// <summary>
/// Every schedule endpoint answers with <see cref="ReportScheduleModel.ToApiModel"/>, so this is where a
/// report's retention status leaves Report (LEGLINK-1216). Reading it from the database is covered against
/// SQL Server in ReportScheduledManagerTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportScheduleModelRetentionTests
{
    [Theory]
    [InlineData(ReportRetentionStatus.None)]
    [InlineData(ReportRetentionStatus.PendingDeletion)]
    [InlineData(ReportRetentionStatus.Scrubbed)]
    public void ToApiModel_CarriesTheRetentionStatus(ReportRetentionStatus status)
    {
        var model = new ReportScheduleModel { Id = Guid.NewGuid(), FacilityId = "facility-a", RetentionStatus = status };

        Assert.Equal(status, model.ToApiModel().RetentionStatus);
    }

    [Fact]
    public void ANewSchedule_HasNeverBeenInACleanup()
    {
        Assert.Equal(ReportRetentionStatus.None, new ReportScheduleModel().RetentionStatus);
    }
}
