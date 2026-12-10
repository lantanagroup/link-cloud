/**
 * Request/response types for the NHSN-App-BFF endpoints.
 *
 * Property casing follows what the BFF actually serializes. The endpoints that
 * exist today (`/userinfo`, `/facilities/{id}/onboarding`) return PascalCase;
 * the onboarding endpoints added for this flow return camelCase. Do not
 * "tidy" either one — these mirror the wire format.
 */

// ---------------------------------------------------------------- session

export type AccessState = 'Allowed' | 'MissingFacility' | 'MissingRequiredRole';

/** Where one section of the assembled draft came from, and whether it arrived. */
export interface SectionSource {
  section: string;
  /** "Tenant", "DataAcquisition", "Census" or "Bff". */
  origin: string;
  status: SectionStatus;
  traceId?: string;
  detail?: string;
}

export type SectionStatus = 'Ok' | 'Unavailable';

export type EhrVendor = 'Epic' | 'Cerner';

export type OnboardingStatus =
  | 'NotStarted'
  | 'InProgress'
  | 'Committing'
  | 'Complete'
  | 'CommitFailed';

/**
 * Backend capabilities that do not exist yet. The BFF serves fixtures behind
 * these flags and reports the resolved set here, so a step can render an
 * honest "not connected to live data" state instead of presenting a fixture
 * as facility data.
 */
export interface Capabilities {
  patientListWithNames: boolean;
  fhirConnectionProbe: boolean;
  sftpFileListing: boolean;
  /**
   * Not a real-vs-fixture adapter flag like the others above — a UX toggle. When true, a facility
   * whose onboarding already completed keeps an "Onboarding" item in the main navigation and can
   * freely revisit/edit every step; when false, onboarding is a one-way door once complete.
   */
  onboardingRevisit: boolean;
  /**
   * Report Details' HSLOC "+ Add Mapping" flow lets a facility type a display name for an
   * already-acquired Location. Normalization has no endpoint to update that Location's display
   * name once acquisition has already created it (which discovery-sourced codes always have) --
   * see HslocMappingService.EnsureFacilityLocationAsync (BFF). Off until that update path exists.
   */
  hslocLocationDisplayUpdate: boolean;
}

export interface UserInfoResponse {
  accessState: AccessState;
  email: string;
  name: string;
  isFacilityAdmin: boolean;
  isOnboarded: boolean;
  hasFacility: boolean;
  facilityId?: string;
  facilityName?: string;
  groups: string[];
  availableNavigation: string[];
  accessRequestUrl?: string;
  vendor?: EhrVendor;
  onboardingStatus?: OnboardingStatus;
  currentStepId?: string;
  capabilities?: Capabilities;
}

export interface FacilitySummaryResponse {
  id: string;
  facilityId: string;
  isOnboarded: boolean;
}

// ---------------------------------------------------------------- reference data

export type LocationMethod =
  | 'managing-org'
  | 'location-identifier'
  | 'location-type'
  | 'custom-fhir-path';

export type CensusAcquisition = 'PatientList' | 'Sftp';

/**
 * Everything that differs between Epic and Cerner, served as data so no step
 * component contains a vendor name. Adding a vendor is a backend seed row.
 */
export interface VendorProfile {
  vendor: EhrVendor;
  displayName: string;
  censusAcquisition: CensusAcquisition;
  /** Which patient-list keys this vendor expects, empty when it uses sFTP. */
  patientListKeys: CensusListKey[];
  locationMethods: LocationMethod[];
  /** Keys for `getDocument` — never a filename. */
  documentKeys: {
    censusInstructions?: string;
    jwksInstructions?: string;
    locationOrgResolution?: string;
  };
  /** Column label for the vendor's own location code in the HSLOC table. */
  hslocSourceLabel: string;
}

export interface Timezone {
  id: string;
  displayName: string;
}

export interface Measure {
  id: string;
  name: string;
}

/**
 * One NHSN measure the current facility is enrolled in AND MeasureEval can actually evaluate.
 * The single source both the Reporting Plan step's completion gate and the Generate Test Report
 * step's picker read from — unlike `Measure` above, this is facility-specific and not cached.
 */
export interface AvailableMeasure {
  name: string;
  digitalQualityMeasure: string;
}

/**
 * Facility types NHSN groups HSLOC codes by, shown as badges in the reference
 * table ("Facilities" column). Matches the flags the POC's HSLOC_CODES fixture
 * carries per row.
 */
