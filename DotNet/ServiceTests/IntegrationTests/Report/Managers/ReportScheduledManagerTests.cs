using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class ReportScheduledManagerTests
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ReportIntegrationTestFixture _fixture;

    public ReportScheduledManagerTests(ReportIntegrationTestFixture fixture)
    {
        _fixture = fixture;
        _scopeFactory = fixture.ScopeFactory;
    }

    #region Argument Validation Tests

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UpdateReportsDeletedStatusForFacility_WithNullOrWhitespaceFacilityId_ThrowsArgumentException(string? facilityId)
    {
        using var scope = _scopeFactory.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var act = async () => await sut.UpdateReportsDeletedStatusForFacility(facilityId!, true);

        var exception = await Assert.ThrowsAsync<ArgumentException>(act);
        Assert.Equal("facilityId", exception.ParamName);
    }

    #endregion

    #region Soft Delete (deleted = true) Tests

    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithSubmittedReport_WhenDeleted_SetsIsDeletedTrue()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.Submitted);

        await SeedAsync(context, report);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true);

        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
    }

    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithSubmittedReport_WhenDeleted_SetsModifyDate()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.Submitted);
        var beforeTest = DateTime.UtcNow;

        await SeedAsync(context, report);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true);

        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.NotNull(updated!.ModifyDate);
        Assert.True(updated.ModifyDate >= beforeTest);
    }

    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithScheduledReport_WhenDeleted_SetsIsDeletedTrue()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.Scheduled);

        await SeedAsync(context, report);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true);

        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
    }

    [Theory]
    [InlineData(ScheduleStatus.New, false)]
    [InlineData(ScheduleStatus.New, null)]
    [InlineData(ScheduleStatus.EndOfPeriod, false)]
    [InlineData(ScheduleStatus.EndOfPeriod, null)]
    public async Task UpdateReportsDeletedStatusForFacility_WithInProgressReport_WhenTornDown_SetsDeletionDatesAndStoresCanceled(
        ScheduleStatus status, bool? isDeleted)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, status);
        report.IsDeleted = isDeleted;

        await SeedAsync(context, report);

        // allowInProgress: the caller has stopped the pipeline and asks for running reports to go too.
        var before = DateTimeOffset.UtcNow;
        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true, allowInProgress: true);
        var after = DateTimeOffset.UtcNow;

        context.ChangeTracker.Clear();
        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
        // Deleting a report in progress is an abort, and the report records it.
        Assert.Equal(LifecycleReportStatus.Canceled, updated.ReportStatus);
        Assert.Equal(status, updated.Status);
        Assert.Null(updated.CompletedDate);
        Assert.NotNull(updated.SoftDeletedDate);
        Assert.InRange(updated.SoftDeletedDate.Value, before, after);
        Assert.Equal(TimeSpan.Zero, updated.SoftDeletedDate.Value.Offset);
        Assert.Equal(updated.SoftDeletedDate.Value.UtcDateTime, updated.ModifyDate);
    }

    [Theory]
    [InlineData(ScheduleStatus.New)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public async Task UpdateReportsDeletedStatusForFacility_WithInProgressReport_WhenDeletedAgain_PreservesDeletionDates(
        ScheduleStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        var report = CreateReport(facilityId, status, isDeleted: true, softDeletedDate: yesterday);
        report.ModifyDate = yesterday.UtcDateTime;

        await SeedAsync(context, report);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true);

        context.ChangeTracker.Clear();
        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
        Assert.Equal(yesterday, updated.SoftDeletedDate);
        Assert.Equal(yesterday.UtcDateTime, updated.ModifyDate);
    }

    #endregion

    #region Restore (deleted = false) Tests

    [Theory]
    [InlineData(ScheduleStatus.New, true)]
    [InlineData(ScheduleStatus.EndOfPeriod, true)]
    [InlineData(ScheduleStatus.Scheduled, false)]
    [InlineData(ScheduleStatus.Submitted, false)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted, false)]
    public async Task UpdateReportsDeletedStatusForFacility_AfterDelete_WhenRestored_OnlyRestoresEligibleStatuses(
        ScheduleStatus status, bool staysDeleted)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, status);
        report.ReportEndDate = DateTime.UtcNow.AddDays(1);
        var completedDate = status.IsTerminal() ? DateTimeOffset.UtcNow.AddDays(-1) : (DateTimeOffset?)null;
        report.CompletedDate = completedDate;
        await SeedAsync(context, report);

        // A report in progress goes only with a teardown, which records it as aborted. It then stays deleted.
        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true, allowInProgress: staysDeleted);
        context.ChangeTracker.Clear();
        var deletedReport = await context.ReportSchedule.FindAsync(report.Id);
        var deletionDate = deletedReport!.SoftDeletedDate;
        var modifyDate = deletedReport.ModifyDate;

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: false);

        context.ChangeTracker.Clear();
        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.Equal(staysDeleted, updated!.IsDeleted);
        Assert.Equal(status, updated.Status);
        Assert.Equal(completedDate, updated.CompletedDate);
        if (staysDeleted)
        {
            Assert.NotNull(deletionDate);
            Assert.Equal(deletionDate, updated.SoftDeletedDate);
            Assert.Equal(modifyDate, updated.ModifyDate);
        }
        else
        {
            Assert.Null(updated.SoftDeletedDate);
        }
    }

    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithSubmittedReport_WhenNotDeleted_SetsIsDeletedFalse()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.Submitted, isDeleted: true);

        await SeedAsync(context, report);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: false);

        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.False(updated!.IsDeleted);
    }

    #endregion

    #region Mixed Status & SaveChanges Tests

    [Theory]
    [InlineData(ScheduleStatus.Submitted)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted)]
    public async Task UpdateReportsDeletedStatusForFacility_WithConcurrentCompletion_PreservesCompletion(
        ScheduleStatus terminalStatus)
    {
        using var deleteScope = _scopeFactory.CreateScope();
        var deleteContext = deleteScope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var deletingManager = deleteScope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod);
        var submits = terminalStatus == ScheduleStatus.Submitted;
        report.EnableSubmission = submits;
        await SeedAsync(deleteContext, report);
        // Its one patient has finished, but the report status has not been recalculated yet: it still reads Pending.
        await SeedPatientsAsync(deleteContext, report,
            submits ? PatientReportingStatus.Submitted : PatientReportingStatus.NotSubmitted);
        await deleteContext.ReportSchedule.FindAsync(report.Id);

        DateTimeOffset? completedDate;
        using (var workerScope = _scopeFactory.CreateScope())
        {
            var worker = workerScope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
            var model = await worker.SingleAsync(r => r.Id == report.Id);
            model.Status = terminalStatus;
            var completed = await worker.UpdateAsync(model, CancellationToken.None);
            completedDate = completed.CompletedDate;
        }

        await deletingManager.UpdateReportsDeletedStatusForFacility(report.FacilityId, deleted: true);

        using var verificationScope = _scopeFactory.CreateScope();
        var verificationContext = verificationScope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var updated = await verificationContext.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
        // The delete brought the report status up to date before deciding, so it was not refused as in progress.
        Assert.Equal(submits ? LifecycleReportStatus.Completed : LifecycleReportStatus.CompletedNotSubmitted, updated.ReportStatus);
        Assert.Equal(terminalStatus, updated.Status);
        Assert.NotNull(completedDate);
        Assert.Equal(completedDate, updated.CompletedDate);
        Assert.Null(updated.SoftDeletedDate);
    }

    [Theory]
    [InlineData(ScheduleStatus.New)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    [InlineData(ScheduleStatus.Scheduled)]
    [InlineData(ScheduleStatus.Submitted)]
    public async Task UpdateReportsDeletedStatusForFacility_WhenDeleted_LeavesOtherFacilitiesUntouched(ScheduleStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var target = CreateReport(facilityId, status);
        var other = CreateReport(Guid.NewGuid().ToString(), status);
        await SeedAsync(context, target, other);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true, allowInProgress: true);

        context.ChangeTracker.Clear();
        Assert.True((await context.ReportSchedule.FindAsync(target.Id))!.IsDeleted);
        var unchanged = await context.ReportSchedule.FindAsync(other.Id);
        Assert.False(unchanged!.IsDeleted);
        Assert.Equal(other.ReportStatus, unchanged.ReportStatus);
        Assert.Null(unchanged.SoftDeletedDate);
        Assert.Null(unchanged.ModifyDate);
    }

    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithMixedStatuses_WhenTornDown_HandlesEachStatusCorrectly()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var scheduledReport = CreateReport(facilityId, ScheduleStatus.Scheduled);
        var endOfPeriodReport = CreateReport(facilityId, ScheduleStatus.EndOfPeriod, isDeleted: false);
        var newReport = CreateReport(facilityId, ScheduleStatus.New, isDeleted: false);
        var submittedReport = CreateReport(facilityId, ScheduleStatus.Submitted);

        await SeedAsync(context, scheduledReport, endOfPeriodReport, newReport, submittedReport);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true, allowInProgress: true);

        context.ChangeTracker.Clear();
        var updatedScheduled = await context.ReportSchedule.FindAsync(scheduledReport.Id);
        var updatedEndOfPeriod = await context.ReportSchedule.FindAsync(endOfPeriodReport.Id);
        var updatedNew = await context.ReportSchedule.FindAsync(newReport.Id);
        var updatedSubmitted = await context.ReportSchedule.FindAsync(submittedReport.Id);

        Assert.True(updatedScheduled!.IsDeleted);
        Assert.True(updatedEndOfPeriod!.IsDeleted);
        Assert.True(updatedNew!.IsDeleted);
        Assert.True(updatedSubmitted!.IsDeleted);
        // Only the reports that were in progress are recorded as aborted. The others keep their status.
        Assert.Equal(LifecycleReportStatus.Pending, updatedScheduled.ReportStatus);
        Assert.Equal(LifecycleReportStatus.Canceled, updatedEndOfPeriod.ReportStatus);
        Assert.Equal(LifecycleReportStatus.Canceled, updatedNew.ReportStatus);
        Assert.Equal(LifecycleReportStatus.Completed, updatedSubmitted.ReportStatus);
    }

    /// <summary>
    /// LEGLINK-1236: deleting a facility is a soft delete, like cleaning up a report, and a report in progress
    /// is never cleaned up. While one is in progress the whole delete is refused and nothing is changed: not the
    /// running report, and not the facility's other reports either. Canceled is not written.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateReportsDeletedStatusForFacility_WithAReportInProgress_IsRefusedAndChangesNothing(bool withPatientInFlight)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var running = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var periodOpen = CreateReport(facilityId, ScheduleStatus.Scheduled);
        var finished = CreateReport(facilityId, ScheduleStatus.Submitted);
        await SeedAsync(context, running, periodOpen, finished);
        if (withPatientInFlight)
        {
            // Otherwise it has no patients yet: a report that was only just generated.
            await SeedPatientsAsync(context, running, PatientReportingStatus.Validation);
        }

        var ex = await Assert.ThrowsAsync<FacilityReportsDeleteRefusedException>(() =>
            sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true));

        Assert.Contains("1 report(s) are currently in progress", ex.Message);
        context.ChangeTracker.Clear();
        foreach (var report in new[] { running, periodOpen, finished })
        {
            var stored = await context.ReportSchedule.FindAsync(report.Id);
            Assert.NotEqual(true, stored!.IsDeleted);
            Assert.Equal(report.ReportStatus, stored.ReportStatus);
            Assert.Null(stored.SoftDeletedDate);
            Assert.Null(stored.ModifyDate);
        }
    }

    /// <summary>
    /// A report can start after the check, while the delete is under way. The delete is still refused, and it
    /// still changes nothing: the reports it had already marked are not deleted, and the end-of-period job it
    /// had removed is put back, so the report it belongs to still reaches the end of its period.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_AReportStartsDuringTheDelete_IsRefusedAndUndoesWhatItDid()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var periodOpen = CreateReport(facilityId, ScheduleStatus.Scheduled);
        periodOpen.ReportEndDate = DateTimeOffset.UtcNow.AddDays(3);
        var finished = CreateReport(facilityId, ScheduleStatus.Submitted);
        await SeedAsync(context, periodOpen, finished);

        // Removing the end-of-period job happens after the check and before the reports are marked, so a
        // report added here is one that started during the delete. Matched on this report's id only, because
        // the mock is shared with the other tests.
        var lateRunner = CreateReport(facilityId, ScheduleStatus.New);
        _fixture.QuartzJobHelperMock
            .Setup(q => q.DeleteJob(periodOpen.Id.ToString(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                using var otherScope = _scopeFactory.CreateScope();
                await SeedAsync(otherScope.ServiceProvider.GetRequiredService<ReportDbContext>(), lateRunner);
            });

        var ex = await Assert.ThrowsAsync<FacilityReportsDeleteRefusedException>(() =>
            sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true));

        Assert.Contains("currently in progress", ex.Message);
        context.ChangeTracker.Clear();
        foreach (var report in new[] { periodOpen, finished, lateRunner })
        {
            var stored = await context.ReportSchedule.FindAsync(report.Id);
            Assert.NotEqual(true, stored!.IsDeleted);
            Assert.Equal(report.ReportStatus, stored.ReportStatus);
            Assert.Null(stored.SoftDeletedDate);
        }

        _fixture.QuartzJobHelperMock.Verify(q => q.ScheduleJob<LantanaGroup.Link.Report.Jobs.EndOfReportPeriodJob>(
            It.IsAny<IDictionary<string, object>>(),
            periodOpen.ReportEndDate,
            periodOpen.Id.ToString(),
            It.IsAny<string>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// A report can be past its end date with its end-of-period job still waiting, after a missed run or a
    /// retry. When the delete fails that job is put back too, at its own date, so the scheduler runs it at
    /// once. Left out, the report would wait for an end of period that never comes.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_TheDeleteFails_PutsBackAnOverdueJobToo()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var overdue = CreateReport(facilityId, ScheduleStatus.Scheduled);
        overdue.ReportEndDate = DateTimeOffset.UtcNow.AddHours(-1);
        await SeedAsync(context, overdue);

        // A report that starts while the delete is under way makes the delete fail after the job is removed.
        var lateRunner = CreateReport(facilityId, ScheduleStatus.New);
        _fixture.QuartzJobHelperMock
            .Setup(q => q.DeleteJob(overdue.Id.ToString(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                using var otherScope = _scopeFactory.CreateScope();
                await SeedAsync(otherScope.ServiceProvider.GetRequiredService<ReportDbContext>(), lateRunner);
            });

        await Assert.ThrowsAsync<FacilityReportsDeleteRefusedException>(() =>
            sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true));

        _fixture.QuartzJobHelperMock.Verify(q => q.ScheduleJob<LantanaGroup.Link.Report.Jobs.EndOfReportPeriodJob>(
            It.IsAny<IDictionary<string, object>>(),
            overdue.ReportEndDate,
            overdue.Id.ToString(),
            It.IsAny<string>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// An overdue job can run between the delete reading the report and removing its job. It is then not
    /// put back: a second run would repeat what the job sends.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_TheDeleteFails_DoesNotPutBackAJobThatHasRun()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var overdue = CreateReport(facilityId, ScheduleStatus.Scheduled);
        overdue.ReportEndDate = DateTimeOffset.UtcNow.AddHours(-1);
        await SeedAsync(context, overdue);

        // The job runs just before it is removed. The report is then in progress, so the delete is refused.
        _fixture.QuartzJobHelperMock
            .Setup(q => q.DeleteJob(overdue.Id.ToString(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                using var otherScope = _scopeFactory.CreateScope();
                await otherScope.ServiceProvider.GetRequiredService<ReportDbContext>().ReportSchedule
                    .Where(r => r.Id == overdue.Id)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.EndOfReportPeriodJobHasRun, true));
            });

        await Assert.ThrowsAsync<FacilityReportsDeleteRefusedException>(() =>
            sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true));

        _fixture.QuartzJobHelperMock.Verify(q => q.ScheduleJob<LantanaGroup.Link.Report.Jobs.EndOfReportPeriodJob>(
            It.IsAny<IDictionary<string, object>>(),
            It.IsAny<DateTimeOffset>(),
            overdue.Id.ToString(),
            It.IsAny<string>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// The decision is made on the report status and the end-of-period flag alone. The older schedule status
    /// is not read, so it can say anything.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_DecidesOnTheReportStatus_WhateverTheOlderStatusSays()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        // Older status says finished, report status says in progress: refused.
        var runningFacility = Guid.NewGuid().ToString();
        var running = CreateReport(runningFacility, ScheduleStatus.Submitted);
        running.ReportStatus = LifecycleReportStatus.Pending;
        await SeedAsync(context, running);
        await SeedPatientsAsync(context, running, PatientReportingStatus.Validation);

        await Assert.ThrowsAsync<FacilityReportsDeleteRefusedException>(() =>
            sut.UpdateReportsDeletedStatusForFacility(runningFacility, deleted: true));

        // Older status says in progress, report status says finished: deleted, and restorable.
        var finishedFacility = Guid.NewGuid().ToString();
        var finished = CreateReport(finishedFacility, ScheduleStatus.EndOfPeriod);
        finished.ReportStatus = LifecycleReportStatus.Failure;
        await SeedAsync(context, finished);

        await sut.UpdateReportsDeletedStatusForFacility(finishedFacility, deleted: true);

        context.ChangeTracker.Clear();
        var deleted = await context.ReportSchedule.FindAsync(finished.Id);
        Assert.True(deleted!.IsDeleted);
        Assert.Equal(LifecycleReportStatus.Failure, deleted.ReportStatus);

        await sut.UpdateReportsDeletedStatusForFacility(finishedFacility, deleted: false);

        context.ChangeTracker.Clear();
        Assert.False((await context.ReportSchedule.FindAsync(finished.Id))!.IsDeleted);
    }

    /// <summary>
    /// A report with no report status cannot be cleaned up, so the facility delete is refused, saying so. This
    /// is the state of a report from before the status existed, until it is backfilled.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithAReportThatHasNoReportStatus_IsRefusedSayingSo()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var noStatus = CreateReport(facilityId, ScheduleStatus.Submitted);
        noStatus.ReportStatus = null;
        var finished = CreateReport(facilityId, ScheduleStatus.Submitted);
        await SeedAsync(context, noStatus, finished);

        var ex = await Assert.ThrowsAsync<FacilityReportsDeleteRefusedException>(() =>
            sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true));

        Assert.Contains("1 report(s) have no report status", ex.Message);
        context.ChangeTracker.Clear();
        Assert.NotEqual(true, (await context.ReportSchedule.FindAsync(noStatus.Id))!.IsDeleted);
        Assert.NotEqual(true, (await context.ReportSchedule.FindAsync(finished.Id))!.IsDeleted);
    }

    /// <summary>
    /// Restoring a facility brings back the reports the restore rule allows. An aborted report stays deleted:
    /// one stored as Canceled, and one aborted before Canceled was stored (Pending with its end-of-period job
    /// run). A report with no report status stays deleted too.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WhenRestored_FollowsTheRestoreRule()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        ReportSchedule Deleted(ScheduleStatus olderStatus, LifecycleReportStatus? reportStatus, bool endOfPeriodJobHasRun)
        {
            var report = CreateReport(facilityId, olderStatus, isDeleted: true);
            report.ReportStatus = reportStatus;
            report.EndOfReportPeriodJobHasRun = endOfPeriodJobHasRun;
            return report;
        }

        var completed = Deleted(ScheduleStatus.Submitted, LifecycleReportStatus.Completed, true);
        var notSubmitted = Deleted(ScheduleStatus.CompletedNotSubmitted, LifecycleReportStatus.CompletedNotSubmitted, true);
        var failure = Deleted(ScheduleStatus.EndOfPeriod, LifecycleReportStatus.Failure, true);
        var periodOpen = Deleted(ScheduleStatus.Scheduled, LifecycleReportStatus.Pending, false);
        var canceled = Deleted(ScheduleStatus.Submitted, LifecycleReportStatus.Canceled, true);
        var abortedEarlier = Deleted(ScheduleStatus.Submitted, LifecycleReportStatus.Pending, true);
        var noStatus = Deleted(ScheduleStatus.Submitted, null, true);
        await SeedAsync(context, completed, notSubmitted, failure, periodOpen, canceled, abortedEarlier, noStatus);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: false);

        context.ChangeTracker.Clear();
        async Task<bool?> IsDeleted(ReportSchedule report) => (await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted;
        Assert.False(await IsDeleted(completed));
        Assert.False(await IsDeleted(notSubmitted));
        Assert.False(await IsDeleted(failure));
        Assert.False(await IsDeleted(periodOpen));
        Assert.True(await IsDeleted(canceled));
        Assert.True(await IsDeleted(abortedEarlier));
        Assert.True(await IsDeleted(noStatus));
    }

    /// <summary>
    /// The filter behind the facility delete check (<c>blocking=true</c>) runs in the database and picks only
    /// the reports in progress, by the report status and the end-of-period flag.
    /// </summary>
    [Fact]
    public async Task InProgressForFacility_ReturnsOnlyReportsInProgress()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var running = CreateReport(facilityId, ScheduleStatus.Submitted);
        running.ReportStatus = LifecycleReportStatus.Pending;
        var runningDeleted = CreateReport(facilityId, ScheduleStatus.EndOfPeriod, isDeleted: true);
        var periodOpen = CreateReport(facilityId, ScheduleStatus.Scheduled);
        var finished = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        finished.ReportStatus = LifecycleReportStatus.Completed;
        var noStatus = CreateReport(facilityId, ScheduleStatus.New);
        noStatus.ReportStatus = null;
        var otherFacility = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod);
        await SeedAsync(context, running, runningDeleted, periodOpen, finished, noStatus, otherFacility);

        var blocking = await sut.FindAsync(LantanaGroup.Link.Report.Domain.ReportScheduleFilters.InProgressForFacility(facilityId, includeDeleted: false));
        var withDeleted = await sut.FindAsync(LantanaGroup.Link.Report.Domain.ReportScheduleFilters.InProgressForFacility(facilityId, includeDeleted: true));

        Assert.Equal(running.Id, Assert.Single(blocking).Id);
        Assert.Equal(new[] { running.Id, runningDeleted.Id }.OrderBy(id => id), withDeleted.Select(r => r.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithMultipleSubmittedReports_UpdatesAllAndSavesOnce()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report1 = CreateReport(facilityId, ScheduleStatus.Submitted);
        var report2 = CreateReport(facilityId, ScheduleStatus.Submitted);

        await SeedAsync(context, report1, report2);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true);

        var updated1 = await context.ReportSchedule.FindAsync(report1.Id);
        var updated2 = await context.ReportSchedule.FindAsync(report2.Id);

        Assert.True(updated1!.IsDeleted);
        Assert.True(updated2!.IsDeleted);
    }

    #endregion

    #region Summary Tests

    [Fact]
    public async Task GetReportSummaries_WithMultipleReportTypes_ReturnsScheduleLevelCounts()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.Scheduled);
        report.ReportTypes.Add(new ScheduleReportType { ReportType = "type-a" });
        report.ReportTypes.Add(new ScheduleReportType { ReportType = "type-b" });
        report.ReportEntries.Add(new ReportEntry
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            PatientId = "patient-a",
            CreateDate = DateTime.UtcNow
        });
        report.ReportEntries.Add(new ReportEntry
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            PatientId = "patient-b",
            CreateDate = DateTime.UtcNow
        });
        report.ReportPopulations.Add(CreateReportPopulation(facilityId, "type-a", 2));
        report.ReportPopulations.Add(CreateReportPopulation(facilityId, "type-b", 1));

        await SeedAsync(context, report);

        var result = await sut.GetReportSummaries(facilityId, null, null, null, 10, 1);

        var summary = Assert.Single(result.Records);
        Assert.Equal(report.Id, Guid.Parse(summary.ReportScheduleId));
        Assert.Equal(["type-a", "type-b"], summary.ReportTypes);
        Assert.Equal(2, summary.PatientCount);
        Assert.Equal(3, summary.InitialPopulationCount);
    }

    #endregion

    #region Helper Methods

    #region Bypassed submission (LEGLINK-1083)

    /// <summary>
    /// Pins the EF behaviour the whole feature rests on. EnableSubmission is configured with
    /// HasDefaultValue(true), which makes EF infer ValueGeneratedOnAdd on top of the column's
    /// DEFAULT 1 constraint -- the classic shape of a bool that silently reverts to its store
    /// default on insert.
    ///
    /// It does not revert, because since EF Core 7 HasDefaultValue(v) also sets the property's
    /// sentinel to v: the value omitted from the INSERT is true, so an explicit false is sent.
    /// Nothing else covers this, and it is subtle enough that an EF upgrade or an edit to that
    /// one line could flip it without any other test noticing -- at which point bypassSubmission
    /// would be accepted, appear to work, and submit anyway.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddAsync_PersistsEnableSubmissionExactlyAsGiven(bool enableSubmission)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var model = new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-30),
            ReportEndDate = DateTimeOffset.UtcNow.AddDays(30),
            Frequency = Frequency.Adhoc,
            ReportTypes = { "DE-111" },
            Status = ScheduleStatus.New,
            EnableSubmission = enableSubmission,
            CreateDate = DateTime.UtcNow
        };

        await sut.AddAsync(model, CancellationToken.None);

        // Read through the raw entity rather than the manager, so a projection that happened to
        // default the value could not mask a bad write.
        context.ChangeTracker.Clear();
        var stored = await context.ReportSchedule.FindAsync(model.Id);

        Assert.NotNull(stored);
        Assert.Equal(enableSubmission, stored.EnableSubmission);
    }


    /// <summary>
    /// LEGLINK-1236: the summary's status is the report status as stored, so a bypassed report reads
    /// CompletedNotSubmitted. The facility-facing wording (LEGLINK-1009), where a bypassed report reads the
    /// same as a submitted one, is applied where it is shown: the NHSN App BFF maps both to Complete.
    /// </summary>
    [Fact]
    public async Task GetReportSummaries_WithCompletedNotSubmittedReport_ReturnsCompletedNotSubmitted()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.CompletedNotSubmitted);
        var lifecycleStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus.CompletedNotSubmitted;
        report.ReportStatus = lifecycleStatus;
        await SeedAsync(context, report);

        var result = await sut.GetReportSummaries(facilityId, null, null, null, 10, 1);

        var summary = Assert.Single(result.Records);
        Assert.Equal(lifecycleStatus, summary.Status);
        var detail = await sut.GetReportSummary(report.Id.ToString());
        Assert.NotNull(detail);
        Assert.Equal(lifecycleStatus, detail.Status);

        var schedules = await sut.FindAsync(r => r.Id == report.Id);
        var schedule = Assert.Single(schedules).ToApiModel();
        Assert.Equal(ScheduleStatus.CompletedNotSubmitted, schedule.Status);
        Assert.Equal(lifecycleStatus, schedule.ReportStatus);
    }

    /// <summary>
    /// LEGLINK-1236: the summary's status is read from the report status alone. The older schedule status is
    /// not read, so it can say anything, and a report with no report status has no status in its summary.
    /// </summary>
    [Fact]
    public async Task GetReportSummaries_ReturnsTheReportStatus_WhateverTheOlderStatusSays()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var failedThoughSubmitted = CreateReport(facilityId, ScheduleStatus.Submitted);
        failedThoughSubmitted.ReportStatus = LifecycleReportStatus.Failure;
        var pendingThoughBypassed = CreateReport(facilityId, ScheduleStatus.CompletedNotSubmitted);
        pendingThoughBypassed.ReportStatus = LifecycleReportStatus.Pending;
        var completedThoughEndOfPeriod = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        completedThoughEndOfPeriod.ReportStatus = LifecycleReportStatus.Completed;
        var noStatus = CreateReport(facilityId, ScheduleStatus.Submitted);
        noStatus.ReportStatus = null;
        await SeedAsync(context, failedThoughSubmitted, pendingThoughBypassed, completedThoughEndOfPeriod, noStatus);

        var records = (await sut.GetReportSummaries(facilityId, null, null, null, 10, 1)).Records;
        // SQL Server writes the id in upper case.
        LifecycleReportStatus? StatusOf(ReportSchedule report) =>
            records.Single(r => Guid.Parse(r.ReportScheduleId) == report.Id).Status;

        Assert.Equal(LifecycleReportStatus.Failure, StatusOf(failedThoughSubmitted));
        Assert.Equal(LifecycleReportStatus.Pending, StatusOf(pendingThoughBypassed));
        Assert.Equal(LifecycleReportStatus.Completed, StatusOf(completedThoughEndOfPeriod));
        Assert.Null(StatusOf(noStatus));
    }

    /// <summary>
    /// LEGLINK-1236: the status filter matches the report status. Each value returns its own reports, so a
    /// bypassed report is reached through CompletedNotSubmitted and a failed one through Failure. A deleted
    /// report is matched on the status it reached, so Canceled returns aborted reports only, and a report
    /// with no report status matches no value.
    /// </summary>
    [Fact]
    public async Task GetReportSummaries_FilteredByStatus_MatchesTheReportStatus()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        ReportSchedule With(LifecycleReportStatus? reportStatus, bool isDeleted = false)
        {
            // The older status says End Of Period for every one of them.
            var report = CreateReport(facilityId, ScheduleStatus.EndOfPeriod, isDeleted: isDeleted);
            report.ReportStatus = reportStatus;
            return report;
        }

        var pending = With(LifecycleReportStatus.Pending);
        var completed = With(LifecycleReportStatus.Completed);
        var completedCleanedUp = With(LifecycleReportStatus.Completed, isDeleted: true);
        var bypassed = With(LifecycleReportStatus.CompletedNotSubmitted);
        var failed = With(LifecycleReportStatus.Failure);
        var aborted = With(LifecycleReportStatus.Canceled, isDeleted: true);
        var noStatus = With(null);
        await SeedAsync(context, pending, completed, completedCleanedUp, bypassed, failed, aborted, noStatus);

        async Task<List<Guid>> FilteredBy(LifecycleReportStatus status) =>
            (await sut.GetReportSummaries(facilityId, status, null, null, 100, 1)).Records
                .Select(r => Guid.Parse(r.ReportScheduleId)).Order().ToList();

        Assert.Equal(new[] { pending.Id }, await FilteredBy(LifecycleReportStatus.Pending));
        Assert.Equal(new[] { completed.Id, completedCleanedUp.Id }.Order(), await FilteredBy(LifecycleReportStatus.Completed));
        Assert.Equal(new[] { bypassed.Id }, await FilteredBy(LifecycleReportStatus.CompletedNotSubmitted));
        Assert.Equal(new[] { failed.Id }, await FilteredBy(LifecycleReportStatus.Failure));
        Assert.Equal(new[] { aborted.Id }, await FilteredBy(LifecycleReportStatus.Canceled));
        Assert.Equal(7, (await sut.GetReportSummaries(facilityId, null, null, null, 100, 1)).Metadata.TotalCount);
    }

    /// <summary>
    /// LEGLINK-1236: the summary returns the report status as stored. A report cleaned up after finishing
    /// keeps the status it reached, an aborted report reads Canceled, and IsDeleted says both are deleted.
    /// Canceled is not given to every deleted report.
    /// </summary>
    [Fact]
    public async Task GetReportSummaries_DeletedReports_ReturnTheStoredReportStatusAndIsDeleted()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var finished = CreateReport(facilityId, ScheduleStatus.Submitted);
        var running = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var live = CreateReport(facilityId, ScheduleStatus.Submitted);
        await SeedAsync(context, finished);
        await SeedAsync(context, running);
        await SeedAsync(context, live);
        await SeedPatientsAsync(context, running, PatientReportingStatus.Validation);

        await sut.SoftDeleteByReportTrackingIdAsync(finished.Id);
        await sut.SoftDeleteByReportTrackingIdAsync(running.Id, allowInProgress: true);

        var records = (await sut.GetReportSummaries(facilityId, null, null, null, 10, 1)).Records;
        // SQL Server writes the id in upper case.
        ReportSummaryApiModel For(ReportSchedule report) => records.Single(r => Guid.Parse(r.ReportScheduleId) == report.Id);
        var cleanedUp = For(finished);
        var aborted = For(running);
        var notDeleted = For(live);

        Assert.Equal(LifecycleReportStatus.Completed, cleanedUp.Status);
        Assert.True(cleanedUp.IsDeleted);
        Assert.Equal(LifecycleReportStatus.Canceled, aborted.Status);
        Assert.True(aborted.IsDeleted);
        Assert.Equal(LifecycleReportStatus.Completed, notDeleted.Status);
        Assert.False(notDeleted.IsDeleted);

        var single = await sut.GetReportSummary(running.Id.ToString());
        Assert.Equal(LifecycleReportStatus.Canceled, single!.Status);
        Assert.True(single.IsDeleted);
    }

    /// <summary>
    /// Bulk soft-delete by facility only ever batched Submitted rows. Without the terminal
    /// set a bypassed report would be undeletable through this path.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WithCompletedNotSubmittedReport_SetsIsDeletedTrue()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.CompletedNotSubmitted);

        await SeedAsync(context, report);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true);

        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
    }

    /// <summary>
    /// Soft-delete by id refuses only reports still in progress. A bypassed report has
    /// finished, so it must be deletable.
    /// </summary>
    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_WithCompletedNotSubmittedReport_Succeeds()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.CompletedNotSubmitted);

        await SeedAsync(context, report);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id);

        context.ChangeTracker.Clear();
        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
    }

    [Theory]
    [InlineData(ScheduleStatus.New)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public async Task SoftDeleteByReportTrackingIdAsync_WithInProgressReport_Throws(ScheduleStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), status);
        await SeedAsync(context, report);

        // One patient still in flight, so the report really is in progress.
        await SeedPatientsAsync(context, report, PatientReportingStatus.Validation);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.SoftDeleteByReportTrackingIdAsync(report.Id));

        Assert.Contains("currently in progress", ex.Message);
        context.ChangeTracker.Clear();
        Assert.False((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    /// <summary>
    /// Deleting a report that is in progress is an abort, and the report records it: its status becomes
    /// Canceled, which the API returns and which keeps it from being restored.
    /// </summary>
    [Theory]
    [InlineData(ScheduleStatus.New)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public async Task SoftDeleteByReportTrackingIdAsync_WithInProgressReport_AllowInProgress_DeletesAndStoresCanceled(ScheduleStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), status);
        await SeedAsync(context, report);

        // One patient still in flight, so the report really is in progress.
        await SeedPatientsAsync(context, report, PatientReportingStatus.Validation);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id, allowInProgress: true);

        context.ChangeTracker.Clear();
        var aborted = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(aborted!.IsDeleted);
        Assert.Equal(LifecycleReportStatus.Canceled, aborted.ReportStatus);
        // The older status is left as it was.
        Assert.Equal(status, aborted.Status);

        var returned = await sut.SingleOrDefaultAsync(r => r.Id == report.Id);
        Assert.Equal(LifecycleReportStatus.Canceled, returned!.ToApiModel().ReportStatus);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.RestoreByReportTrackingIdAsync(report.Id));
        Assert.Contains(ReportStatusRules.RestoreBlockedDetail, ex.Message);
        Assert.Contains("is Canceled.", ex.Message);
    }

    /// <summary>
    /// A report that was only just generated has no patients yet. The status calculation answers Completed
    /// for a report with none, so a delete must not take that answer: the report is in progress. An abort
    /// records it as Canceled and a clean-up is refused.
    /// </summary>
    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_InProgressReportWithNoPatientsYet_AbortStoresCanceled()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.New);
        report.EnableSubmission = true;
        await SeedAsync(context, report);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id, allowInProgress: true);

        context.ChangeTracker.Clear();
        var aborted = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(aborted!.IsDeleted);
        Assert.Equal(LifecycleReportStatus.Canceled, aborted.ReportStatus);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.RestoreByReportTrackingIdAsync(report.Id));
    }

    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_InProgressReportWithNoPatientsYet_CleanUpIsRefused()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.New);
        report.EnableSubmission = true;
        await SeedAsync(context, report);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.SoftDeleteByReportTrackingIdAsync(report.Id));

        Assert.Contains("currently in progress", ex.Message);
        context.ChangeTracker.Clear();
        var stored = await context.ReportSchedule.FindAsync(report.Id);
        Assert.NotEqual(true, stored!.IsDeleted);
        Assert.Equal(LifecycleReportStatus.Pending, stored.ReportStatus);
    }

    /// <summary>
    /// The status is recalculated by a job every 30 seconds, so a report whose last patient has just finished
    /// can still be stored as Pending. A delete decides on the status as it is now, not as it was stored:
    /// the finished report is cleaned up, not refused as in progress, and an abort does not record it as
    /// Canceled, which could never be undone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SoftDeleteByReportTrackingIdAsync_ReportThatJustFinished_IsCleanedUpWithItsRealStatus(bool allowInProgress)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        // Stored as Pending with its end-of-period job run, though every patient is final.
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod);
        report.EnableSubmission = true;
        await SeedAsync(context, report);
        await SeedPatientsAsync(context, report, PatientReportingStatus.Submitted, PatientReportingStatus.NotReportable);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id, allowInProgress: allowInProgress);

        context.ChangeTracker.Clear();
        var deleted = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(deleted!.IsDeleted);
        Assert.Equal(LifecycleReportStatus.Completed, deleted.ReportStatus);

        // It finished, so it can come back.
        await sut.RestoreByReportTrackingIdAsync(report.Id);
        context.ChangeTracker.Clear();
        Assert.False((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    /// <summary>
    /// A report that is cleaned up keeps the status it had reached, whichever way the delete was asked for:
    /// only a report that is in progress is Canceled. The API returns that status with the report deleted.
    /// </summary>
    [Theory]
    // Still inside its reporting period.
    [InlineData(ScheduleStatus.Scheduled, LifecycleReportStatus.Pending, false)]
    [InlineData(ScheduleStatus.Scheduled, LifecycleReportStatus.Pending, true)]
    [InlineData(ScheduleStatus.Submitted, LifecycleReportStatus.Completed, false)]
    [InlineData(ScheduleStatus.Submitted, LifecycleReportStatus.Completed, true)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted, LifecycleReportStatus.CompletedNotSubmitted, false)]
    [InlineData(ScheduleStatus.EndOfPeriod, LifecycleReportStatus.Failure, false)]
    public async Task SoftDeleteByReportTrackingIdAsync_ReportNotInProgress_KeepsItsReportStatus(
        ScheduleStatus status, LifecycleReportStatus reportStatus, bool allowInProgress)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), status);
        report.ReportStatus = reportStatus;
        await SeedAsync(context, report);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id, allowInProgress: allowInProgress);

        context.ChangeTracker.Clear();
        var deleted = await sut.SingleOrDefaultAsync(r => r.Id == report.Id);
        Assert.True(deleted!.IsDeleted);
        Assert.Equal(reportStatus, deleted.ReportStatus);
        Assert.Equal(reportStatus, deleted.ToApiModel().ReportStatus);
        Assert.True(deleted.ToApiModel().IsDeleted);
    }

    /// <summary>
    /// LEGLINK-1236: the list is filtered by the report's lifecycle status. A report with no status matches no
    /// status filter, and the older status is not what is compared.
    /// </summary>
    [Fact]
    public async Task SearchAsync_ReportStatuses_ReturnsOnlyReportsInThoseStatuses()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var pending = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var completed = CreateReport(facilityId, ScheduleStatus.Submitted);
        var skipped = CreateReport(facilityId, ScheduleStatus.CompletedNotSubmitted);
        // Still EndOfPeriod by the older status, like the pending one.
        var failure = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        failure.ReportStatus = LifecycleReportStatus.Failure;
        var noStatus = CreateReport(facilityId, ScheduleStatus.Submitted);
        noStatus.ReportStatus = null;
        await SeedAsync(context, pending, completed, skipped, failure, noStatus);

        async Task<Guid[]> Search(params LifecycleReportStatus[] reportStatuses) =>
            [.. (await sut.SearchAsync(facilityId, null, null, null, null, null, null,
                includeDeleted: false, sortBy: null, sortOrder: null, pageSize: 10, pageNumber: 1,
                reportStatuses: reportStatuses)).Records.Select(r => r.Id).Order()];

        Assert.Equal([failure.Id], await Search(LifecycleReportStatus.Failure));
        Assert.Equal([pending.Id], await Search(LifecycleReportStatus.Pending));
        Assert.Equal(new[] { completed.Id, skipped.Id }.Order(),
            await Search(LifecycleReportStatus.Completed, LifecycleReportStatus.CompletedNotSubmitted));
        Assert.Empty(await Search(LifecycleReportStatus.Canceled));
        // No filter: every report, the one with no status included.
        Assert.Equal(5, (await Search()).Length);
    }

    [Theory]
    [InlineData(SortOrder.Ascending)]
    [InlineData(SortOrder.Descending)]
    public async Task SearchAsync_SortByReportStatus_OrdersByTheLifecycleStatus(SortOrder sortOrder)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var pending = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var completed = CreateReport(facilityId, ScheduleStatus.Submitted);
        var failure = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        failure.ReportStatus = LifecycleReportStatus.Failure;
        await SeedAsync(context, completed, failure, pending);

        var searched = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: "ReportStatus", sortOrder: sortOrder, pageSize: 10, pageNumber: 1);

        // The status is stored by name, so the order is alphabetical.
        string[] ascending = ["Completed", "Failure", "Pending"];
        Assert.Equal(sortOrder == SortOrder.Ascending ? ascending : ascending.Reverse(),
            searched.Records.Select(r => r.ReportStatus.ToString()));
    }

    /// <summary>
    /// LEGLINK-1236: clean up goes by the report's lifecycle status, and the older status is not consulted.
    /// A Failure report still carries the older EndOfPeriod, and it has finished, so it can be cleaned up.
    /// </summary>
    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_WithFailureReport_Succeeds_WhateverTheOlderStatusSays()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod);
        report.ReportStatus = LifecycleReportStatus.Failure;
        await SeedAsync(context, report);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id);

        context.ChangeTracker.Clear();
        Assert.True((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    /// <summary>
    /// The older status says the report finished; the lifecycle status says it is still in progress, and decides.
    /// </summary>
    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_PendingAfterItsPeriod_Throws_WhateverTheOlderStatusSays()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Submitted);
        report.ReportStatus = LifecycleReportStatus.Pending;
        await SeedAsync(context, report);

        // One patient still in flight, so the report really is in progress.
        await SeedPatientsAsync(context, report, PatientReportingStatus.Validation);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.SoftDeleteByReportTrackingIdAsync(report.Id));

        Assert.Contains("currently in progress", ex.Message);
        context.ChangeTracker.Clear();
        Assert.False((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    /// <summary>
    /// A report from before the lifecycle status existed has none until it is backfilled. Nothing is assumed
    /// about it: there is no falling back to the older status.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(LifecycleReportStatus.Canceled)]
    public async Task SoftDeleteByReportTrackingIdAsync_NoUsableReportStatus_Throws(LifecycleReportStatus? reportStatus)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Submitted);
        report.ReportStatus = reportStatus;
        await SeedAsync(context, report);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.SoftDeleteByReportTrackingIdAsync(report.Id));

        Assert.Contains($"its report status is {reportStatus?.ToString() ?? "not recorded"}", ex.Message);
        context.ChangeTracker.Clear();
        Assert.False((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    /// <summary>
    /// A deleted report comes back unless it was in progress when it was deleted. CompletedNotSubmitted
    /// finished without submission and was never mid flight (LEGLINK-2214).
    /// </summary>
    [Theory]
    [InlineData(ScheduleStatus.Scheduled)]
    [InlineData(ScheduleStatus.Submitted)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted)]
    public async Task RestoreByReportTrackingIdAsync_WithRestorableStatus_ClearsIsDeleted(ScheduleStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), status, isDeleted: true);
        await SeedAsync(context, report);

        await sut.RestoreByReportTrackingIdAsync(report.Id);

        context.ChangeTracker.Clear();
        Assert.False((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    /// <summary>
    /// A Failure report has finished, so it can be restored, though the older status beside it is EndOfPeriod.
    /// </summary>
    [Fact]
    public async Task RestoreByReportTrackingIdAsync_WithFailureReport_ClearsIsDeleted_WhateverTheOlderStatusSays()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod, isDeleted: true);
        report.ReportStatus = LifecycleReportStatus.Failure;
        await SeedAsync(context, report);

        await sut.RestoreByReportTrackingIdAsync(report.Id);

        context.ChangeTracker.Clear();
        Assert.False((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    // A report that was in progress when it was deleted is an aborted report.
    [Theory]
    [InlineData(ScheduleStatus.New)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    // The older status says it finished; the lifecycle status says it had not, and decides.
    [InlineData(ScheduleStatus.Submitted)]
    public async Task RestoreByReportTrackingIdAsync_DeletedMidFlight_ThrowsAndStaysDeleted(ScheduleStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), status, isDeleted: true);
        report.ReportStatus = LifecycleReportStatus.Pending;
        await SeedAsync(context, report);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.RestoreByReportTrackingIdAsync(report.Id));

        Assert.Contains(ReportStatusRules.RestoreBlockedDetail, ex.Message);
        Assert.Contains("is Pending.", ex.Message);
        context.ChangeTracker.Clear();
        Assert.True((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    [Fact]
    public async Task RestoreByReportTrackingIdAsync_NoReportStatus_ThrowsSayingSo_AndStaysDeleted()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Submitted, isDeleted: true);
        report.ReportStatus = null;
        await SeedAsync(context, report);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.RestoreByReportTrackingIdAsync(report.Id));

        Assert.Contains(ReportStatusRules.RestoreNoStatusDetail, ex.Message);
        context.ChangeTracker.Clear();
        Assert.True((await context.ReportSchedule.FindAsync(report.Id))!.IsDeleted);
    }

    #endregion

    #region Retention dates (LEGLINK-1245)

    [Theory]
    [InlineData(ScheduleStatus.Submitted, false)]
    [InlineData(ScheduleStatus.Submitted, true)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted, false)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted, true)]
    public async Task UpdateAsync_WithConcurrentFacilityDeletion_PreservesDeletionState(
        ScheduleStatus terminalStatus, bool trackBeforeDeletion)
    {
        using var workerScope = _scopeFactory.CreateScope();
        var workerContext = workerScope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var worker = workerScope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod);
        await SeedAsync(workerContext, report);

        var staleModel = await worker.SingleAsync(r => r.Id == report.Id);
        if (trackBeforeDeletion)
        {
            // A long-running worker may already track the row from an earlier update.
            await workerContext.ReportSchedule.FindAsync(report.Id);
        }

        DateTimeOffset? deletionDate;
        using (var deleteScope = _scopeFactory.CreateScope())
        {
            var deletingManager = deleteScope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
            // A report in progress is deleted with its facility only by a teardown (allowInProgress).
            await deletingManager.UpdateReportsDeletedStatusForFacility(report.FacilityId, deleted: true, allowInProgress: true);
            var deleteContext = deleteScope.ServiceProvider.GetRequiredService<ReportDbContext>();
            deleteContext.ChangeTracker.Clear();
            deletionDate = (await deleteContext.ReportSchedule.FindAsync(report.Id))!.SoftDeletedDate;
        }

        Assert.False(staleModel.IsDeleted);
        staleModel.Status = terminalStatus;
        var result = await worker.UpdateAsync(staleModel, CancellationToken.None);

        using var verificationScope = _scopeFactory.CreateScope();
        var verificationContext = verificationScope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var updated = await verificationContext.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
        Assert.NotNull(deletionDate);
        Assert.Equal(deletionDate, updated.SoftDeletedDate);
        Assert.Equal(terminalStatus, updated.Status);
        // The worker's late update does not undo the abort either.
        Assert.Equal(LifecycleReportStatus.Canceled, updated.ReportStatus);
        Assert.NotNull(updated.CompletedDate);
        Assert.True(result.IsDeleted);
        Assert.Equal(updated.SoftDeletedDate, result.SoftDeletedDate);
        Assert.Equal(updated.CompletedDate, result.CompletedDate);
    }

    /// <summary>
    /// The first write of a terminal status stamps CompletedDate. A later write with the same
    /// terminal status, which is what a regenerate produces, leaves it where it was.
    /// </summary>
    [Theory]
    [InlineData(ScheduleStatus.Submitted)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted)]
    public async Task UpdateAsync_StatusBecomesTerminal_SetsCompletedDateOnce(ScheduleStatus terminalStatus)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod);
        await SeedAsync(context, report);

        var before = DateTimeOffset.UtcNow;
        await sut.UpdateAsync(ToModel(report, terminalStatus), CancellationToken.None);
        var after = DateTimeOffset.UtcNow;

        context.ChangeTracker.Clear();
        var first = (await context.ReportSchedule.FindAsync(report.Id))!.CompletedDate;
        Assert.NotNull(first);
        Assert.InRange(first.Value, before, after);
        Assert.Equal(TimeSpan.Zero, first.Value.Offset);

        await Task.Delay(20);
        await sut.UpdateAsync(ToModel(report, terminalStatus), CancellationToken.None);

        context.ChangeTracker.Clear();
        Assert.Equal(first, (await context.ReportSchedule.FindAsync(report.Id))!.CompletedDate);
    }

    /// <summary>
    /// Moving between in-progress statuses is not completion, so no date is recorded.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_StatusStaysInProgress_LeavesCompletedDateNull()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Scheduled);
        await SeedAsync(context, report);

        await sut.UpdateAsync(ToModel(report, ScheduleStatus.EndOfPeriod), CancellationToken.None);

        context.ChangeTracker.Clear();
        Assert.Null((await context.ReportSchedule.FindAsync(report.Id))!.CompletedDate);
    }

    /// <summary>
    /// A report that has not finished gets its retention clock from the soft delete, in UTC.
    /// </summary>
    [Theory]
    [InlineData(ScheduleStatus.Scheduled, false)]
    [InlineData(ScheduleStatus.New, true)]
    [InlineData(ScheduleStatus.EndOfPeriod, true)]
    public async Task SoftDeleteByReportTrackingIdAsync_UnfinishedReport_SetsSoftDeletedDate(ScheduleStatus status, bool allowInProgress)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), status);
        await SeedAsync(context, report);

        var before = DateTimeOffset.UtcNow;
        await sut.SoftDeleteByReportTrackingIdAsync(report.Id, allowInProgress: allowInProgress);
        var after = DateTimeOffset.UtcNow;

        context.ChangeTracker.Clear();
        var softDeletedDate = (await context.ReportSchedule.FindAsync(report.Id))!.SoftDeletedDate;
        Assert.NotNull(softDeletedDate);
        Assert.InRange(softDeletedDate.Value, before, after);
        Assert.Equal(TimeSpan.Zero, softDeletedDate.Value.Offset);
    }

    /// <summary>
    /// A finished report ages from CompletedDate, so its soft delete records no date.
    /// </summary>
    [Theory]
    [InlineData(ScheduleStatus.Submitted)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted)]
    public async Task SoftDeleteByReportTrackingIdAsync_FinishedReport_LeavesSoftDeletedDateNull(ScheduleStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), status);
        await SeedAsync(context, report);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id);

        context.ChangeTracker.Clear();
        var updated = await context.ReportSchedule.FindAsync(report.Id);
        Assert.True(updated!.IsDeleted);
        Assert.Null(updated.SoftDeletedDate);
    }

    /// <summary>
    /// Restoring stops the clock that the soft delete started.
    /// </summary>
    [Fact]
    public async Task RestoreByReportTrackingIdAsync_UnfinishedReport_ClearsSoftDeletedDate()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Scheduled, isDeleted: true,
            softDeletedDate: DateTimeOffset.UtcNow.AddDays(-1));
        await SeedAsync(context, report);

        await sut.RestoreByReportTrackingIdAsync(report.Id);

        context.ChangeTracker.Clear();
        Assert.Null((await context.ReportSchedule.FindAsync(report.Id))!.SoftDeletedDate);
    }

    /// <summary>
    /// A second soft delete after a restore records the new date, not the original one.
    /// </summary>
    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_AfterRestore_RecordsNewSoftDeletedDate()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Scheduled);
        await SeedAsync(context, report);

        await sut.SoftDeleteByReportTrackingIdAsync(report.Id);
        context.ChangeTracker.Clear();
        var firstDelete = (await context.ReportSchedule.FindAsync(report.Id))!.SoftDeletedDate;

        await sut.RestoreByReportTrackingIdAsync(report.Id);
        await Task.Delay(20);
        await sut.SoftDeleteByReportTrackingIdAsync(report.Id);

        context.ChangeTracker.Clear();
        var secondDelete = (await context.ReportSchedule.FindAsync(report.Id))!.SoftDeletedDate;
        Assert.NotNull(firstDelete);
        Assert.NotNull(secondDelete);
        Assert.True(secondDelete > firstDelete);
    }

    /// <summary>
    /// Deleting a facility stamps its unfinished reports; its finished reports age from CompletedDate.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WhenDeleted_StampsOnlyUnfinishedReports()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var scheduled = CreateReport(facilityId, ScheduleStatus.Scheduled);
        var newReport = CreateReport(facilityId, ScheduleStatus.New);
        var endOfPeriod = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var submitted = CreateReport(facilityId, ScheduleStatus.Submitted);
        var bypassed = CreateReport(facilityId, ScheduleStatus.CompletedNotSubmitted);
        await SeedAsync(context, scheduled, newReport, endOfPeriod, submitted, bypassed);

        // allowInProgress, so that the two reports in progress are deleted as well.
        var before = DateTimeOffset.UtcNow;
        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: true, allowInProgress: true);
        var after = DateTimeOffset.UtcNow;

        context.ChangeTracker.Clear();
        var scheduledDate = (await context.ReportSchedule.FindAsync(scheduled.Id))!.SoftDeletedDate;
        Assert.NotNull(scheduledDate);
        Assert.InRange(scheduledDate.Value, before, after);
        Assert.Equal(scheduledDate, (await context.ReportSchedule.FindAsync(newReport.Id))!.SoftDeletedDate);
        Assert.Equal(scheduledDate, (await context.ReportSchedule.FindAsync(endOfPeriod.Id))!.SoftDeletedDate);
        Assert.Null((await context.ReportSchedule.FindAsync(submitted.Id))!.SoftDeletedDate);
        Assert.Null((await context.ReportSchedule.FindAsync(bypassed.Id))!.SoftDeletedDate);
    }

    /// <summary>
    /// Restoring a facility clears the date on every report it touches.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_WhenRestored_ClearsSoftDeletedDate()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        var scheduled = CreateReport(facilityId, ScheduleStatus.Scheduled, isDeleted: true, softDeletedDate: yesterday);
        // Deleted while in flight and finished afterwards: restore still clears the stale date.
        var submitted = CreateReport(facilityId, ScheduleStatus.Submitted, isDeleted: true, softDeletedDate: yesterday);
        await SeedAsync(context, scheduled, submitted);

        await sut.UpdateReportsDeletedStatusForFacility(facilityId, deleted: false);

        context.ChangeTracker.Clear();
        Assert.Null((await context.ReportSchedule.FindAsync(scheduled.Id))!.SoftDeletedDate);
        Assert.Null((await context.ReportSchedule.FindAsync(submitted.Id))!.SoftDeletedDate);
    }

    /// <summary>
    /// Every read path projects the model by hand, so each must carry the dates through to the API.
    /// </summary>
    [Fact]
    public async Task ReadMethods_ReturnRetentionDates()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var finished = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var deleted = CreateReport(facilityId, ScheduleStatus.Scheduled);
        await SeedAsync(context, finished, deleted);

        await sut.UpdateAsync(ToModel(finished, ScheduleStatus.Submitted), CancellationToken.None);
        await sut.SoftDeleteByReportTrackingIdAsync(deleted.Id);
        context.ChangeTracker.Clear();

        var byId = await sut.GetReportSchedule(facilityId, finished.Id);
        Assert.NotNull(byId!.CompletedDate);

        var single = await sut.SingleOrDefaultAsync(r => r.Id == deleted.Id);
        Assert.NotNull(single!.SoftDeletedDate);

        var found = await sut.FindAsync(r => r.FacilityId == facilityId);
        Assert.NotNull(found.Single(r => r.Id == finished.Id).CompletedDate);
        Assert.NotNull(found.Single(r => r.Id == deleted.Id).SoftDeletedDate);

        var searched = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: true, sortBy: null, sortOrder: null, pageSize: 10, pageNumber: 1);
        Assert.NotNull(searched.Records.Single(r => r.Id == finished.Id).CompletedDate);
        Assert.NotNull(searched.Records.Single(r => r.Id == deleted.Id).SoftDeletedDate);
    }

    /// <summary>
    /// The update input for a seeded report, carrying only what UpdateAsync copies.
    /// </summary>
    private static ReportScheduleModel ToModel(ReportSchedule report, ScheduleStatus status)
    {
        return new ReportScheduleModel
        {
            Id = report.Id,
            FacilityId = report.FacilityId,
            ReportStartDate = report.ReportStartDate,
            ReportEndDate = report.ReportEndDate,
            Frequency = report.Frequency,
            EnableSubmission = report.EnableSubmission,
            Status = status,
            IsDeleted = report.IsDeleted
        };
    }

    #endregion

    #region Failed patient count (LEGLINK-1236)

    [Fact]
    public async Task SearchAsync_CountsTheFailedPatientsOfEachReport()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var withFailures = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var withoutFailures = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        var withoutPatients = CreateReport(facilityId, ScheduleStatus.Scheduled);
        await SeedAsync(context, withFailures, withoutFailures, withoutPatients);

        // A patient with no status is one from before the status existed. It is not a failed patient.
        await SeedPatientsAsync(context, withFailures,
            PatientReportingStatus.Failed,
            PatientReportingStatus.Failed,
            PatientReportingStatus.Submitted,
            PatientReportingStatus.Validation,
            null);
        await SeedPatientsAsync(context, withoutFailures,
            PatientReportingStatus.Submitted,
            PatientReportingStatus.NotReportable);

        var searched = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: null, sortOrder: null, pageSize: 10, pageNumber: 1);

        Assert.Equal(3, searched.Metadata.TotalCount);
        Assert.Equal(2, searched.Records.Single(r => r.Id == withFailures.Id).FailedPatientCount);
        Assert.Equal(0, searched.Records.Single(r => r.Id == withoutFailures.Id).FailedPatientCount);
        Assert.Equal(0, searched.Records.Single(r => r.Id == withoutPatients.Id).FailedPatientCount);
    }

    // Null means "not counted". Only the search pays for the count; a zero here would read as "none failed".
    [Fact]
    public async Task OtherReadMethods_LeaveTheFailedPatientCountEmpty()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateReport(facilityId, ScheduleStatus.EndOfPeriod);
        await SeedAsync(context, report);
        await SeedPatientsAsync(context, report, PatientReportingStatus.Failed);

        Assert.Null((await sut.GetReportSchedule(facilityId, report.Id))!.FailedPatientCount);
        Assert.Null((await sut.SingleOrDefaultAsync(r => r.Id == report.Id))!.FailedPatientCount);
        Assert.Null((await sut.FindAsync(r => r.Id == report.Id)).Single().FailedPatientCount);
    }

    [Fact]
    public void ToApiModel_CarriesTheFailedPatientCount()
    {
        var counted = new ReportScheduleModel { Id = Guid.NewGuid(), FailedPatientCount = 4 };
        var notCounted = new ReportScheduleModel { Id = Guid.NewGuid() };

        Assert.Equal(4, counted.ToApiModel().FailedPatientCount);
        Assert.Null(notCounted.ToApiModel().FailedPatientCount);
    }

    /// <summary>
    /// Adds one patient to the report for each status given. Null is a patient with no status.
    /// </summary>
    private static async Task SeedPatientsAsync(ReportDbContext context,
                                                ReportSchedule report,
                                                params PatientReportingStatus?[] statuses)
    {
        foreach (var status in statuses)
        {
            context.ReportEntry.Add(new ReportEntry
            {
                Id = Guid.NewGuid(),
                FacilityId = report.FacilityId,
                ReportScheduleId = report.Id,
                PatientId = Guid.NewGuid().ToString(),
                CreateDate = DateTime.UtcNow,
                ReportingStatus = ReportingStatus.PatientIdentified,
                PatientReportingStatus = status
            });
        }

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
    }

    #endregion

    /// <summary>
    /// A minimal schedule row for one facility, never modified and not yet completed.
    /// </summary>
    [Fact]
    public async Task UpdateReportsDeletedStatusForFacility_ScheduledReportClaimedByRetention_KeepsRetentionStatus()
    {
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Scheduled);

        var status = await RunWithConcurrentRetentionClaimAsync(
            report,
            manager => manager.UpdateReportsDeletedStatusForFacility(report.FacilityId, deleted: true));

        Assert.Equal(ReportRetentionStatus.PendingDeletion, status);
    }

    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_ReportClaimedByRetention_KeepsRetentionStatus()
    {
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Submitted);

        var status = await RunWithConcurrentRetentionClaimAsync(
            report,
            manager => manager.SoftDeleteByReportTrackingIdAsync(report.Id));

        Assert.Equal(ReportRetentionStatus.PendingDeletion, status);
    }

    [Fact]
    public async Task RestoreByReportTrackingIdAsync_ReportClaimedByRetention_KeepsRetentionStatus()
    {
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Submitted, isDeleted: true);

        var status = await RunWithConcurrentRetentionClaimAsync(
            report,
            manager => manager.RestoreByReportTrackingIdAsync(report.Id));

        Assert.Equal(ReportRetentionStatus.PendingDeletion, status);
    }

    // Every read the schedule endpoints use must return the status, or the Admin UI shows a scrubbed report
    // as an ordinary one and the downloads stay open (LEGLINK-1216).
    [Theory]
    [InlineData(ReportRetentionStatus.PendingDeletion)]
    [InlineData(ReportRetentionStatus.Scrubbed)]
    public async Task EveryRead_ReturnsTheReportsRetentionStatus(ReportRetentionStatus retentionStatus)
    {
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Submitted);
        report.RetentionStatus = retentionStatus;
        var untouched = CreateReport(report.FacilityId, ScheduleStatus.Submitted);

        using var scope = _scopeFactory.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
        await SeedAsync(scope.ServiceProvider.GetRequiredService<ReportDbContext>(), report, untouched);

        var byFacilityAndId = await manager.GetReportSchedule(report.FacilityId, report.Id);
        var found = await manager.FindAsync(r => r.FacilityId == report.FacilityId);
        var single = await manager.SingleOrDefaultAsync(r => r.Id == report.Id);
        var searched = await manager.SearchAsync(
            report.FacilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: null, sortOrder: null, pageSize: 10, pageNumber: 1);

        Assert.Equal(retentionStatus, byFacilityAndId!.RetentionStatus);
        Assert.Equal(retentionStatus, found.Single(r => r.Id == report.Id).RetentionStatus);
        Assert.Equal(ReportRetentionStatus.None, found.Single(r => r.Id == untouched.Id).RetentionStatus);
        Assert.Equal(retentionStatus, single!.RetentionStatus);
        Assert.Equal(retentionStatus, searched.Records.Single(r => r.Id == report.Id).RetentionStatus);
        Assert.Equal(ReportRetentionStatus.None, searched.Records.Single(r => r.Id == untouched.Id).RetentionStatus);
    }

    // Saving a schedule through the manager must not undo a cleanup's claim on the report.
    [Fact]
    public async Task UpdateAsync_DoesNotWriteTheRetentionStatusBack()
    {
        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.Submitted);
        report.RetentionStatus = ReportRetentionStatus.Scrubbed;

        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var manager = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
        await SeedAsync(context, report);

        var model = await manager.SingleAsync(r => r.Id == report.Id);
        model.RetentionStatus = ReportRetentionStatus.None;
        var saved = await manager.UpdateAsync(model, CancellationToken.None);

        Assert.Equal(ReportRetentionStatus.Scrubbed, saved.RetentionStatus);
        using var verificationScope = _scopeFactory.CreateScope();
        var stored = await verificationScope.ServiceProvider.GetRequiredService<ReportDbContext>().ReportSchedule
            .Where(r => r.Id == report.Id)
            .Select(r => r.RetentionStatus)
            .SingleAsync();
        Assert.Equal(ReportRetentionStatus.Scrubbed, stored);
    }

    // Loads the report into the manager's context, has a retention cleanup claim it from another context, then
    // runs the operation, which finds the stale tracked copy. Returns the stored retention status afterward.
    private async Task<ReportRetentionStatus> RunWithConcurrentRetentionClaimAsync(
        ReportSchedule report,
        Func<IReportScheduledManager, Task> operation)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var manager = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
        await SeedAsync(context, report);
        await context.ReportSchedule.FindAsync(report.Id);

        using (var claimScope = _scopeFactory.CreateScope())
        {
            var claimContext = claimScope.ServiceProvider.GetRequiredService<ReportDbContext>();
            await claimContext.ReportSchedule
                .Where(r => r.Id == report.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.RetentionStatus,
                                                       ReportRetentionStatus.PendingDeletion));
        }

        await operation(manager);

        using var verificationScope = _scopeFactory.CreateScope();
        var verificationContext = verificationScope.ServiceProvider.GetRequiredService<ReportDbContext>();
        return await verificationContext.ReportSchedule
            .Where(r => r.Id == report.Id)
            .Select(r => r.RetentionStatus)
            .SingleAsync();
    }

    /// <summary>
    /// A report as the service would hold it: its lifecycle status and its end-of-period flag agree with the
    /// older status it is created with. Scheduled is Pending and still inside its period; New and EndOfPeriod
    /// are Pending and in progress; the two finished statuses are Completed and CompletedNotSubmitted.
    /// </summary>
    private static ReportSchedule CreateReport(string facilityId,
                                               ScheduleStatus status,
                                               bool isDeleted = false,
                                               DateTimeOffset? softDeletedDate = null)
    {
        return new ReportSchedule
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            Status = status,
            ReportStatus = status switch
            {
                ScheduleStatus.Submitted => LifecycleReportStatus.Completed,
                ScheduleStatus.CompletedNotSubmitted => LifecycleReportStatus.CompletedNotSubmitted,
                _ => LifecycleReportStatus.Pending
            },
            EndOfReportPeriodJobHasRun = status != ScheduleStatus.Scheduled,
            IsDeleted = isDeleted,
            SoftDeletedDate = softDeletedDate,
            CreateDate = DateTime.UtcNow,
            ModifyDate = null
        };
    }

    private static ReportPopulation CreateReportPopulation(string facilityId, string reportType, int initialPopulationCount)
    {
        var reportPopulation = new ReportPopulation
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            ReportType = reportType,
            Measure = reportType,
            CreateDate = DateTime.UtcNow
        };

        var initialPopulation = new GroupPopulation
        {
            PopulationId = "initial-population",
            PopulationCodeJson = "{}",
            TotalPopulationCount = initialPopulationCount
        };

        for (var populationIndex = 0; populationIndex < initialPopulationCount; populationIndex++)
        {
            initialPopulation.MeasureReportPopulations.Add(new MeasureReportPopulation
            {
                MeasureReportId = $"{reportType}-measure-report-{populationIndex}",
                PopulationCount = 1
            });
        }

        reportPopulation.GroupPopulations.Add(initialPopulation);
        return reportPopulation;
    }

    private static async Task SeedAsync(ReportDbContext context, params ReportSchedule[] reports)
    {
        await context.ReportSchedule.AddRangeAsync(reports);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
    }

    #endregion
}
