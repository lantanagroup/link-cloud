using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using LantanaGroup.Automation.Generation;

namespace Automation.UI.Models;

/// <summary>
/// A named, saveable test scenario configuration.
/// Stored in MongoDB and presented in the UI for quick reuse.
/// </summary>
[DataContract]
public class TestScenarioDefinition
{
    /// <summary>Unique identifier (Guid stored as string in Mongo).</summary>
    [DataMember]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>User-facing name for this scenario.</summary>
    [DataMember]
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional description / notes.</summary>
    [DataMember]
    public string? Description { get; set; }

    [JsonConverter(typeof(TestRailCaseIdJsonConverter))]
    [DataMember]
    public int? TestRailCaseId { get; set; }

    /// <summary>
    /// When true, the scenario was seeded by the system and cannot be modified or deleted.
    /// It can still be cloned.
    /// </summary>
    [DataMember]
    public bool IsSystemScenario { get; set; }

    /// <summary>
    /// Facility mode uses <see cref="FacilityTemplateId"/>. Ala carte uses the
    /// query plan, normalization, and organization resource map on this scenario.
    /// Unspecified keeps the legacy fallback to system defaults.
    /// </summary>
    [DataMember]
    public FacilityConfigurationMode FacilityConfigurationMode { get; set; }

    [DataMember]
    public Guid? FacilityTemplateId { get; set; }

    /// <summary>
    /// Vendor posted with the facility when the scenario is in ala carte mode.
    /// Empty means the run does not send a vendor. Ignored in facility mode.
    /// </summary>
    [DataMember]
    public string? VendorName { get; set; }

    // ----- Report -----

    /// <summary>How the report is triggered.</summary>
    [DataMember]
    public ReportMethod ReportMethod { get; set; } = ReportMethod.Adhoc;

    /// <summary>
    /// Generation families selected for the run (ACH Monthly / Daily / Hypoglycemic).
    /// Derived from <see cref="SelectedMeasureIds"/> when templates are resolved.
    /// </summary>
    [DataMember]
    public List<ProfiledMeasureType> SelectedMeasures { get; set; } = [ProfiledMeasureType.NhsnAcuteCareHospitalMonthlyInitialPopulation];

    /// <summary>
    /// Measure template ids selected in the scenario editor. Empty on legacy documents;
    /// <see cref="NormalizeMeasureSelection"/> maps families onto the system template ids.
    /// </summary>
    [DataMember]
    public List<Guid> SelectedMeasureIds { get; set; } = [];

    /// <summary>
    /// Fills <see cref="SelectedMeasureIds"/> from <see cref="SelectedMeasures"/> when the
    /// saved document predates templates (enum-only selection).
    /// </summary>
    public void NormalizeMeasureSelection()
    {
        if (SelectedMeasureIds.Count == 0 && SelectedMeasures.Count > 0)
            SelectedMeasureIds = MeasureTemplateCatalog.SystemIdsFor(SelectedMeasures);
    }

    // ----- Patient Pool -----

    /// <summary>Generation seed for deterministic output.</summary>
    [DataMember]
    public int Seed { get; set; } = 20260329;

    /// <summary>Number of patients (used in Standard generation mode).</summary>
    [DataMember]
    public int PatientCount { get; set; } = 10;

    /// <summary>Minimum resources per patient (inclusive). Generation picks a random value in [Min, Max] per patient.</summary>
    [DataMember]
    public int ResourcesPerPatientMin { get; set; } = 250;

    /// <summary>Maximum resources per patient (inclusive). When equal to Min, every patient gets the same count.</summary>
    [DataMember]
    public int ResourcesPerPatientMax { get; set; } = 250;

    // ----- Generation Mode -----

    /// <summary>
    /// Cohort-based configuration for measure-eligibility mode.
    /// Each cohort defines how many patients to generate with a given eligibility
    /// and which clinical scenario indices are allowed as the source pool.
    /// </summary>
    [DataMember]
    public List<PatientCohortDefinition> PatientCohorts { get; set; } = [];

    /// <summary>
    /// When true, this scenario uses DMRP enrollment to derive its reporting schedule.
    /// The run generates its own NHSN organization id. The scenario does not store one.
    /// </summary>
    [DataMember]
    public bool EnableDmrp { get; set; }

    /// <summary>
    /// When true, this scenario verifies rubric-primary VaaS execution
    /// using the existing Validation service configuration.
    /// Does not modify the service-level configuration.
    /// </summary>
    [DataMember]
    public bool EnableVaas { get; set; }

