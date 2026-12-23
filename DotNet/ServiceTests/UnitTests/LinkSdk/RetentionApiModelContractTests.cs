using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using ServiceScope = LantanaGroup.Link.Report.Domain.Enums.RetentionParticipantScope;
using ServiceStatus = LantanaGroup.Link.Report.Domain.Enums.RetentionCleanupStatus;

namespace UnitTests.LinkSdk;

/// <summary>
/// Pins the SDK's copies of the retention models to the ones the Report service serves.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionApiModelContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 18, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void Enums_Always_DeclareTheSameNames()
    {
        Assert.Equal(Enum.GetNames<ServiceStatus>(), Enum.GetNames<RetentionCleanupStatus>());
        Assert.Equal(Enum.GetNames<ServiceScope>(), Enum.GetNames<RetentionParticipantScope>());
    }

    [Fact]
    public void RunDetail_EveryPropertySet_SurvivesTheSdkModel()
    {
        AssertSameJson<RetentionRunDetailModel, RetentionRunDetailApiModel>(new RetentionRunDetailModel
        {
            RunId = Guid.NewGuid(),
            InitiatedBy = RetentionInitiatedBy.Manual,
            InitiatedByUserName = "Pat Admin",
            Window = "P3M",
            CutoffDateTime = Now.AddMonths(-3),
            Status = ServiceStatus.Partial,
            IsActive = true,
            StartedDateTime = Now,
            CompletedDateTime = Now.AddMinutes(1),
            ReportCount = 2,
            Cleanups =
            [
                new RetentionRunCleanupModel
                {
                    RetentionCleanupId = Guid.NewGuid(),
                    Status = ServiceStatus.Failed,
                    IsActive = true,
                    FailureReason = "No service was asked.",
                    InitiatedDateTime = Now,
                    CompletedDateTime = Now.AddMinutes(2),
                    ReportCount = 3,
                    Services =
                    [
                        new RetentionRunServiceModel
                        {
                            ServiceName = "Report",
                            Scope = ServiceScope.Cutoff,
                            Status = ServiceStatus.Completed,
                            IsActive = true,
                            PendingCount = 4,
                            CompletedCount = 5,
                            FailedCount = 6,
                            RecordsAffected = 7,
                            CompletedDateTime = Now.AddMinutes(3),
                            Failures = [new RetentionRunFailureModel(Guid.NewGuid(), "facility-a", "Delete failed.")]
                        }
                    ]
                }
            ]
        });
    }

    [Fact]
    public void RunStarted_EveryPropertySet_SurvivesTheSdkModel()
    {
        AssertSameJson<RetentionRunStartedModel, RetentionRunStartedApiModel>(new RetentionRunStartedModel
        {
            RunId = Guid.NewGuid(),
            Window = "P90D",
            CutoffDateTime = Now,
            CleanupCount = 1,
            ReportCount = 2,
            SkippedReportCount = 3
        });
    }

    [Fact]
    public void Settings_EveryPropertySet_SurvivesTheSdkModel()
    {
        AssertSameJson<RetentionSettingsModel, RetentionSettingsApiModel>(new RetentionSettingsModel("P3M", 36, 1095));
    }

    // Reads the service's JSON into the SDK's model and writes it again. A property that only one side has, or that
    // the two name differently, changes the JSON.
    private static void AssertSameJson<TService, TSdk>(TService served)
    {
        var json = JsonSerializer.Serialize(served, Options);

        var read = JsonSerializer.Deserialize<TSdk>(json, Options);

        var written = JsonSerializer.Serialize(read, Options);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(written)),
                    $"Served: {json}\nRead by the SDK as: {written}");
    }
}
