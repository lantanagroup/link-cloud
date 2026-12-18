using Hl7.Fhir.Model;
using Hl7.Fhir.Rest;
using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Report.Application.Core;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Report.Settings;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.Report.KafkaProducers
{
    public class ReportManifestProducer
    {
        private readonly ILogger<ReportManifestProducer> _logger;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly MeasureReportAggregator _aggregator;
        private readonly ITenantApiService _tenantApiService;
        private readonly IDataAcquisitionSummaryClient _dataAcquisitionSummaryClient;
        private readonly BlobStorageService _blobStorageService;
        private readonly SubmitPayloadProducer _payloadSubmittedProducer;
        private readonly AuditableEventOccurredProducer _auditableEventOccurredProducer;
        private readonly IReportEntryManager _reportEntryManager;
        private readonly IReportScheduledManager _reportScheduleManager;
        private readonly ServiceInformation _serviceInformation;

        public ReportManifestProducer(
            ILogger<ReportManifestProducer> logger,
            IServiceScopeFactory serviceScopeFactory,
            MeasureReportAggregator aggregator,
            ITenantApiService tenantApiService,
            IDataAcquisitionSummaryClient dataAcquisitionSummaryClient,
            BlobStorageService blobStorageService,
            SubmitPayloadProducer payloadSubmittedProducer,
            AuditableEventOccurredProducer auditableEventOccurredProducer,
            IReportEntryManager reportEntryManager,
            IReportScheduledManager reportScheduleManager,
            ServiceInformation serviceInformation)
        {
            _logger = logger;
            _serviceScopeFactory = serviceScopeFactory;
            _aggregator = aggregator;
            _tenantApiService = tenantApiService;
            _dataAcquisitionSummaryClient = dataAcquisitionSummaryClient;
            _blobStorageService = blobStorageService;
            _payloadSubmittedProducer = payloadSubmittedProducer;
            _auditableEventOccurredProducer = auditableEventOccurredProducer;
            _reportEntryManager = reportEntryManager;
            _reportScheduleManager = reportScheduleManager;
            _serviceInformation = serviceInformation;
        }

        /// <summary>
        /// Builds the manifest resources from what is persisted now. Checks no gate and writes nothing.
        /// </summary>
        /// <param name="schedule">The report schedule.</param>
        /// <param name="mode">
        /// <see cref="ManifestGenerationMode.AdHoc"/> makes the <see cref="OperationOutcome"/> flag what
        /// is still in flight: one <c>incomplete</c> warning per non-terminal entry, plus one warning when
        /// the reporting period has not closed. <see cref="ManifestGenerationMode.Scheduled"/>, which
        /// <see cref="Produce"/> passes, adds neither. Entries are read here, separately from the gate
        /// <see cref="Produce"/> checks, so an entry can change in between; without this mode that change
        /// would surface as a warning in the submitted manifest.
        /// </param>
        /// <param name="cancellationToken">Checked once per patient in every per-patient loop.</param>
        /// <exception cref="FacilityConfigNotFoundException">Tenant has no config for the facility.</exception>
        /// <exception cref="TenantUnavailableException">Tenant could not be asked.</exception>
        /// <exception cref="DataAcquisitionUnavailableException">The data-acquisition summary could not be retrieved.</exception>
        public virtual async Task<List<Resource>> Generate(ReportScheduleModel schedule, ManifestGenerationMode mode, CancellationToken cancellationToken = default)
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<IDatabase>();
            var reportEntries = await database.ReportEntryRepository.FindAsync(x => x.ReportScheduleId == schedule.Id, cancellationToken);

            var facilityConfig = await GetFacilityConfig(schedule, cancellationToken);

            // The value fixed at creation, so every file in the report agrees with its folder. Schedules from
            // before it was stored resolve it from the facility.
            var nhsnOrgId = schedule.NhsnOrgId ??
                NhsnOrgIdResolver.Resolve(facilityConfig.NhsnOrgId, schedule.FacilityId);

            var organization = FhirHelperMethods.CreateOrganization(
                facilityConfig.FacilityName,
                nhsnOrgId,
                ReportConstants.BundleSettings.SubmittingOrganizationProfile,
                ReportConstants.BundleSettings.OrganizationTypeSystem,
                ReportConstants.BundleSettings.CdcOrgIdSystem,
                ReportConstants.BundleSettings.DataAbsentReasonExtensionUrl,
                ReportConstants.BundleSettings.DataAbsentReasonUnknownCode);

            // Secondary to the NHSN OrgID row CreateOrganization already added. The systems are the distinction:
            // when the facility has no org id, the OrgID value is the facility id.
            organization.Identifier.Add(new Identifier
            {
                Use = Identifier.IdentifierUse.Secondary,
                System = ReportConstants.BundleSettings.FacilityIdSystem,
                Value = schedule.FacilityId
            });
            organization.Identifier.Add(new Identifier
            {
                Use = Identifier.IdentifierUse.Secondary,
                System = ReportConstants.BundleSettings.ReportScheduleIdSystem,
                Value = schedule.Id.ToString("D")
            });

            var patientIds = reportEntries.Select(x => x.PatientId).Distinct().ToList();
            var patientList = CreatePatientList(patientIds, schedule.ReportStartDate.DateTime, schedule.ReportEndDate.DateTime, cancellationToken);
            await AddSubmissionProvenance(patientList, schedule, patientIds, cancellationToken);

            List<Resource> manifestResources =
            [
                organization,
                CreateDevice(),
                patientList,
            ];

            var aggregates = await _aggregator.CreateMeasureReportAggregate(schedule, organization.Id, cancellationToken);

            foreach (var aggregate in aggregates)
            {
                manifestResources.Add(aggregate);
            }

            var operationOutcome = CreateOperationOutcome(schedule, reportEntries, mode, cancellationToken);

            if (operationOutcome.Issue.Count > 0)
            {
                manifestResources.Add(operationOutcome);
            }

            foreach (var resource in manifestResources)
            {
                resource.Id ??= Guid.NewGuid().ToString();
            }

            return manifestResources;
        }

        public virtual async Task<Bundle> GenerateAsBundle(ReportScheduleModel schedule, ManifestGenerationMode mode, CancellationToken cancellationToken = default)
        {
            List<Resource> resources = await Generate(schedule, mode, cancellationToken);
            return ToBundle(resources);
        }

        /// <summary>
        /// Wraps manifest resources in the <c>collection</c> Bundle <see cref="GenerateAsBundle"/> returns.
        /// </summary>
        public static Bundle ToBundle(IEnumerable<Resource> resources)
        {
            Bundle bundle = new()
            {
                Type = Bundle.BundleType.Collection
            };
            Uri baseUrl = new(ReportConstants.BundleSettings.BundlingUrlBase);
            foreach (var resource in resources)
            {
                ResourceIdentity identity = ResourceIdentity.Build(baseUrl, resource.TypeName, resource.Id);
                bundle.AddResourceEntry(resource, identity.AbsoluteUri);
            }
            return bundle;
        }

        public virtual async Task<bool> Produce(ReportScheduleModel schedule, string correlationId = null, CancellationToken cancellationToken = default)
        {
            if (!schedule.EndOfReportPeriodJobHasRun)
            {
                return false;
            }

            if (!await _reportEntryManager.AreAllEntriesCompleteAsync(schedule.FacilityId, schedule.Id, cancellationToken))
            {
                return false;
            }

            // PayloadSubmitted, including a redrive, is keyed by facility and report schedule,
            // so one consumer sees this report's completions in order. The last one finds a zero count.
            List<Resource> manifestResources = await Generate(schedule, ManifestGenerationMode.Scheduled, cancellationToken);

            Uri? payloadUri;
            try
            {
                payloadUri = await _blobStorageService.UploadManifestAsync(schedule, manifestResources, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // A shutdown or abandoned request is not an upload failure: no failure audit event.
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to upload report manifest to blob storage (ReportId = {ReportId}, FacilityId = {FacilityId}).", schedule.Id.SanitizeForLog(), schedule.FacilityId.SanitizeForLog());
                AuditEventMessage auditEvent = new()
                {
                    FacilityId = schedule.FacilityId,
                    CorrelationId = correlationId,
                    EventDate = DateTime.UtcNow,
                    Notes = $"Failed to upload to blob storage: {ex}"
                };
                await _auditableEventOccurredProducer.ProduceAsync(auditEvent);
                throw new TransientException($"Failed to upload report manifest (ReportId = {schedule.Id}).", ex);
            }

            _logger.LogDebug("Manifest generated (Facility = {FacilityId}, ReportScheduleId = {ReportScheduleId})", schedule.FacilityId.SanitizeForLog(), schedule.Id.SanitizeForLog());

            if (schedule.EnableSubmission)
            {
                _logger.LogDebug("Producing report manifest to Kafka (Facility = {FacilityId}, ReportScheduleId = {ReportScheduleId})", schedule.FacilityId.SanitizeForLog(), schedule.Id.SanitizeForLog());
                try
                {
                    // Do not cancel the delivery wait. A cancelled caller can still leave the
                    // record on the broker, and a retry would upload the manifest again.
                    await _payloadSubmittedProducer.Produce(schedule, PayloadType.ReportSchedule,
                        patientId: null, correlationId: null, payloadUri: payloadUri?.ToString(), metricsMode: null, cancellationToken: CancellationToken.None);
                }
                catch (Exception ex)
                {
                    throw new TransientException($"Failed to produce the report manifest submission (ReportId = {schedule.Id}).", ex);
                }
            }
            else
            {
                schedule.Status = ScheduleStatus.CompletedNotSubmitted;
                await _reportScheduleManager.UpdateAsync(schedule, cancellationToken);
                _logger.LogDebug("Report manifest submission is disabled (Facility = {FacilityId}, ReportScheduleId = {ReportScheduleId})", schedule.FacilityId.SanitizeForLog(), schedule.Id.SanitizeForLog());
            }

            return true;
        }

        private Device CreateDevice()
        {
            var device = new Device
            {
                Meta = new Meta { Profile = [ReportConstants.BundleSettings.SubmittingDeviceProfile] }
            };
            device.DeviceName.Add(new Device.DeviceNameComponent
            {
                Name = ReportConstants.BundleSettings.DeviceName,
                Type = DeviceNameType.UserFriendlyName
            });

            var version = string.IsNullOrWhiteSpace(_serviceInformation.ProductVersion)
                ? _serviceInformation.Version
                : _serviceInformation.ProductVersion;

            AddDeviceVersion(device, ReportConstants.BundleSettings.DeviceVersionCode, version, system: null);
            AddDeviceVersion(device,
                             ReportConstants.BundleSettings.DeviceVersionBuildCode,
                             _serviceInformation.Build,
                             ReportConstants.BundleSettings.LinkDeviceVersionCodeSystem);
            AddDeviceVersion(device,
                             ReportConstants.BundleSettings.DeviceVersionCommitCode,
                             _serviceInformation.Commit,
                             ReportConstants.BundleSettings.LinkDeviceVersionCodeSystem);

            return device;
        }

        /// <summary>
        /// Adds one typed version entry in the shape MVP Link submitted. An empty value is skipped rather
        /// than written as "", which is not valid FHIR (LEGLINK-1420).
        /// </summary>
        private static void AddDeviceVersion(Device device, string code, string? value, string? system)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            device.Version.Add(new Device.VersionComponent
            {
                Type = new CodeableConcept { Coding = [new Coding { System = system, Code = code }] },
                Component = new Identifier { Value = ReportConstants.BundleSettings.DeviceVersionComponent },
                Value = value
            });
        }

        private static List CreatePatientList(List<string> patientIds, DateTime startDate, DateTime endDate, CancellationToken cancellationToken)
        {
            var admittedPatients = new List();
            admittedPatients.Meta = new Meta { Profile = [ReportConstants.BundleSettings.CensusProfileUrl] };
            admittedPatients.Status = List.ListStatus.Current;
            admittedPatients.Mode = ListMode.Snapshot;
            admittedPatients.Extension.Add(new Extension()
            {
                Url = "http://www.cdc.gov/nhsn/fhirportal/dqm/ig/StructureDefinition/link-patient-list-applicable-period-extension",
                Value = new Period()
                {
                    StartElement = new FhirDateTime(new DateTimeOffset(startDate)),
                    EndElement = new FhirDateTime(new DateTimeOffset(endDate))
                }
            });

            foreach (var patient in patientIds)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string reference = patient.StartsWith("Patient/") ? patient : "Patient/" + patient;
                admittedPatients.Entry.Add(new List.EntryComponent()
                {
                    Item = new ResourceReference(reference)
                });
            }

            return admittedPatients;
        }

        /// <summary>
        /// One complex extension on the poi list. Child urls are relative names. Empty repeating groups
        /// are left out. <c>submitReportDateTime</c> and the acquisition dates are left out when null.
        /// The three reads stay sequential so a failure is not wrapped in <see cref="AggregateException"/>.
        /// </summary>
        private async System.Threading.Tasks.Task AddSubmissionProvenance(
            List patientList,
            ReportScheduleModel schedule,
            IEnumerable<string> patientIds,
            CancellationToken cancellationToken)
        {
            var resourceCounts = await _reportEntryManager.GetSubmittedResourceCountsAsync(schedule.Id, cancellationToken);
            var fileLengths = await _blobStorageService.GetPatientFileLengthsAsync(schedule, patientIds, cancellationToken);
            var acquisition = await _dataAcquisitionSummaryClient.GetCompletedAcquisitionAsync(schedule.Id, cancellationToken);

            var children = new List<Extension>
            {
                Element("createDate", ToInstant(schedule.CreateDate)),
                Element("status", new Code(schedule.Status.ToString())),
                Element("frequency", new Code(schedule.Frequency.ToString())),
                Element("period", new Period
                {
                    StartElement = new FhirDateTime(schedule.ReportStartDate),
                    EndElement = new FhirDateTime(schedule.ReportEndDate)
                }),
                DataAcquisitionElement(acquisition)
            };

            if (schedule.SubmitReportDateTime is DateTime submitted)
            {
                children.Insert(1, Element("submitReportDateTime", ToInstant(submitted)));
            }

            foreach (var count in resourceCounts.OrderBy(count => count.ResourceType, StringComparer.Ordinal))
            {
                children.Add(new Extension
                {
                    Url = "resourceCount",
                    Extension =
                    [
                        Element("resourceType", new FhirString(count.ResourceType)),
                        Element("count", new Integer(count.Count))
                    ]
                });
            }

            foreach (var file in fileLengths.OrderBy(file => file.Name, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                children.Add(new Extension
                {
                    Url = "fileLength",
                    Extension =
                    [
                        Element("name", new FhirString(file.Name)),
                        Element("contentLength", new Integer(checked((int)file.ContentLength)))
                    ]
                });
            }

            patientList.Extension.Add(new Extension
            {
                Url = ReportConstants.BundleSettings.SubmissionProvenanceExtensionUrl,
                Extension = children
            });
        }

        private static Extension DataAcquisitionElement(DataAcquisitionCompletedAcquisitionApiModel acquisition)
        {
            var children = new List<Extension>();
            if (acquisition.EarliestExecutionDate is DateTime earliest)
            {
                children.Add(Element("earliestExecutionDate", ToInstant(earliest)));
            }

            if (acquisition.LatestExecutionDate is DateTime latest)
            {
                children.Add(Element("latestExecutionDate", ToInstant(latest)));
            }

            children.Add(Element("resourceAcquiredCount", new Integer(acquisition.TotalResourcesAcquired)));
            return new Extension { Url = "dataAcquisition", Extension = children };
        }

        /// <summary>
        /// Unspecified is stored as UTC. Local is converted. UTC is left as UTC.
        /// </summary>
        private static Instant ToInstant(DateTime value)
        {
            var utc = value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
            };
            return new Instant(new DateTimeOffset(utc));
        }

        private static Extension Element(string url, DataType value) => new() { Url = url, Value = value };

        private async Task<FacilityModel> GetFacilityConfig(ReportScheduleModel schedule, CancellationToken cancellationToken)
        {
            string notFound = $"Facility config was not found when attempting to generate a report manifest (ReportId = {schedule.Id}, FacilityId = {schedule.FacilityId}).";

            FacilityModel? facilityConfig;
            try
            {
                facilityConfig = await _tenantApiService.GetFacilityConfig(schedule.FacilityId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (InvalidOperationException ex)
            {
                // The Tenant client's signal for a 404.
                throw new FacilityConfigNotFoundException(notFound, ex);
            }
            catch (Exception ex)
            {
                throw new TenantUnavailableException(
                    $"Facility config could not be retrieved from Tenant when attempting to generate a report manifest (ReportId = {schedule.Id}, FacilityId = {schedule.FacilityId}).", ex);
            }

            return facilityConfig ?? throw new FacilityConfigNotFoundException(notFound);
        }

        private static OperationOutcome CreateOperationOutcome(
            ReportScheduleModel schedule,
            List<ReportEntry> reportEntries,
            ManifestGenerationMode mode,
            CancellationToken cancellationToken)
        {
            var operationOutcome = new OperationOutcome();
            var flagInFlight = mode == ManifestGenerationMode.AdHoc;

            if (flagInFlight && !schedule.EndOfReportPeriodJobHasRun)
            {
                operationOutcome.Issue.Add(new OperationOutcome.IssueComponent
                {
                    Severity = OperationOutcome.IssueSeverity.Warning,
                    Code = OperationOutcome.IssueType.Informational,
                    Diagnostics = "The reporting period has not closed; the patient census may still change."
                });
            }

            foreach (var entry in reportEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (entry.ReportingStatus != ReportingStatus.FailedValidation)
                {
                    continue;
                }

                operationOutcome.Issue.Add(new OperationOutcome.IssueComponent
                {
                    Severity = OperationOutcome.IssueSeverity.Error,
                    Code = OperationOutcome.IssueType.Invalid,
                    Diagnostics = $"Validation failed for patient {entry.PatientId}"
                });
            }

            if (!flagInFlight)
            {
                return operationOutcome;
            }

            foreach (var entry in reportEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (ReportEntryTerminalStatuses.IsTerminal(entry.ReportingStatus, entry.SubmissionStatus))
                {
                    continue;
                }

                operationOutcome.Issue.Add(new OperationOutcome.IssueComponent
                {
                    Severity = OperationOutcome.IssueSeverity.Warning,
                    Code = OperationOutcome.IssueType.Incomplete,
                    Diagnostics = $"Processing incomplete for patient {entry.PatientId} (ReportingStatus = {entry.ReportingStatus}, SubmissionStatus = {entry.SubmissionStatus?.ToString() ?? "None"})"
                });
            }

            return operationOutcome;
        }
    }
}