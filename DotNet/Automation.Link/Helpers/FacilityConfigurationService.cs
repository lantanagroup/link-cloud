using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Integration.Census;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.DMRP;
using LantanaGroup.Link.Shared.Application.Models.Integration.Normalization;
using LantanaGroup.Link.Shared.Application.Models.Integration.QueryDispatch;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services.Security;
using System.Net;

namespace LantanaGroup.Link.Automation.Link.Helpers;

/// <summary>
/// Facility create and per-section configuration shared by the facility pages and the run engine.
/// The pages validate first and post the caller's model. A run uses the ensure methods and its own defaults.
/// </summary>
public static partial class FacilityConfigurationService
{
    /// <summary>
    /// The timezone every automation facility is created in. The DMRP reporting period is read in it,
    /// so the two cannot be allowed to drift apart.
    /// </summary>
    private const string FacilityTimeZone = "America/Chicago";

    /// <summary>
    /// A facility this service creates or saves belongs to a scenario run. The flag stays true
    /// across the follow-up saves that would otherwise post a model without it.
    /// </summary>
    private static void MarkTest(FacilityModel model) => model.IsTest = true;

    /// <summary>
    /// Legacy callers omit the vendor and still create an Epic facility.
    /// An explicit vendor is sent as given. An explicit blank vendor is omitted.
    /// </summary>
    private static async Task ApplyExplicitVendorAsync(
        IFacilityServiceClient facilityClient,
        IAutomationOutput output,
        FacilityModel existing,
        string? vendorName,
        bool sendEmptySchedule,
        CancellationToken cancellationToken)
    {
        var desired = ResolveVendor(vendorName, vendorExplicit: true);
        var desiredName = desired?.Name;
        var currentName = existing.Vendor?.Name;
        if (string.Equals(currentName, desiredName, StringComparison.OrdinalIgnoreCase))
        {
            output.WriteLine($"Facility '{existing.FacilityId}' already uses vendor '{currentName ?? "(none)"}'.");
            return;
        }

        Guid? vendorVersionId = null;
        if (!string.IsNullOrWhiteSpace(desiredName))
            vendorVersionId = await EnsureVendorVersionIdAsync(facilityClient, output, desiredName, cancellationToken);

        var updated = await facilityClient.UpdateAsync(existing.FacilityId!, new FacilityModel
        {
            Id = existing.Id,
            FacilityId = existing.FacilityId,
            FacilityName = existing.FacilityName,
            NhsnOrgId = existing.NhsnOrgId,
            TimeZone = string.IsNullOrWhiteSpace(existing.TimeZone) ? FacilityTimeZone : existing.TimeZone,
            Vendor = desired,
            VendorVersionId = vendorVersionId,
            ScheduledReports = sendEmptySchedule
                ? MonthlySchedule([])
                : existing.ScheduledReports ?? MonthlySchedule([]),
            IsTest = true
        }, cancellationToken);

        if (!updated.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to update vendor for facility '{existing.FacilityId}'. HTTP {updated.StatusCode}: {updated.RawBody ?? "(no body)"}");
        }

        output.WriteLine($"Updated facility '{existing.FacilityId}' vendor from '{currentName ?? "(none)"}' to '{desiredName ?? "(none)"}'.");
    }

    private static async Task<Guid> EnsureVendorVersionIdAsync(
        IFacilityServiceClient facilityClient,
        IAutomationOutput output,
        string vendorName,
        CancellationToken cancellationToken)
    {
        var vendorId = await EnsureVendorIdAsync(facilityClient, output, vendorName, cancellationToken);
        return await EnsureVendorVersionIdAsync(facilityClient, vendorId, vendorName, cancellationToken);
    }

    /// <summary>
    /// A failed vendor list is not an empty catalog. Creating from that would duplicate vendors
    /// and hide the Tenant error. A create that loses a race comes back as a conflict, so the
    /// list is read again before the failure is reported.
    /// </summary>
    private static async Task<Guid> EnsureVendorIdAsync(
        IFacilityServiceClient facilityClient,
        IAutomationOutput output,
        string vendorName,
        CancellationToken cancellationToken)
    {
        var listed = await facilityClient.GetVendorsAsync(cancellationToken);
        if (!listed.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to list vendors before creating '{vendorName}'. HTTP {listed.StatusCode}: {listed.RawBody ?? "(no body)"}");
        }

        var existingId = FindVendorId(listed.Body, vendorName);
        if (existingId is Guid vendorId)
            return vendorId;

        var created = await facilityClient.CreateVendorAsync(new CreateVendorModel { Name = vendorName }, cancellationToken);
        if (created.IsSuccessStatusCode && created.Body?.Id is Guid createdId)
        {
            output.WriteLine($"Created vendor '{vendorName}'.");
            return createdId;
        }

        var reread = await facilityClient.GetVendorsAsync(cancellationToken);
        if (reread.IsSuccessStatusCode && FindVendorId(reread.Body, vendorName) is Guid racedId)
        {
            output.WriteLine($"Vendor '{vendorName}' was created by another run.");
            return racedId;
        }

        throw new InvalidOperationException(
            $"Failed to create vendor '{vendorName}'. HTTP {created.StatusCode}: {created.RawBody ?? "(no body)"}");
    }

    private static Guid? FindVendorId(IEnumerable<VendorModel>? vendors, string vendorName) =>
        vendors?.FirstOrDefault(v => string.Equals(v.Name, vendorName, StringComparison.OrdinalIgnoreCase))?.Id;