export type HslocFacilityType =
  | 'acuteCareAll'
  | 'ltac'
  | 'ltc'
  | 'inpatientRehab'
  | 'outpatientSurgery'
  | 'outpatientDialysis'
  | 'oncology'
  | 'inpatientPsych';

/**
 * A row of the NHSN HSLOC reference vocabulary. `category`/`type`/`definition`/
 * `facilityTypes` back the searchable reference table and are optional so a
 * thinner future feed (just `code`/`display`) still satisfies this contract.
 */
export interface HslocCode {
  code: string;
  display: string;
  category?: string;
  type?: string;
  definition?: string;
  facilityTypes?: HslocFacilityType[];
}

export interface EncounterCode {
  system: string;
  code: string;
  display: string;
  category?: string;
  categoryName?: string;
}

export interface EncounterCodeDetail {
  system: string;
  code: string;
  display: string;
  name?: string;
  version?: string;
}

// ---------------------------------------------------------------- fhir server

export interface FhirConfig {
  fhirServerBaseUrl: string;
  maxConcurrentRequests?: number;
  maxRetries?: number;
  /** ISO 8601 durations, e.g. `PT30M`. */
  minAcquisitionPullTime?: string;
  maxAcquisitionPullTime?: string;
  lagDuration?: string;
}

export interface ConnectionResult {
  success: boolean;
  messageKey: string;
  detail?: string;
  /** True when answered by a fixture adapter rather than a live service. */
  simulated?: boolean;
}

// ---------------------------------------------------------------- patients of interest

export type CensusListKey =
  | 'admit-lt-24'
  | 'admit-24-to-48'
  | 'admit-gt-48'
  | 'discharge-lt-24'
  | 'discharge-24-to-48'
  | 'discharge-gt-48';

export interface CensusPatient {
  id: string;
  name?: string;
}

export interface CensusListResult {
  listKey: CensusListKey;
  patientCount: number;
  patients: CensusPatient[];
  simulated?: boolean;
}

/** Identified by fileName - the endpoint has no file id. Patients arrive attached, no separate preview call. */
export interface SftpFile {
  fileName: string;
  queriedAt: string;
  patientIds: string[];
  simulated?: boolean;
}

export interface SftpConfig {
  host: string;
  port: number;
  remoteDirectory: string;
  removeAfterProcessing: boolean;
  /** Write-only. Only sent when the user typed new credentials; never returned by a read. */
  username?: string;
  password?: string;
}

/** Write-only. Never returned by a read, never stored in the draft. */
export interface SftpCredentials {
  username: string;
  password: string;
}

export type AcknowledgementKind = 'CensusAccuracy' | 'ReportAccuracy';

export interface Acknowledgement {
  kind: AcknowledgementKind;
  accepted: boolean;
  statementKey: string;
}

// ---------------------------------------------------------------- mapping steps

/** One coding of a Location.type CodeableConcept - a Location commonly carries more than one. */
export interface LocationTypeCoding {
  system?: string;
  code?: string;
  display?: string;
}

export interface LocationCandidate {
  id: string;
  display: string;
  system?: string;
  code?: string;
  typeText?: string;
  typeCodings?: LocationTypeCoding[];
}

export interface HslocMapping {
  sourceCode: string;
  sourceDisplay?: string;
  hslocCode: string;
}

export interface EncounterMapping {
  system: string;
  code: string;
  display?: string;
  encounterType: string;
}

// ---------------------------------------------------------------- mrn intake

export interface MrnIdentifierRule {
  ordinal: number;
  element: string;
  rule: string;
  value: string;
  // Set only for a rule added from a specific patient's identifier card (the "+ Add rule" button
  // inside the modal) -- scopes the rule to that one identifier instead of every identifier with
  // this element. Absent for a rule added through the plain "Rule to identify..." list, which is
  // intentionally general (applies wherever the element matches).
  patientId?: string;
  identifierIndex?: number;
}

export interface PatientIdentifierElement {
  value: string;
  type?: string;
  system?: string;
  use?: string;
  assigner?: string;
  periodStart?: string;
  periodEnd?: string;
}

export interface PatientIdentifier {
  patientId: string;
  elements: PatientIdentifierElement[];
}

export interface MrnIntakeOption {
  value: string;
  labelKey: string;
}

export interface MrnIntakeOptions {
  multipleMrnTypes: MrnIntakeOption[];
  varianceTypes: MrnIntakeOption[];
  changeTypes: MrnIntakeOption[];
}

