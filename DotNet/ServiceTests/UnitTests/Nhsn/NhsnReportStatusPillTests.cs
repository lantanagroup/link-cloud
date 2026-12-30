using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using ReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;

namespace UnitTests.Nhsn
{
    /// <summary>
    /// The status pill the NHSN App shows for a report, worked out from the report status the Report service
    /// returns in the report summary (LEGLINK-1236). The app knows four values: Pending, Complete, Failed and
    /// Cancelled.
    /// </summary>
    [Trait("Category", "UnitTests")]
    public class NhsnReportStatusPillTests
    {
        // A report whose submission was skipped has finished its work, so it reads the same as a submitted
        // one: the facility-facing wording has no separate value for it (LEGLINK-1009).
        [Theory]
        [InlineData(ReportStatus.Pending, "Pending")]
        [InlineData(ReportStatus.Completed, "Complete")]
        [InlineData(ReportStatus.CompletedNotSubmitted, "Complete")]
        [InlineData(ReportStatus.Failure, "Failed")]
        [InlineData(ReportStatus.Canceled, "Cancelled")]
        public void ToUiStatus_MapsEachReportStatus(ReportStatus status, string expected)
        {
            Assert.Equal(expected, ReportGateway.ToUiStatus(status));
        }

        // No summary, or a report with no report status recorded. It must not silently read Pending.
        [Fact]
        public void ToUiStatus_NoStatus_ReadsFailed()
        {
            Assert.Equal("Failed", ReportGateway.ToUiStatus(null));
        }

        // A value added to the report status later has to be given a pill on purpose.
        [Fact]
        public void ToUiStatus_CoversEveryReportStatus()
        {
            Assert.Equal(
                new[]
                {
                    ReportStatus.Pending, ReportStatus.Completed, ReportStatus.CompletedNotSubmitted,
                    ReportStatus.Failure, ReportStatus.Canceled
                },
                Enum.GetValues<ReportStatus>());
        }
    }
}
