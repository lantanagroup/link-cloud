using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers what a manual run adds to the shared batch loop: the initiator on each cleanup, and a caller that
/// goes away in the middle of a batch. <see cref="RetentionCheckTests"/> covers the rest of the loop.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionCleanupRequesterTests
{
    private readonly Mock<IRetentionEligibilityQuery> _query = new();
    private readonly Mock<IRetentionCleanupManager> _manager = new();
    private readonly Mock<IRetentionCheckRequestedPublisher> _publisher = new();

    [Fact]
    public async Task RequestAsync_ManualRun_RecordsTheUserAndTheWindow()
    {
        SetupBatches(1);
        RetentionCleanupRequest? captured = null;
        SetupCreate(request => captured = request);
        var run = Run();

        var outcome = await CreateRequester().RequestAsync(run, CancellationToken.None, CancellationToken.None);

        Assert.Equal(new RetentionRunOutcome(1, 1, 0), outcome);
        Assert.NotNull(captured);
        Assert.Equal(run.RunId, captured.RunId);
        Assert.Equal(RetentionInitiatedBy.Manual, captured.InitiatedBy);
        Assert.Equal("user-1", captured.InitiatedByUserId);
        Assert.Equal("Pat Admin", captured.InitiatedByUserName);
        Assert.Equal(RetentionMode.Scrub, captured.Mode);
        Assert.Equal(1, Assert.Single(captured.Reports).RetentionWindow!.Count);
    }

    [Fact]
    public async Task RequestAsync_CallerCancelsInsideABatch_SendsThatBatchAndThenStops()
    {
        using var caller = new CancellationTokenSource();
        using var host = new CancellationTokenSource();
        SetupBatches(2);
        SetupCreate(_ => caller.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateRequester().RequestAsync(Run(), caller.Token, host.Token));

        _manager.Verify(m => m.CreateAsync(It.IsAny<RetentionCleanupRequest>(), host.Token), Times.Once);
        _publisher.Verify(p => p.PublishAsync(It.IsAny<RetentionCheckRequestedValue>(), host.Token), Times.Once);
        _manager.Verify(m => m.RecordSentAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), host.Token),
                        Times.Once);
    }

    [Fact]
    public async Task RequestAsync_InvalidParticipants_ReturnsTheReason()
    {
        SetupBatches(1);
        _manager
            .Setup(m => m.CreateAsync(It.IsAny<RetentionCleanupRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RetentionCleanupCreation
            {
                RetentionCleanupId = Guid.NewGuid(),
                Status = RetentionCleanupStatus.Failed,
                FailureReason = "Retention:Participants is invalid."
            });

        var outcome = await CreateRequester().RequestAsync(Run(), CancellationToken.None, CancellationToken.None);

        Assert.Equal(new RetentionRunOutcome(0, 0, 0, "Retention:Participants is invalid."), outcome);
    }

    private static RetentionRunRequest Run()
    {
        return new RetentionRunRequest
        {
            RunId = Guid.NewGuid(),
            Window = new RetentionWindow { Unit = RetentionWindowUnit.Days, Count = 1 },
            CutoffDateTime = new DateTimeOffset(2026, 12, 17, 0, 0, 0, TimeSpan.Zero),
            InitiatedBy = RetentionInitiatedBy.Manual,
            InitiatedByUserId = "user-1",
            InitiatedByUserName = "Pat Admin"
        };
    }

    private RetentionCleanupRequester CreateRequester()
    {
        return new RetentionCleanupRequester(
            RetentionCheckSettings.FromConfiguration(new ConfigurationBuilder().Build()),
            _query.Object,
            _manager.Object,
            _publisher.Object,
            TimeProvider.System,
            NullLogger<RetentionCleanupRequester>.Instance);
    }

    private void SetupBatches(int count)
    {
        var remaining = count;

        _query
            .Setup(q => q.FindAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => remaining-- > 0
                ? [new RetentionEligibleReport(Guid.NewGuid(), "facility-a")]
                : []);
    }

    private void SetupCreate(Action<RetentionCleanupRequest> onCreate)
    {
        _manager
            .Setup(m => m.CreateAsync(It.IsAny<RetentionCleanupRequest>(), It.IsAny<CancellationToken>()))
            .Callback((RetentionCleanupRequest request, CancellationToken _) => onCreate(request))
            .ReturnsAsync((RetentionCleanupRequest request, CancellationToken _) => new RetentionCleanupCreation
            {
                RetentionCleanupId = Guid.NewGuid(),
                Status = RetentionCleanupStatus.InProgress,
                IncludedReportScheduleIds = request.Reports.Select(r => r.ReportScheduleId).ToList(),
                Request = new RetentionCheckRequestedValue
                {
                    RetentionCleanupId = "cleanup-1",
                    InitiatedBy = request.InitiatedBy,
                    InitiatedDateTime = request.CutoffDateTime,
                    Mode = request.Mode,
                    CutoffDateTime = request.CutoffDateTime,
                    Reports = []
                }
            });
    }
}
