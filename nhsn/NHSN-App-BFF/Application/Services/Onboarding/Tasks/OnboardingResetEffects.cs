using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Acknowledgements;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// What a reset withdraws beyond the task rows, shared by the two writes that reset tasks: a changed
// Complete task (OnboardingTaskService) and a switched EHR vendor (FacilitySettingsService).
//
// - Patients of Interest: the census-accuracy sign-off.
// - FHIR Report Status: every report's accuracy sign-off, and the facility's onboarded status.
//
// The withdrawals are only staged: they are saved with the rest of the write, or not at all. They
// read Link (report ids), so callers stage them before their own Link write, and a failed read
// leaves the owning service untouched.
public sealed class OnboardingResetEffects
{
    // Report pages read when withdrawing every report's accuracy sign-off.
    private const int ReportPageSize = 100;

    private readonly OnboardingTaskStore _store;
    private readonly IReportGateway _reportGateway;
    private readonly IOnboardingCompletionService _completionService;
    private readonly IMrnIntakeService _mrnIntakeService;

    public OnboardingResetEffects(
        OnboardingTaskStore store,
        IReportGateway reportGateway,
        IOnboardingCompletionService completionService,
        IMrnIntakeService mrnIntakeService)
    {
        _store = store;
        _reportGateway = reportGateway;
        _completionService = completionService;
        _mrnIntakeService = mrnIntakeService;
    }

    public async Task StageAsync(
        string facilityId,
        IReadOnlyList<OnboardingTaskKey> resetTasks,
        DateTime now,
        CancellationToken cancellationToken = default)
    {
        if (resetTasks.Contains(OnboardingTaskKey.Poi))
        {
            _store.StageAcknowledgement(facilityId, AcknowledgementKind.CensusAccuracy, contextId: null, accepted: false,
                AcknowledgementStatementKeys.CensusAccuracy, now);
        }

        if (resetTasks.Contains(OnboardingTaskKey.Status))
        {
            foreach (var reportId in await ListReportIdsAsync(facilityId, cancellationToken))
            {
                _store.StageAcknowledgement(facilityId, AcknowledgementKind.ReportAccuracy, reportId, accepted: false,
                    AcknowledgementStatementKeys.ReportAccuracy, now);
            }

            await _completionService.MarkIncompleteAsync(facilityId, cancellationToken);
        }
    }

    // Whether MRN Rules takes its sample patients from the census, which is what lets a census or
    // vendor change reset it. An intake without a recorded source is treated as Census, the source
    // that resets.
    public async Task<bool> MrnSamplesFromCensusAsync(CancellationToken cancellationToken = default)
    {
        var intake = await _mrnIntakeService.GetAsync(cancellationToken);
        return intake?.SampleSource != MrnSampleSource.Upload;
    }

    private async Task<IReadOnlyList<string>> ListReportIdsAsync(string facilityId, CancellationToken cancellationToken)
    {
        var reportIds = new List<string>();
        for (var page = 1; ; page++)
        {
            var reports = await _reportGateway.ListReportsAsync(facilityId, page, ReportPageSize, cancellationToken);
            reportIds.AddRange(reports.Items.Select(report => report.ReportId));
            if (reports.Items.Count < ReportPageSize)
            {
                return reportIds;
            }
        }
    }
}
