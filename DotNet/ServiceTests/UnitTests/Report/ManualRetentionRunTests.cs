using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers a manual retention run: when it is refused, the window and cutoff it uses, and how its outcome is
/// reported.
/// </summary>
[Trait("Category", "UnitTests")]
public class ManualRetentionRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 15, 0, 0, TimeSpan.Zero);

    private readonly Mock<IRetentionRunLock> _runLock = new();
    private readonly Mock<IAsyncDisposable> _heldLock = new();
    private readonly Mock<IRetentionRunQuery> _query = new();
    private readonly Mock<IRetentionCleanupRequester> _requester = new();
    private readonly Mock<IHostApplicationLifetime> _lifetime = new();
    private RetentionRunRequest? _requested;

    public ManualRetentionRunTests()
    {
        _runLock
            .Setup(l => l.TryAcquireAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(_heldLock.Object);
        SetupOutcome(new RetentionRunOutcome(1, 2, 0));
    }

    [Fact]
    public async Task RequestAsync_NoWindow_UsesTheConfiguredOne()
    {
        var result = await RequestAsync(null);

        Assert.Equal(ManualRetentionRunStatus.Started, result.Status);
        Assert.NotNull(_requested);
        Assert.Equal(RetentionWindowUnit.Months, _requested.Window.Unit);
        Assert.Equal(3, _requested.Window.Count);
        Assert.Equal(new DateTimeOffset(2026, 9, 18, 15, 0, 0, TimeSpan.Zero), _requested.CutoffDateTime);
    }

    [Fact]
    public async Task RequestAsync_WindowGiven_BuildsAManualRunForTheUser()
    {
        var result = await RequestAsync(new RetentionWindow { Unit = RetentionWindowUnit.Days, Count = 1 });

        Assert.Equal(ManualRetentionRunStatus.Started, result.Status);
        Assert.NotNull(_requested);
        Assert.Equal(Now.AddDays(-1), _requested.CutoffDateTime);
        Assert.Equal(RetentionInitiatedBy.Manual, _requested.InitiatedBy);
        Assert.Equal("user-1", _requested.InitiatedByUserId);
        Assert.Equal("Pat Admin", _requested.InitiatedByUserName);
        Assert.NotEqual(Guid.Empty, _requested.RunId);
    }

    [Fact]
    public async Task RequestAsync_Called_StopsInsideABatchOnlyWithTheHost()
    {
        using var caller = new CancellationTokenSource();
        using var host = new CancellationTokenSource();
        _lifetime
            .SetupGet(l => l.ApplicationStopping)
            .Returns(host.Token);

        await CreateRun().RequestAsync(null, "user-1", "Pat Admin", caller.Token);

        _requester.Verify(r => r.RequestAsync(It.IsAny<RetentionRunRequest>(), caller.Token, host.Token),
                          Times.Once);
    }

    [Fact]
    public async Task RequestAsync_AnotherRunIsActive_IsRefusedAndReleasesTheLock()
    {
        var active = new ActiveRetentionRun(Guid.NewGuid(), Now.AddHours(-1));
        _query
            .Setup(q => q.FindActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(active);

        var result = await RequestAsync(null);

        Assert.Equal(ManualRetentionRunStatus.Refused, result.Status);
        Assert.Equal(active, result.ActiveRun);
        _requester.VerifyNoOtherCalls();
        _heldLock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task RequestAsync_LockNotTaken_IsRefused()
    {
        _runLock
            .Setup(l => l.TryAcquireAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAsyncDisposable?)null);

        var result = await RequestAsync(null);

        Assert.Equal(ManualRetentionRunStatus.Refused, result.Status);
        Assert.Null(result.ActiveRun);
        _requester.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RequestAsync_InvalidSettings_FailsWithoutTakingTheLock()
    {
        var result = await RequestAsync(null, new Dictionary<string, string?> { ["Retention:Window"] = "P4Y" });

        Assert.Equal(ManualRetentionRunStatus.Failed, result.Status);
        Assert.Contains("'P4Y' is 48 months", result.FailureReason);
        _runLock.VerifyNoOtherCalls();
        _requester.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RequestAsync_NoReportEligible_SaysSo()
    {
        SetupOutcome(new RetentionRunOutcome(0, 0, 0));

        var result = await RequestAsync(null);

        Assert.Equal(ManualRetentionRunStatus.NothingEligible, result.Status);
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public async Task RequestAsync_StoppedBeforeAnyCleanup_FailsWithTheReason()
    {
        SetupOutcome(new RetentionRunOutcome(0, 0, 0, "Retention:Participants is invalid."));

        var result = await RequestAsync(null);

        Assert.Equal(ManualRetentionRunStatus.Failed, result.Status);
        Assert.Equal("Retention:Participants is invalid.", result.FailureReason);
    }

    [Fact]
    public async Task RequestAsync_RequesterThrows_ReleasesTheLock()
    {
        _requester
            .Setup(r => r.RequestAsync(It.IsAny<RetentionRunRequest>(),
                                       It.IsAny<CancellationToken>(),
                                       It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker unreachable"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAsync(null));

        _heldLock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    private Task<ManualRetentionRunResult> RequestAsync(RetentionWindow? window,
                                                        Dictionary<string, string?>? values = null)
    {
        return CreateRun(values).RequestAsync(window, "user-1", "Pat Admin", CancellationToken.None);
    }

    private ManualRetentionRun CreateRun(Dictionary<string, string?>? values = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values ?? [])
            .Build();

        return new ManualRetentionRun(RetentionCheckSettings.FromConfiguration(configuration),
                                      _runLock.Object,
                                      _query.Object,
                                      _requester.Object,
                                      _lifetime.Object,
                                      new FakeTimeProvider(Now),
                                      NullLogger<ManualRetentionRun>.Instance);
    }

    private void SetupOutcome(RetentionRunOutcome outcome)
    {
        _requester
            .Setup(r => r.RequestAsync(It.IsAny<RetentionRunRequest>(),
                                       It.IsAny<CancellationToken>(),
                                       It.IsAny<CancellationToken>()))
            .Callback((RetentionRunRequest run, CancellationToken _, CancellationToken _) => _requested = run)
            .ReturnsAsync(outcome);
    }
}