export interface MrnIntake {
  hasMultipleMrn: boolean;
  multipleMrnTypes: string[];
  multipleMrnOtherText?: string;
  userFacingIdentifierNames: string[];
  isCalledMrn: boolean;
  otherTermUsed?: string;
  canSearchByIdentifier: boolean;
  variesByFacility: boolean;
  varianceTypes: string[];
  varianceOtherText?: string;
  changesOverTime: boolean;
  changeTypes: string[];
  changeOtherText?: string;
  rules: MrnIdentifierRule[];
  observations: Array<{ patientId: string; elements: string[] }>;
}

// ---------------------------------------------------------------- reporting

export interface ReportRequest {
  measures: string[];
  startDate: string;
  endDate: string;
  patientIds: string[];
}

export type ReportStatus = 'Pending' | 'Complete' | 'Failed' | 'Cancelled';

export interface ReportSummary {
  reportId: string;
  measures: string[];
  patientCount: number;
  startDate: string;
  endDate: string;
  createDate: string;
  status: ReportStatus;
}

export interface ReportDetail extends ReportSummary {
  measureMapping: Array<{ nhsnMeasure: string; digitalQualityMeasure: string }>;
}

/**
 * Link exposes five reporting statuses; this view renders an eleven-node
 * pipeline. The BFF owns that projection — the UI renders the nodes it is
 * given and never maps a Link enum itself (see §7 of the BFF plan).
 */
export type PipelineNodeState = 'complete' | 'current' | 'pending';

export interface PatientPipeline {
  patientId: string;
  status: string;
  currentNode: string;
  nodes: Array<{ id: string; state: PipelineNodeState }>;
  resourceCount?: number;
}

export interface QueryPlan {
  reportId: string;
  planJson: string;
}

/** A real Validation category an issue was classified under -- see PreQualIssue. */
export interface PreQualCategory {
  title: string;
  acceptable: boolean;
  guidance: string;
}

/** One real FHIR validation issue Validation recorded for a patient, from its own results. */
export interface PreQualIssue {
  category: PreQualCategory;
  message: string;
  expression: string;
  location: string;
}

/** Link's per-entry reporting-status vocabulary, as the Report Details patient table sees it. */
export type ReportingStatus =
  | 'PatientIdentified'
  | 'NotReportable'
  | 'PendingValidation'
  | 'PassedValidation'
  | 'FailedValidation';

/** One dQM this patient was evaluated against, with the resource count specific to it. */
export interface PatientMeasureReport {
  reportType: string;
  resourceCount: number;
  resourceCountsByType: Record<string, number>;
}

/** One patient's row in the Report Details patient table. */
export interface ReportPatientEntry {
  patientId: string;
  reportingStatus: ReportingStatus;
  resourceCount: number;
  resourceCountsByType: Record<string, number>;
  locationOrgMapped: boolean;
  encounterMapped: boolean;
  hslocMapped: boolean;
  /** Whether Validation has recorded any pre-qualification results for this patient. */
  hasPreQualResults: boolean;
  /**
   * Per-dQM resource counts. ReportingStatus above is one value for the whole patient -- Link
   * has no per-dQM validation outcome -- but resource counts genuinely differ per dQM, which is
   * what lets the Report Details view scope its population and counts to the active DQM tab.
   */
  measureReports: PatientMeasureReport[];
}

/** One location Acquisition matched against the patient's encounters, real evidence behind the Location Org indicator. */
export interface LocationOrgMatch {
  locationId: string;
  locationName?: string;
  locationAlias?: string;
  partOfValue?: string;
  isOrgLocation: boolean;
}

export interface LocationOrgEvidence {
  encounterCount: number;
  orgEncounterCount: number;
  assumedOrgEncounterCount: number;
  matches: LocationOrgMatch[];
}

/** One code map Normalization ran, real evidence behind the HSLOC/Encounter mapping indicators. */
export interface CodeMapEvidence {
  sourceSystem: string;
  targetSystem: string;
  mappedCount: number;
  unmappedCount: number;
  failureCount: number;
  unmappedCodes: string[];
}

/** The real evidence behind one patient's Location Org / HSLOC / Encounter mapping indicators. */
export interface PatientMappingEvidence {
  locationOrg?: LocationOrgEvidence;
  codeMaps: CodeMapEvidence[];
}

export interface LocationOrgMapping {
  locationId: string;
  locationName?: string;
  locationAlias?: string;
  partOfValue?: string;
  partOfId?: number;
  isOrgLocation: boolean;
  isActive: boolean;
}