    // ----- Housekeeping -----

    /// <summary>
    /// Optional query plan template ID. When set, the scenario uses this template's
    /// queries instead of the built-in defaults from <c>QueryPlanDefaults</c>.
    /// When null, the system default query plan is used.
    /// </summary>
    [DataMember]
    public Guid? QueryPlanTemplateId { get; set; }

    /// <summary>
    /// Optional normalization suite ID. When set, the scenario uses this suite's
    /// operations instead of creating a simple default normalization.
    /// When null, the system default normalization suite is used.
    /// </summary>
    [DataMember]
    public Guid? NormalizationSuiteId { get; set; }

    /// <summary>
    /// Optional organization-resource-map template ID used to configure
    /// DataAcquisition organization-location mapping behavior for the run.
    /// When null, the system default template is used.
    /// </summary>
    [DataMember]
    public Guid? OrganizationResourceMapTemplateId { get; set; }

    /// <summary>
    /// After a successful run, remove the facility config, soft-delete reports, DA logs,
    /// and query dispatch config for a facility this run created. A failed or cancelled
    /// run keeps that data. A facility this run did not create is left alone.
    /// </summary>
    [DataMember]
    public bool CleanupServiceData { get; set; }

    /// <summary>
    /// After a successful run, delete only the FHIR resources this run created.
    /// A failed or cancelled run keeps them. Pre-existing resources are not deleted.
    /// </summary>
    [DataMember]
    public bool CleanupFhirData { get; set; } = true;

    // ----- Reporting Period -----

    /// <summary>
    /// Reporting period start (UTC). When null, the system default
    /// (<c>2023-01-01T00:00:00Z</c>) is used. The UI auto-suggests a value that
    /// encompasses imported-patient encounter dates when imports are added.
    /// </summary>
    [DataMember]
    public DateTimeOffset? ReportPeriodStart { get; set; }

    /// <summary>
    /// Reporting period end (UTC). When null, the system default
    /// (<c>2023-12-31T23:59:59Z</c>) is used.
    /// </summary>
    [DataMember]
    public DateTimeOffset? ReportPeriodEnd { get; set; }

    // ----- Live Scheduled Simulation -----

    /// <summary>
    /// When true, a ScheduledReport run holds a short live window and accepts
    /// Admit/Discharge injections before finalizing the report.
    /// </summary>
    [DataMember]
    public bool IsLiveSimulation { get; set; }

    /// <summary>
    /// Live reporting window length in minutes (typically 5, 10, or 15).
    /// </summary>
    [DataMember]
    public int ReportingWindowMinutes { get; set; } = 10;

    // ----- Metrics run -----

    /// <summary>
    /// When true, Automation mints X-Metrics-Mode=performance on the ad-hoc report origin.
    /// Lightweight (default) otherwise.
    /// </summary>
    [DataMember]
    public bool IsMetricsRun { get; set; }

    /// <summary>Optional key used later to compare against stored benchmarks.</summary>
    [DataMember]
    public string? BenchmarkKey { get; set; }

    /// <summary>Pass/fail SLO in seconds (not a soak). Null = no duration SLO.</summary>
    [DataMember]
    public int? TargetDurationSeconds { get; set; }

    /// <summary>1–8 inclusive. Maps to DA MaxConcurrentRequests later; stored now for the editor.</summary>
    [DataMember]
    public int? Concurrency { get; set; }

    /// <summary>When true, a benchmark miss fails the Automation run. Default false.</summary>
    [DataMember]
    public bool FailRunOnBenchmark { get; set; }

    // ----- Imported Patients (supplemental, separate from cohorts/random pool) -----

    /// <summary>
    /// Patients to fetch from the FHIR server by ID and include alongside the generated pool.
    /// These patients are assumed to already exist on the server; their data is fetched at run
    /// time, classified, and added to the manifest. They are NOT uploaded and NOT expunged on
    /// cleanup.
    /// </summary>
    [DataMember]
    public List<ImportedPatientInput> ImportedPatientIds { get; set; } = [];

    /// <summary>
    /// Patients supplied as FHIR transaction bundles (one bundle per patient). These are
    /// uploaded to the FHIR server during the run, included in the manifest, and expunged on
    /// cleanup like any generated patient.
    /// </summary>
    [DataMember]
    public List<ImportedPatientInput> ImportedPatientBundles { get; set; } = [];

    /// <summary>When the scenario was created or last updated.</summary>
    [DataMember]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