    private static async Task<Guid> EnsureVendorVersionIdAsync(
        IFacilityServiceClient facilityClient,
        Guid vendorId,
        string vendorName,
        CancellationToken cancellationToken)
    {
        var versions = await facilityClient.GetVendorVersionsAsync(vendorId, cancellationToken);
        if (!versions.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to list vendor versions for '{vendorName}'. HTTP {versions.StatusCode}: {versions.RawBody ?? "(no body)"}");
        }

        if (FirstVersionId(versions.Body) is Guid existingVersionId)
            return existingVersionId;

        var createdVersion = await facilityClient.CreateVendorVersionAsync(new CreateVendorVersionModel
        {
            VendorId = vendorId,
            Version = "automation"
        }, cancellationToken);
        if (createdVersion.IsSuccessStatusCode && createdVersion.Body?.Id is Guid newVersionId)
            return newVersionId;

        var reread = await facilityClient.GetVendorVersionsAsync(vendorId, cancellationToken);
        if (reread.IsSuccessStatusCode && FirstVersionId(reread.Body) is Guid racedVersionId)
            return racedVersionId;

        throw new InvalidOperationException(
            $"Failed to create a vendor version for '{vendorName}'. HTTP {createdVersion.StatusCode}: {createdVersion.RawBody ?? "(no body)"}");
    }

    private static Guid? FirstVersionId(IEnumerable<VendorVersionModel>? versions) =>
        versions?.Select(v => v.Id).FirstOrDefault(id => id.HasValue);

    /// <summary>
    /// Tenant stores a facility vendor as <see cref="FacilityModel.VendorVersionId"/>.
    /// A name on <see cref="FacilityModel.Vendor"/> is not mapped onto that id.
    /// </summary>
    private static async Task StampVendorAsync(
        IFacilityServiceClient facilityClient,
        IAutomationOutput output,
        FacilityModel model,
        string? vendorName,
        bool vendorExplicit,
        CancellationToken cancellationToken)
    {
        var vendor = ResolveVendor(vendorName, vendorExplicit);
        model.Vendor = vendor;
        model.VendorVersionId = string.IsNullOrWhiteSpace(vendor?.Name)
            ? null
            : await EnsureVendorVersionIdAsync(facilityClient, output, vendor.Name!, cancellationToken);
    }

    private static VendorModel? ResolveVendor(string? vendorName, bool vendorExplicit)
    {
        if (!vendorExplicit)
            return new VendorModel { Name = "Epic" };

        if (string.IsNullOrWhiteSpace(vendorName))
            return null;

        return new VendorModel { Name = vendorName.Trim() };
    }

    public static async Task<bool> EnsureFacilityAsync(
        IFacilityServiceClient facilityClient,
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        string facilityId,
        string? measureId,
        CancellationToken cancellationToken = default,
        string? vendorName = null,
        bool vendorExplicit = false)
    {
        return await EnsureFacilityAsync(facilityClient, dmrpClient, output, facilityId,
            measureId != null ? [measureId] : [], cancellationToken, vendorName, vendorExplicit);
    }

    /// <summary>
    /// Creates the facility the run reports for, scheduled to report <paramref name="measureIds"/>
    /// monthly.
    /// </summary>
    /// <remarks>
    /// How that schedule gets set depends on whether the Tenant service is hosting the DMRP module.
    /// With DMRP off it is posted with the facility. With DMRP on it is not the caller's to give —
    /// Tenant derives it from the facility's DMRP reporting plans and refuses a request that carries
    /// one — so the same schedule has to be reached by enrolling the facility in those measures and
    /// letting Tenant derive it. Both paths leave the same monthly schedule behind, which is what the
    /// rest of the run and the tenant database validator expect.
    /// </remarks>
    /// <returns>True when this call created the facility. False when it already existed.</returns>
    public static async Task<bool> EnsureFacilityAsync(
        IFacilityServiceClient facilityClient,
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        string facilityId,
        List<string> measureIds,
        CancellationToken cancellationToken = default,
        string? vendorName = null,
        bool vendorExplicit = false,
        Func<Task>? onCreated = null)
    {
        var existing = await facilityClient.GetAsync(facilityId, cancellationToken);
        if (existing.IsSuccessStatusCode && existing.Body != null)
        {
            output.WriteLine($"Facility '{facilityId}' already exists. Skipping create.");
            if (vendorExplicit)
            {
                var dmrpForUpdate = await GetDmrpStatusAsync(dmrpClient, output, cancellationToken);
                await ApplyExplicitVendorAsync(
                    facilityClient, output, existing.Body, vendorName,
                    sendEmptySchedule: TenantDerivesTheSchedule(dmrpForUpdate), cancellationToken);
            }

            await WaitForFacilityReadConsistencyAsync(facilityClient, output, facilityId, cancellationToken);
            return false;
        }

        var dmrp = await GetDmrpStatusAsync(dmrpClient, output, cancellationToken);
        var derived = TenantDerivesTheSchedule(dmrp);

        if (dmrp.MockDmrpEnabled)
        {
            // Tenant turns each scheduled report into enrollment through its measure mapping, and refuses
            // one it has no mapping for.
            foreach (var measureId in measureIds)
            {
                await EnsureMeasureMappingAsync(dmrpClient, output, measureId, cancellationToken);
            }
        }

        var facility = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = facilityId,
            TimeZone = FacilityTimeZone,
            // Empty while Tenant derives the schedule, and not merely unselected: a request that names any
            // report is refused outright. The measures are enrolled below instead.
            ScheduledReports = MonthlySchedule(derived ? [] : measureIds),
            IsTest = true
        };
        MarkTest(facility);
        await StampVendorAsync(facilityClient, output, facility, vendorName, vendorExplicit, cancellationToken);
        var createResponse = await facilityClient.CreateAsync(facility, cancellationToken);

        if (!createResponse.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to create facility '{facilityId}'. HTTP {createResponse.StatusCode}: {createResponse.RawBody ?? "(no body)"}");
        }

        if (onCreated != null)
            await onCreated();

        await WaitForFacilityReadConsistencyAsync(facilityClient, output, facilityId, cancellationToken);