/**
 * One FHIR query DataAcquisition ran while acquiring a report -- one row per query, matching the
 * granularity of the onboarding POC's acquisition log table. There is no timeline/timestamp here:
 * DataAcquisition only records completion time once a log finishes, which the POC's own log view
 * never showed either.
 */
export interface AcquisitionLogEntry {
  patientId: string;
  /** The FHIR resource type(s) this query acquired, e.g. "Encounter". */
  resource: string;
  /** "Initial" or "Supplemental". */
  queryPhase: string;
  /** "Read", "Search", "SearchPost", "BulkDataRequest" or "BulkDataPoll" -- absent for a log with no dispatched query yet. */
  queryType?: string;
  parameters: string[];
  status: string;
}

// ---------------------------------------------------------------- reporting plan

/** One reporting period of the facility's plan, as DMRP holds it. */
export interface ReportingPlanRow {
  year: number;
  /** 1-12, as DMRP read the period in the facility's timezone. */
  month: number;
  /** The NHSN measures the facility reports in the period. Never empty. */
  measures: string[];
  /** True when DMRP has no plan on record for the period and derived it from the current enrollment. */
  projected: boolean;
}

/** Chronological. Empty when the facility has no plan on record yet. */
export interface ReportingPlan {
  rows: ReportingPlanRow[];
}

// ---------------------------------------------------------------- commit

export type CommitTargetStatus = 'committed' | 'failed' | 'pending';

export interface CommitResult {
  facilityId: string;
  services: Array<{
    service: string;
    stage: 1 | 2;
    status: CommitTargetStatus;
    detail?: string;
  }>;
}

// ---------------------------------------------------------------- import/export

export interface ImportResult {
  /** True whenever the sheet itself was well-formed - a section that then failed to actually save
   *  (cross-service precondition, a downstream validator) does NOT flip this false, so the caller
   *  still applies whatever DID save. Check `cellErrors` regardless of this flag. */
  accepted: boolean;
  /** `section` is the StepId (see onboarding/types.ts) the failing field belongs to, when known -
   *  used to flag the right step in the onboarding nav. Absent for sheet-level errors like invalidFormat.
   *  `detail`, when present, is a downstream service's own English explanation for a save-time
   *  failure (messageKey `onboarding:manualUpload.errors.saveFailed`) - interpolate it into that key. */
  cellErrors: Array<{ sheet: string; cell: string; messageKey: string; section?: string; detail?: string; label?: string }>;
  /** How many recognized fields had a non-empty value in the uploaded sheet. */
  fieldsImported: number;
  /** How many fields the import sheet defines in total. */
  totalFields: number;
  /** The sheet's values, shaped for `OnboardingProvider.patch()`. Absent sections had nothing to import. */
  fields?: ImportedFields;
}

/**
 * Values read out of an uploaded import sheet, one optional slice per step the sheet covers.
 * Deliberately its own wire shape rather than reusing the `*Draft` types from onboarding/types.ts
 * (importing them here would cycle back into this file) - each slice is structurally identical to
 * its `*Draft` counterpart, so callers pass it straight into `patch(section, ...)`. See
 * ManualUploadStep's `handleSelect`. The BFF already saves everything itself (including SFTP
 * credentials, straight to Data Acquisition) before responding - `census.sftpUsername`/
 * `sftpPassword` are never present on what comes back, only `hasCredentials`, so a secret is never
 * round-tripped to the browser once it's been saved.
 */
export interface ImportedFields {
  fhir?: {
    fhirServerBaseUrl?: string;
    maxConcurrentRequests?: number;
    maxRetries?: number;
    minAcquisitionPullTime?: string;
    maxAcquisitionPullTime?: string;
    lagDuration?: string;
  };
  census?: {
    patientListIds?: Partial<Record<CensusListKey, string>>;
    sftpHost?: string;
    sftpPort?: number;
    sftpRemoteDirectory?: string;
    sftpRemoveAfterProcessing?: boolean;
    acquisitionFrequency?: string;
    hasCredentials?: boolean;
  };
  locationOrg?: {
    method?: LocationMethod;
    managingOrganizationIds?: string[];
    locationTypes?: Array<{ code: string; alias: string }>;
    locationIdentifiers?: Array<{ system: string; code: string }>;
    customFhirPath?: string;
  };
  hsloc?: {
    mappings?: HslocMapping[];
  };
  encounter?: {
    codeSystems?: string[];
    mappings?: EncounterMapping[];
  };
}

// ---------------------------------------------------------------- paging

export interface PageRequest {
  page: number;
  pageSize: number;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}