        if (derived)
        {
            await EnrollFacilityInDmrpMeasuresAsync(facilityClient, dmrpClient, output, facilityId,
                measureIds, cancellationToken, vendorName, vendorExplicit);
        }

        return true;
    }

    private static TenantScheduledReportConfig MonthlySchedule(IReadOnlyList<string> measureIds) => new()
    {
        Monthly = measureIds.ToArray(),
        Daily = [],
        Weekly = []
    };

    /// <summary>
    /// Whether the Tenant service is hosting the DMRP module.
    /// </summary>
    /// <remarks>
    /// Asked rather than configured. A disabled module strips its own controllers from the host, so
    /// its routes answer 404 and there is nothing else to read — which keeps this from becoming a
    /// third place the flag has to be set and kept in step with the stack and the Admin UI.
    /// </remarks>

    /// <summary>
    /// Whether the Tenant service hosts the DMRP module, and whether it writes facility schedules through
    /// to the Mock DMRP API.
    /// </summary>
    /// <remarks>
    /// Asked rather than configured, so no third copy of either switch has to be kept in step. A Tenant
    /// that predates <c>api/dmrp/dmrp-status</c> answers it 404; for that one the module is detected the
    /// older way, by its reporting-plans route, and there is no write-through.
    /// </remarks>
    public static async Task<DmrpStatusModel> GetDmrpStatusAsync(
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        CancellationToken cancellationToken = default)
    {
        var status = await dmrpClient.GetDmrpStatusAsync(cancellationToken);

        if (status.StatusCode == (int)HttpStatusCode.NotFound)
        {
            return new DmrpStatusModel
            {
                DmrpEnabled = await DmrpIsEnabledAsync(dmrpClient, output, cancellationToken)
            };
        }

        if (!status.IsSuccessStatusCode || status.Body is null)
        {
            throw new InvalidOperationException(
                "Could not determine whether DMRP is enabled on the Tenant service. " +
                $"GET api/dmrp/dmrp-status returned HTTP {status.StatusCode}: {status.RawBody ?? "(no body)"}");
        }

        output.WriteLine(status.Body switch
        {
            { DmrpEnabled: false } =>
                "DMRP is not enabled on the Tenant service; the facility's schedule is posted with it.",
            { MockDmrpEnabled: true } =>
                "DMRP is enabled with the Mock DMRP API switched on; the facility's schedule is posted with it " +
                "and Tenant writes it to the mock as enrollment.",
            _ =>
                "DMRP is enabled on the Tenant service; the facility's schedule is derived from its reporting plans."
        });

        return status.Body;
    }

    /// <summary>
    /// True when Tenant builds the facility's schedule from its reporting plans and refuses one in the
    /// request: DMRP on, with no Mock DMRP write-through.
    /// </summary>
    private static bool TenantDerivesTheSchedule(DmrpStatusModel status) =>
        status.DmrpEnabled && !status.MockDmrpEnabled;

    private static async Task<bool> DmrpIsEnabledAsync(
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        CancellationToken cancellationToken)
    {
        var probe = await dmrpClient.SearchFacilityReportingPlansAsync(pageSize: 1, pageNumber: 1,
            cancellationToken: cancellationToken);

        if (probe.StatusCode == (int)HttpStatusCode.NotFound)
        {
            output.WriteLine("DMRP is not enabled on the Tenant service; the facility's schedule is posted with it.");
            return false;
        }

        if (!probe.IsSuccessStatusCode)
        {
            // Neither answer. Guessing either way strands the run — at facility create if DMRP is on,
            // reporting nothing if it is off — so name the request that failed instead.
            throw new InvalidOperationException(
                "Could not determine whether DMRP is enabled on the Tenant service. " +
                $"GET api/dmrp/reporting-plans returned HTTP {probe.StatusCode}: {probe.RawBody ?? "(no body)"}");
        }

        output.WriteLine("DMRP is enabled on the Tenant service; the facility's schedule is derived from its reporting plans.");
        return true;
    }

    /// <summary>
    /// Enrolls the facility in each measure and has Tenant derive its schedule from that enrollment.
    /// </summary>
    /// <remarks>
    /// The order is forced from both ends: the schedule is derived when the facility is saved, so the
    /// reporting plans have to exist first, but a reporting plan is refused for a facility that does
    /// not exist yet. Neither can go first, so the facility is created with an empty schedule and
    /// saved a second time once there is something to derive one from.
    /// </remarks>
    private static async Task EnrollFacilityInDmrpMeasuresAsync(
        IFacilityServiceClient facilityClient,
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        string facilityId,
        List<string> measureIds,
        CancellationToken cancellationToken,
        string? vendorName,
        bool vendorExplicit)
    {
        if (measureIds.Count == 0)
        {
            output.WriteLine($"No measures to enroll facility '{facilityId}' in; it is scheduled for no reports.");
            return;
        }

        foreach (var measureId in measureIds)
        {
            var mappingId = await EnsureMeasureMappingAsync(dmrpClient, output, measureId, cancellationToken);

            foreach (var (month, year) in GetDmrpReportingPeriods())
            {
                await EnsureReportingPlanAsync(dmrpClient, output, facilityId, mappingId, month, year,
                    cancellationToken);
            }
        }

        var facility = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = facilityId,
            TimeZone = FacilityTimeZone,
            ScheduledReports = MonthlySchedule([]),
            IsTest = true
        };
        MarkTest(facility);
        await StampVendorAsync(facilityClient, output, facility, vendorName, vendorExplicit, cancellationToken);
        var updated = await facilityClient.UpdateAsync(facilityId, facility, cancellationToken);

        if (!updated.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to derive the DMRP schedule for facility '{facilityId}'. HTTP {updated.StatusCode}: {updated.RawBody ?? "(no body)"}");
        }

        output.WriteLine(
            $"Enrolled facility '{facilityId}' in {measureIds.Count} DMRP measure(s); its schedule is derived from its reporting plans.");
    }

    /// <summary>
    /// The reporting periods to enroll the facility for: the one it is in, and the one after it.
    /// </summary>
    /// <remarks>
    /// Enrollment is recorded per period, and Tenant derives the schedule for whichever period the
    /// facility is in when it is saved. A run that crosses midnight on the first of a month between
    /// the two saves would otherwise derive an empty schedule from a period nothing was enrolled for,
    /// then fail much later with an error about scheduled reports rather than about the clock.
    /// </remarks>
    public static IReadOnlyList<(int Month, int Year)> GetDmrpReportingPeriods()
    {
        var now = FacilityLocalNow();
        var next = now.AddMonths(1);

        return [(now.Month, now.Year), (next.Month, next.Year)];
    }

    private static DateTimeOffset FacilityLocalNow()
    {
        var utcNow = DateTimeOffset.UtcNow;

        try
        {
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(FacilityTimeZone);
            return TimeZoneInfo.ConvertTime(utcNow, timeZone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Tenant falls back to UTC for a timezone it cannot read, so match it rather than enroll
            // the facility for a period its schedule will never be derived from.
            return utcNow;
        }
    }

    private static Task<string> EnsureMeasureMappingAsync(
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        string measureId,
        CancellationToken cancellationToken) =>
        // Measure and dQM are deliberately the same value. The run drives the pipeline with the
        // measure's own id, so that is what the derived schedule has to name for the schedule and the
        // report types to agree. Monthly matches the frequency the non-DMRP path posts, and the Mock
        // DMRP write-through only enrolls a Monthly schedule entry through a Monthly mapping.
        EnsureDmrpMeasureMappingAsync(dmrpClient, output, measureId, measureId, Frequency.Monthly,
            cancellationToken);

    private static async Task EnsureReportingPlanAsync(
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        string facilityId,
        string measureMappingId,
        int month,
        int year,
        CancellationToken cancellationToken)
    {
        var created = await dmrpClient.CreateFacilityReportingPlanAsync(new FacilityReportingPlanRequest
        {
            FacilityId = facilityId,
            MeasureMappingId = measureMappingId,
            ReportingMonth = month,
            ReportingYear = year,
            IsReporting = true
        }, cancellationToken);

        if (created.IsSuccessStatusCode)
        {
            return;
        }

        if (created.StatusCode == (int)HttpStatusCode.Conflict)
        {
            output.WriteLine($"DMRP reporting plan for facility '{facilityId}' and {month}/{year} already exists. Skipping create.");
            return;
        }

        throw new InvalidOperationException(
            $"Failed to create DMRP reporting plan for facility '{facilityId}' ({month}/{year}). HTTP {created.StatusCode}: {created.RawBody ?? "(no body)"}");
    }

    private static async Task WaitForFacilityReadConsistencyAsync(
        IFacilityServiceClient facilityClient,
        IAutomationOutput output,
        string facilityId,
        CancellationToken cancellationToken = default)
    {
        var timeout = TimeSpan.FromSeconds(20);
        var started = DateTime.UtcNow;

        while (DateTime.UtcNow - started < timeout)
        {
            var facility = await facilityClient.GetAsync(facilityId, cancellationToken);
            if (facility.IsSuccessStatusCode && facility.Body != null)
                return;

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        throw new InvalidOperationException(
            $"Facility '{facilityId}' was created but could not be read back from Tenant service within {timeout.TotalSeconds:F0}s.");
    }

    public static async Task EnsureNormalizationConfigAsync(
        INormalizationServiceClient normalizationClient,
        IAutomationOutput output,
        string facilityId)
    {
        try
        {
            var response = await normalizationClient.SearchFacilityOperationsAsync(facilityId);
            if (response.IsSuccessStatusCode && response.Body?.Records?.Count > 0)
            {
                output.WriteLine($"Normalization config for facility '{facilityId}' already exists. Skipping create.");
                return;
            }

            var normResp = await normalizationClient.CreateOperationAsync(new CreateNormalizationOperationRequestApiModel
            {
                ResourceTypes = ["Location"],
                FacilityId = facilityId,
                Operation = new CreateNormalizationOperationDetailsApiModel
                {
                    OperationType = "CopyProperty",
                    Name = "Copy Location Identifier to Type",
                    Description = "A Test Operation",
                    SourceFhirPath = "identifier.value",
                    TargetFhirPath = "type[0].coding.code"
                },
                Description = "Copy Location Identifier to Code",
                VendorVersionIds = []
            });

            if (!normResp.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    $"Failed to create normalization operation for facility '{facilityId}'. HTTP {normResp.StatusCode}: {normResp.RawBody ?? "(no body)"}");
        }
        catch (Exception ex)
        {
            output.WriteLine($"CreateOperationAsync failed for facility '{facilityId.SanitizeForLog()}': {ex.GetType().Name}");
            throw;
        }
    }

    public static async Task EnsureQueryPlansAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        IAutomationOutput output,
        string facilityId,
        List<string> measureIds,
        string ehrDescription,
        QueryPlanInput? externalQueryPlan = null)
    {
        // Query plans are keyed by (facilityId, type) — not per measure.
        // Create each plan type once using the first measure as the plan name.
        //
        // The type MUST match the ReportableEvent-to-Frequency mapping the DataAcquisition
        // service uses to select a plan (ReportableEventToQueryPlanTypeFactory):
        //   - Discharge: the QueryDispatch discharge path sends ReportableEvent=Discharge for
        //     patients discharged inside the report window (Frequency.Discharge).
        //   - Daily/Monthly: the End-of-Report-Period job (Report.DataAcquisitionRequestedProducer)
        //     derives the event from schedule.Frequency (EOD/EOM). Keep both plans present so
        //     scheduled scenarios can run against either ACH Daily or ACH Monthly measures
        //     without configuration-missing failures.
        var planName = measureIds.Count > 0 ? measureIds[0] : null;
        await EnsureQueryPlanAsync(dataAcqClient, output, facilityId, planName, ehrDescription, "Discharge", externalQueryPlan);
        await EnsureQueryPlanAsync(dataAcqClient, output, facilityId, planName, ehrDescription, "Daily", externalQueryPlan);
        await EnsureQueryPlanAsync(dataAcqClient, output, facilityId, planName, ehrDescription, "Monthly", externalQueryPlan);
    }

    public static async Task EnsureQueryConfigAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        AutomationConfig config,
        IAutomationOutput output,
        string facilityId,
        int? concurrencyOverride = null)
    {
        // v1 concurrency is 1–8. Scenario Concurrency maps to DA MaxConcurrentRequests here.
        // Worker AcquisitionWorkerProcessorSettings:MaxConcurrentAcquisitions is a separate cap
        // (also 8 in appsettings). Setting 16 silently becomes 8; lifting this requires changing
        // both clamps. Do not treat this as a soak or saturation test.
        var requested = concurrencyOverride ?? config.FhirQuery.MaxConcurrentRequests;
        var effectiveMaxConcurrentRequests = Math.Clamp(requested, 1, 8);

        var created = await dataAcqClient.CreateFhirQueryConfigurationAsync(new CreateFhirQueryConfigurationRequestApiModel
        {
            FacilityId = facilityId,
            FhirServerBaseUrl = config.FacilityFhirServerBase,
            MaxConcurrentRequests = effectiveMaxConcurrentRequests,
            MaxRetries = 3,
            MinAcquisitionPullTime = config.FhirQuery.MinAcquisitionPullTime,
            MaxAcquisitionPullTime = config.FhirQuery.MaxAcquisitionPullTime,
            TimeZone = config.FhirQuery.TimeZone
        });

        if (!created.IsSuccessStatusCode)
        {
            if (created.StatusCode == (int)HttpStatusCode.Conflict)
            {
                output.WriteLine($"Query config for facility '{facilityId}' already exists. Skipping create.");
                return;
            }

            throw new InvalidOperationException(
                $"Failed to create query config for facility '{facilityId}'. HTTP {created.StatusCode}: {created.RawBody ?? "(no body)"}");
        }
    }

    public static async Task EnsureQueryDispatchConfigAsync(
        IQueryDispatchServiceClient queryDispatchClient,
        IAutomationOutput output,
        string facilityId)
    {
        var qdResp = await queryDispatchClient.UpsertQueryDispatchConfigurationAsync(
            facilityId,
            new QueryDispatchConfigurationApiModel
            {
                FacilityId = facilityId,
                DispatchSchedules =
                [
                    new DispatchScheduleApiModel
                    {
                        Event = "Discharge",
                        Duration = "PT0S"
                    }
                ]
            });

        if (!qdResp.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Failed to upsert query dispatch config for facility '{facilityId}'. HTTP {qdResp.StatusCode}: {qdResp.RawBody ?? "(no body)"}");

        output.WriteLine($"Ensured query dispatch config for facility '{facilityId}'.");
    }

    public static async Task EnsureCensusConfigAsync(
        ICensusServiceClient censusClient,
        IAutomationOutput output,
        string facilityId,
        string scheduledTrigger = "0 0/5 * * * ?",
        bool enabled = true)
    {
        var existing = await censusClient.GetCensusConfigAsync(facilityId);
        if (existing.IsSuccessStatusCode && existing.Body != null)
        {
            if (string.Equals(existing.Body.ScheduledTrigger, scheduledTrigger, StringComparison.Ordinal)
                && existing.Body.Enabled == enabled)
            {
                output.WriteLine($"Census config for facility '{facilityId}' already exists. Skipping create.");
                return;
            }

            var updateResp = await censusClient.UpdateCensusConfigAsync(facilityId, new CensusConfigApiModel
            {
                FacilityId = facilityId,
                ScheduledTrigger = scheduledTrigger,
                Enabled = enabled
            });

            if (!updateResp.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    $"Failed to update census config for facility '{facilityId}'. HTTP {updateResp.StatusCode}: {updateResp.RawBody ?? "(no body)"}");

            output.WriteLine($"Updated census config for facility '{facilityId}'.");
            return;
        }

        var createResp = await censusClient.CreateCensusConfigAsync(new CensusConfigApiModel
        {
            FacilityId = facilityId,
            ScheduledTrigger = scheduledTrigger,
            Enabled = enabled
        });

        if (!createResp.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Failed to create census config for facility '{facilityId}'. HTTP {createResp.StatusCode}: {createResp.RawBody ?? "(no body)"}");

        output.WriteLine($"Created census config for facility '{facilityId}'.");
    }

    public static async Task EnsureFhirListConfigAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        AutomationConfig config,
        IAutomationOutput output,
        string facilityId)
    {
        var existing = await dataAcqClient.GetFhirListConfigurationAsync(facilityId);
        if (existing.IsSuccessStatusCode)
        {
            output.WriteLine($"FHIR list config for facility '{facilityId}' already exists. Skipping create.");
            return;
        }

        // Create all 6 required list combinations (Admit/Discharge x 3 timeframes)
        var listConfigs = new[]
        {
            new { Status = "Admit", TimeFrame = "LessThan24Hours", FhirId = $"census-{facilityId}-admit-lt24" },
            new { Status = "Admit", TimeFrame = "Between24To48Hours", FhirId = $"census-{facilityId}-admit-24to48" },
            new { Status = "Admit", TimeFrame = "MoreThan48Hours", FhirId = $"census-{facilityId}-admit-gt48" },
            new { Status = "Discharge", TimeFrame = "LessThan24Hours", FhirId = $"census-{facilityId}-discharge-lt24" },
            new { Status = "Discharge", TimeFrame = "Between24To48Hours", FhirId = $"census-{facilityId}-discharge-24to48" },
            new { Status = "Discharge", TimeFrame = "MoreThan48Hours", FhirId = $"census-{facilityId}-discharge-gt48" }
        };

        var request = new
        {
            FacilityId = facilityId,
            FhirBaseServerUrl = config.FacilityFhirServerBase,
            EHRPatientLists = listConfigs.Select(c => new
            {
                c.Status,
                c.TimeFrame,
                c.FhirId
            }).ToList()
        };

        var createResp = await dataAcqClient.CreateFhirListConfigurationAsync(request);
        if (!createResp.IsSuccessStatusCode)
        {
            if (createResp.StatusCode == (int)HttpStatusCode.Conflict)
            {
                output.WriteLine($"FHIR list config for facility '{facilityId}' already exists (conflict). Continuing.");
                return;
            }

            throw new InvalidOperationException(
                $"Failed to create FHIR list config for facility '{facilityId}'. HTTP {createResp.StatusCode}: {createResp.RawBody ?? "(no body)"}");
        }

        output.WriteLine($"Created FHIR list config for facility '{facilityId}'.");
    }

    public static async Task CleanupQueryDispatchConfigAsync(
        IQueryDispatchServiceClient queryDispatchClient,
        IAutomationOutput output,
        string facilityId)
    {
        await queryDispatchClient.DeleteQueryDispatchConfigurationAsync(facilityId);
        output.WriteLine($"Query dispatch config cleanup complete for facility '{facilityId}'.");
    }

    public static async Task CleanupFacilityAsync(
        IFacilityServiceClient facilityClient,
        INormalizationServiceClient normalizationClient,
        IDataAcquisitionServiceClient dataAcqClient,
        IQueryDispatchServiceClient queryDispatchClient,
        IAutomationOutput output,
        string facilityId)
    {
        await queryDispatchClient.DeleteQueryDispatchConfigurationAsync(facilityId);
        await normalizationClient.DeleteFacilityOperationsAsync(facilityId);
        await dataAcqClient.DeleteQueryPlanAsync(facilityId, "Discharge");
        await dataAcqClient.DeleteQueryPlanAsync(facilityId, "Daily");
        await dataAcqClient.DeleteQueryPlanAsync(facilityId, "Monthly");
        var fhirList = await dataAcqClient.DeleteFhirListConfigurationAsync(facilityId);
        if (!fhirList.IsSuccessStatusCode && fhirList.StatusCode != 404)
            throw new InvalidOperationException($"FHIR list config delete failed for '{facilityId}' (HTTP {fhirList.StatusCode}).");
        await dataAcqClient.DeleteFhirQueryConfigurationAsync(facilityId);
        await facilityClient.DeleteAsync(facilityId);
        output.WriteLine("Facility cleanup complete.");
    }

    /// <summary>
    /// Removes census config and the acquisition mappings a run wrote for one facility.
    /// Each call is scoped to <paramref name="facilityId"/>. A missing row is success.
    /// </summary>
    public static async Task DeleteRunConfigurationsAsync(
        ICensusServiceClient censusClient,
        IDataAcquisitionServiceClient dataAcqClient,
        IAutomationOutput output,
        string facilityId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            throw new InvalidOperationException("A facility id is required.");

        var census = await censusClient.DeleteCensusConfigAsync(facilityId, cancellationToken);
        EnsureDelete(census, $"census config delete for '{facilityId}'");

        var orgLocation = await dataAcqClient.DeleteOrganizationLocationConfigurationsAsync(facilityId, cancellationToken);
        EnsureDelete(orgLocation, $"org-location config delete for '{facilityId}'");

        // Encounter rows point at location mappings. Remove them first.
        var encounterMappings = await dataAcqClient.DeleteEncounterMappingsAsync(facilityId, cancellationToken);
        EnsureDelete(encounterMappings, $"encounter mapping delete for '{facilityId}'");

        var locationMappings = await dataAcqClient.DeleteOrganizationLocationMappingsAsync(facilityId, cancellationToken);
        EnsureDelete(locationMappings, $"location mapping delete for '{facilityId}'");

        output.WriteLine($"Removed census config, org-location config, location mappings, and encounter mappings for facility '{facilityId}'.");
    }

    private static void EnsureDelete(LinkApiResponse response, string operation)
    {
        if (response.IsSuccessStatusCode || response.StatusCode == (int)HttpStatusCode.NotFound)
            return;

        throw new InvalidOperationException($"{operation} failed (HTTP {response.StatusCode}).");
    }

    public static async Task SoftDeleteRunDataAsync(
        IReportServiceClient reportClient,
        IDataAcquisitionServiceClient dataAcqClient,
        IQueryDispatchServiceClient queryDispatchClient,
        IAutomationOutput output,
        string facilityId,
        string reportId)
    {
        if (string.IsNullOrWhiteSpace(facilityId) || string.IsNullOrWhiteSpace(reportId))
            return;

        await reportClient.SoftDeleteScheduleAsync(reportId);
        await dataAcqClient.SoftDeleteLogsByFacilityAsync(facilityId);
        await queryDispatchClient.DeleteQueryDispatchConfigurationAsync(facilityId);

        output.WriteLine($"Soft-deleted report '{reportId}', DA logs, and query dispatch config for facility '{facilityId}'.");
    }

    private static async Task EnsureQueryPlanAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        IAutomationOutput output,
        string facilityId,
        string? measureId,
        string ehrDescription,
        string type,
        QueryPlanInput? externalQueryPlan = null)
    {
        var jBody = QueryPlanBuilder.BuildQueryPlan(facilityId, measureId, ehrDescription, type, externalQueryPlan);
        var body = new CreateQueryPlanRequestApiModel
        {
            PlanName = jBody.Value<string>("PlanName"),
            FacilityId = jBody.Value<string>("FacilityId") ?? facilityId,
            EHRDescription = jBody.Value<string>("EHRDescription") ?? ehrDescription,
            LookBack = jBody.Value<string>("LookBack") ?? "P0D",
            Type = jBody.Value<string>("Type") ?? type,
            InitialQueries = jBody["InitialQueries"]?.ToObject<Dictionary<string, object>>() ?? new Dictionary<string, object>(),
            SupplementalQueries = jBody["SupplementalQueries"]?.ToObject<Dictionary<string, object>>() ?? new Dictionary<string, object>()
        };

        // Plans are keyed by facility and type. A reused NHSN facility would otherwise keep
        // the plan from the previous run, including its EHR description.
        var deleted = await dataAcqClient.DeleteQueryPlanAsync(facilityId, type);
        if (!deleted.IsSuccessStatusCode && deleted.StatusCode != (int)HttpStatusCode.NotFound)
        {
            throw new InvalidOperationException(
                $"Failed to replace {type} query plan for facility '{facilityId}'. HTTP {deleted.StatusCode}: {deleted.RawBody ?? "(no body)"}");
        }

        var createdPlan = await dataAcqClient.CreateQueryPlanAsync(facilityId, body);
        if (!createdPlan.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to create {type} query plan for facility '{facilityId}'. HTTP {createdPlan.StatusCode}: {createdPlan.RawBody ?? "(no body)"}");
        }

        output.WriteLine($"Replaced {type} query plan for facility '{facilityId}'.");
    }

    /// <returns>True when this call created the facility. False when it already existed.</returns>
    public static async Task<bool> EnsureEmptyDmrpFacilityAsync(
    IFacilityServiceClient facilityClient,
    IAutomationOutput output,
    string facilityId,
    CancellationToken cancellationToken = default,
    string? vendorName = null,
    bool vendorExplicit = false,
    Func<Task>? onCreated = null)
    {
        var existing = await facilityClient.GetAsync(facilityId, cancellationToken);

        if (existing.IsSuccessStatusCode && existing.Body != null)
        {
            output.WriteLine($"Facility '{facilityId}' already exists.");
            if (vendorExplicit)
            {
                await ApplyExplicitVendorAsync(
                    facilityClient, output, existing.Body, vendorName, sendEmptySchedule: true, cancellationToken);
            }

            await WaitForFacilityReadConsistencyAsync(
                facilityClient,
                output,
                facilityId,
                cancellationToken);

            return false;
        }

        var facility = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = facilityId,
            TimeZone = FacilityTimeZone,
            ScheduledReports = MonthlySchedule([]),
            IsTest = true
        };
        MarkTest(facility);
        await StampVendorAsync(facilityClient, output, facility, vendorName, vendorExplicit, cancellationToken);
        var created = await facilityClient.CreateAsync(facility, cancellationToken);

        if (!created.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to create DMRP facility '{facilityId}'. " +
                $"HTTP {created.StatusCode}: {created.RawBody ?? "(no body)"}");
        }

        if (onCreated != null)
            await onCreated();

        await WaitForFacilityReadConsistencyAsync(
            facilityClient,
            output,
            facilityId,
            cancellationToken);
        return true;
    }

    public static async Task<bool> EnsureDmrpFacilityWithScheduleAsync(
        IFacilityServiceClient facilityClient,
        IAutomationOutput output,
        string facilityId,
        IReadOnlyList<string> measureIds,
        CancellationToken cancellationToken = default,
        string? vendorName = null,
        bool vendorExplicit = false,
        Func<Task>? onCreated = null)
    {
        var facility = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = facilityId,
            TimeZone = FacilityTimeZone,
            ScheduledReports = MonthlySchedule(measureIds),
            IsTest = true
        };
        MarkTest(facility);
        await StampVendorAsync(facilityClient, output, facility, vendorName, vendorExplicit, cancellationToken);

        var existing = await facilityClient.GetAsync(facilityId, cancellationToken);

        if (existing.IsSuccessStatusCode && existing.Body != null)
        {
            // Unset would be sent as null, which clears the facility's org id.
            facility.NhsnOrgId = existing.Body.NhsnOrgId;
            var updated = await facilityClient.UpdateAsync(facilityId, facility, cancellationToken);

            if (!updated.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Failed to save DMRP facility '{facilityId}'. " +
                    $"HTTP {updated.StatusCode}: {updated.RawBody ?? "(no body)"}");
            }

            output.WriteLine(
                $"Facility '{facilityId}' already exists; saved it scheduled for {string.Join(", ", measureIds)}, " +
                "which enrolls it in the Mock DMRP API.");

            await WaitForFacilityReadConsistencyAsync(facilityClient, output, facilityId, cancellationToken);
            return false;
        }

        var created = await facilityClient.CreateAsync(facility, cancellationToken);

        if (!created.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to create DMRP facility '{facilityId}'. " +
                $"HTTP {created.StatusCode}: {created.RawBody ?? "(no body)"}");
        }

        output.WriteLine(
            $"Created facility '{facilityId}' scheduled for {string.Join(", ", measureIds)}, " +
            "which enrolls it in the Mock DMRP API.");

        if (onCreated != null)
            await onCreated();

        await WaitForFacilityReadConsistencyAsync(facilityClient, output, facilityId, cancellationToken);
        return true;
    }


    public static async Task RefreshDmrpDerivedScheduleAsync(
    IFacilityServiceClient facilityClient,
    IAutomationOutput output,
    string facilityId,
    CancellationToken cancellationToken = default,
    string? vendorName = null,
    bool vendorExplicit = false)
    {
        var existing = await facilityClient.GetAsync(facilityId, cancellationToken);

        if (!existing.IsSuccessStatusCode || existing.Body == null)
        {
            throw new InvalidOperationException(
                $"Failed to read facility '{facilityId}' before deriving its DMRP schedule. " +
                $"HTTP {existing.StatusCode}: {existing.RawBody ?? "(no body)"}");
        }

        var facility = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = facilityId,
            // Unset would be sent as null, which clears the facility's org id.
            NhsnOrgId = existing.Body.NhsnOrgId,
            TimeZone = FacilityTimeZone,
            ScheduledReports = MonthlySchedule([]),
            IsTest = true
        };
        MarkTest(facility);
        await StampVendorAsync(facilityClient, output, facility, vendorName, vendorExplicit, cancellationToken);
        var updated = await facilityClient.UpdateAsync(facilityId, facility, cancellationToken);

        if (!updated.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to derive the DMRP schedule for facility '{facilityId}'. " +
                $"HTTP {updated.StatusCode}: {updated.RawBody ?? "(no body)"}");
        }

        output.WriteLine(
            $"Refreshed DMRP-derived schedule for facility '{facilityId}'.");
    }

    public static async Task<string> EnsureDmrpMeasureMappingAsync(
    IDmrpServiceClient dmrpClient,
    IAutomationOutput output,
    string nhsnMeasure,
    string dqm,
    Frequency frequency,
    CancellationToken cancellationToken = default)
    {
        var existingId = await ReconcileMeasureMappingAsync(
            dmrpClient, output, nhsnMeasure, dqm, frequency, cancellationToken);

        if (!string.IsNullOrWhiteSpace(existingId))
        {
            return existingId;
        }

        var created = await dmrpClient.CreateMeasureMappingAsync(
            new MeasureMappingModel
            {
                Measure = nhsnMeasure,
                DQM = dqm,
                Frequency = frequency
            },
            cancellationToken);

        if (created.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(created.Body?.Id))
        {
            output.WriteLine($"Created DMRP measure mapping '{nhsnMeasure}' -> '{dqm}'.");

            return created.Body!.Id!;
        }

        // Mappings are shared by every run against a stack, so a run starting alongside another can
        // lose the race to create one. The row in the way gets the same check as one found up front.
        if (created.StatusCode == (int)HttpStatusCode.BadRequest)
        {
            var concurrentId = await ReconcileMeasureMappingAsync(
                dmrpClient, output, nhsnMeasure, dqm, frequency, cancellationToken);

            if (!string.IsNullOrWhiteSpace(concurrentId))
            {
                return concurrentId;
            }
        }

        throw new InvalidOperationException(
            $"Failed to create DMRP measure mapping '{nhsnMeasure}' -> '{dqm}'. " +
            $"HTTP {created.StatusCode}: {created.RawBody ?? "(no body)"}");
    }

    /// <summary>
    /// Returns the id of the mapping for <paramref name="nhsnMeasure"/>, first correcting its dQM and
    /// frequency if they differ from what was asked for, or null when there is no mapping for it.
    /// </summary>
    /// <remarks>
    /// Measure is unique on its own, so a mapping left behind with another dQM or frequency (an Adhoc
    /// one, say) cannot sit beside the one a run needs. Reusing it as it stands leaves Tenant unable to
    /// resolve the run's schedule, and creating another is refused as a duplicate, so it is corrected.
    /// </remarks>
    private static async Task<string?> ReconcileMeasureMappingAsync(
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output,
        string nhsnMeasure,
        string dqm,
        Frequency frequency,
        CancellationToken cancellationToken)
    {
        var existing = await FindMeasureMappingAsync(dmrpClient, nhsnMeasure, cancellationToken);

        if (string.IsNullOrWhiteSpace(existing?.Id))
        {
            return null;
        }

        if (string.Equals(existing.DQM, dqm, StringComparison.OrdinalIgnoreCase) && existing.Frequency == frequency)
        {
            output.WriteLine($"DMRP measure mapping '{nhsnMeasure}' -> '{dqm}' already exists. Reusing it.");

            return existing.Id;
        }

        var updated = await dmrpClient.UpdateMeasureMappingAsync(
            existing.Id,
            new MeasureMappingModel
            {
                Id = existing.Id,
                Measure = nhsnMeasure,
                DQM = dqm,
                Frequency = frequency
            },
            cancellationToken);

        if (!updated.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to correct DMRP measure mapping '{existing.Id}' for measure '{nhsnMeasure}'. " +
                $"HTTP {updated.StatusCode}: {updated.RawBody ?? "(no body)"}");
        }

        output.WriteLine(
            $"Corrected DMRP measure mapping '{nhsnMeasure}' from '{existing.DQM}' ({existing.Frequency}) " +
            $"to '{dqm}' ({frequency}).");

        return existing.Id;
    }

    private static async Task<MeasureMappingModel?> FindMeasureMappingAsync(
        IDmrpServiceClient dmrpClient,
        string nhsnMeasure,
        CancellationToken cancellationToken)
    {
        // The search matches measure as a substring (it backs the Admin UI's filter-as-you-type), so it
        // can answer with other measures that contain this one; only an exact match is this measure's
        // mapping. dQM and frequency are left out of the search so a mapping with the wrong ones is
        // still found. Nothing matching answers 204 with no body rather than an empty page.
        const int pageSize = 50;

        for (var pageNumber = 1; ; pageNumber++)
        {
            var search = await dmrpClient.SearchMeasureMappingsAsync(measure: nhsnMeasure,
                pageSize: pageSize, pageNumber: pageNumber, cancellationToken: cancellationToken);

            // A failed search is not the same as no mapping: carrying on would try a create that is
            // refused as a duplicate and hide the real error behind it.
            if (!search.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Failed to search DMRP measure mappings for measure '{nhsnMeasure}'. " +
                    $"HTTP {search.StatusCode}: {search.RawBody ?? "(no body)"}");
            }

            var records = search.Body?.Records ?? [];
            var match = records.FirstOrDefault(m =>
                string.Equals(m.Measure, nhsnMeasure, StringComparison.OrdinalIgnoreCase));

            if (match != null || records.Count < pageSize)
            {
                return match;
            }
        }
    }
}