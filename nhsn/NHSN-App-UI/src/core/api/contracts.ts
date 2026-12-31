import type {WORKSHEET_ID} from '../shared/appConstants';

export type AccessState = 'Allowed' | 'MissingFacility' | 'MissingRequiredRole';

export type EhrVendor = 'Epic' | 'Cerner';

export type WorksheetId = (typeof WORKSHEET_ID)[keyof typeof WORKSHEET_ID];

export type OnboardingStatus =
  | 'NotStarted'
  | 'InProgress'
  | 'Committing'
  | 'Complete'
  | 'CommitFailed';

export interface Capabilities {
  patientListWithNames: boolean;
  fhirConnectionProbe: boolean;
  sftpFileListing: boolean;
  onboardingRevisit: boolean;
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

export type LocationMethod =
  | 'managing-org'
  | 'location-identifier'
  | 'location-type'
  | 'custom-fhir-path';

export type CensusAcquisition = 'PatientList' | 'Sftp';

export interface VendorProfile {
  vendor: EhrVendor;
  displayName: string;
  censusAcquisition: CensusAcquisition;
  patientListKeys: CensusListKey[];
  locationMethods: LocationMethod[];
  documentKeys: {
    censusInstructions?: string;
    jwksInstructions?: string;
    locationOrgResolution?: string;
  };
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

export interface AvailableMeasure {
  name: string;
  digitalQualityMeasure: string;
}

export type HslocFacilityType =
  | 'acuteCareAll'
  | 'ltac'
  | 'ltc'
  | 'inpatientRehab'
  | 'outpatientSurgery'
  | 'outpatientDialysis'
  | 'oncology'
  | 'inpatientPsych';

export interface HslocCode {
  code: string;
  display: string;
  cdcLabel?: string;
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

export interface FhirConfig {
  fhirServerBaseUrl: string;
  maxConcurrentRequests?: number;
  maxRetries?: number;
  minAcquisitionPullTime?: string;
  maxAcquisitionPullTime?: string;
  lagDuration?: string;
}

export interface ConnectionResult {
  success: boolean;
  messageKey: string;
  detail?: string;
  simulated?: boolean;
}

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
  lastName?: string;
  firstName?: string;
  admitDate?: string;
}

export interface CensusListResult {
  listKey: CensusListKey;
  patientCount: number;
  patients: CensusPatient[];
  simulated?: boolean;
}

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
  username?: string;
  password?: string;
}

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
  identifierSystem?: string;
  identifierValue?: string;
  hslocCode: string;
}

export interface EncounterMapping {
  system: string;
  code: string;
  display?: string;
  encounterType: string;
}

export interface MrnIdentifierRule {
  ordinal: number;
  element: string;
  rule: string;
  value: string;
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
  sampleSource?: MrnSampleSource;
}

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

export interface PreQualCategory {
  title: string;
  acceptable: boolean;
  guidance: string;
}

export interface PreQualIssue {
  category: PreQualCategory;
  message: string;
  expression: string;
  location: string;
}

export type ReportingStatus =
  | 'PatientIdentified'
  | 'NotReportable'
  | 'PendingValidation'
  | 'PassedValidation'
  | 'FailedValidation';

export interface PatientMeasureReport {
  reportType: string;
  resourceCount: number;
  resourceCountsByType: Record<string, number>;
}

export interface ReportPatientEntry {
  patientId: string;
  reportingStatus: ReportingStatus;
  resourceCount: number;
  resourceCountsByType: Record<string, number>;
  locationOrgMapped: boolean;
  encounterMapped: boolean;
  hslocMapped: boolean;
  hasPreQualResults: boolean;
  measureReports: PatientMeasureReport[];
}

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

export interface CodeMapEvidence {
  sourceSystem: string;
  targetSystem: string;
  mappedCount: number;
  unmappedCount: number;
  failureCount: number;
  unmappedCodes: string[];
}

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

export interface AcquisitionLogEntry {
  patientId: string;
  resource: string;
  queryPhase: string;
  queryType?: string;
  parameters: string[];
  status: string;
}

export type ReportingFrequency = 'Discharge' | 'Daily' | 'Weekly' | 'Monthly' | 'Adhoc';

export interface ReportingPlanMeasure {
  name: string;
  frequency: ReportingFrequency | null;
}

export interface ReportingPlanRow {
  month: string;
  monthNumber?: number;
  year: number;
  measures: ReportingPlanMeasure[];
}

export interface ReportingPlan {
  rows: ReportingPlanRow[];
}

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

export interface ImportResult {
  accepted: boolean;
  cellErrors: Array<{ sheet: string; cell: string; messageKey: string; section?: string; detail?: string; label?: string }>;
  fieldsImported: number;
  totalFields: number;
  fields?: ImportedFields;
}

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

export interface PageRequest {
  page: number;
  pageSize: number;
}

export type CensusPatientSort = 'Id' | 'LastName' | 'FirstName';

export interface CensusPatientQuery extends PageRequest {
  search?: string;
  sortBy?: CensusPatientSort;
  descending?: boolean;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export type OnboardingTaskKey =
  | 'Facility'
  | 'Server'
  | 'Hsloc'
  | 'Encounter'
  | 'Poi'
  | 'Identity'
  | 'Mrn'
  | 'Test'
  | 'Status';

export type ActionCompletedTaskKey = Extract<OnboardingTaskKey, 'Test' | 'Status'>;

export type TaskDisplayStatus = 'NotAvailable' | 'Ready' | 'InProgress' | 'Recheck' | 'Complete' | 'NeedsAttention';

export type CensusReviewAnswer = 'Valid' | 'DoesNotMatch' | 'NeedsApprover';

export type MrnSampleSource = 'Census' | 'Upload';

export interface OnboardingTaskState {
  key: OnboardingTaskKey;
  status: TaskDisplayStatus;
  recheckReason?: OnboardingTaskKey;
}

export interface TaskSaved {
  rowVersion: string;
  /** Identifies the saved values: equal for the same answers however they are spelled, and unchanged by an evidence action. */
  dataHash?: string | null;
  tasks: OnboardingTaskState[];
}

export interface ConnectionTestSummary {
  success: boolean;
  detail?: string;
  testedOn: string;
  isCurrent: boolean;
}

export interface CensusPullSummary {
  allListsFound: boolean;
  failedListKey?: CensusListKey;
  fileCount?: number;
  patientCount?: number;
  pulledOn: string;
  isCurrent: boolean;
}

export interface CensusReviewSummary {
  answer: CensusReviewAnswer;
  reviewedOn: string;
  isCurrent: boolean;
}

export interface TaskEvidence {
  connectionTest?: ConnectionTestSummary;
  censusPull?: CensusPullSummary;
  censusReview?: CensusReviewSummary;
}

export interface FacilityTaskValues {
  timeZone?: string;
  vendor?: EhrVendor;
  reportingPlanAcknowledged?: boolean;
}

export interface ServerTaskValues {
  fhirServerBaseUrl?: string;
  maxConcurrentRequests?: number;
  maxRetries?: number;
  minAcquisitionPullTime?: string;
  maxAcquisitionPullTime?: string;
  lagDuration?: string;
  authAcknowledged?: boolean;
}

export interface HslocTaskRow {
  sourceCode?: string;
  sourceDisplay?: string;
  identifierSystem?: string;
  identifierValue?: string;
  hslocCode?: string;
}

export interface HslocTaskValues {
  mappings?: HslocTaskRow[];
}

export interface EncounterTaskRow {
  system?: string;
  code?: string;
  display?: string;
  encounterType?: string;
  systemId?: string;
}

export interface EncounterTaskValues {
  codeSystems?: string[];
  systemIds?: string[];
  mappings?: EncounterTaskRow[];
}

export interface PoiTaskValues {
  patientListIds?: Partial<Record<CensusListKey, string>>;
  acquisitionFrequency?: string;
  vendor?: EhrVendor;
  sftpHost?: string;
  sftpPort?: number;
  sftpRemoteDirectory?: string;
  removeFilesAfterProcessing?: boolean;
}

export type IdentityMethod = 'managing-org' | 'location-type' | 'location-identifier' | 'custom-fhir-path';

export interface IdentityTaskValues {
  hasMultipleFacilities?: boolean;
  method?: IdentityMethod;
  managingOrganizationIds?: string[];
  locationTypes?: Array<{code: string; alias: string}>;
  locationIdentifiers?: Array<{system: string; code: string}>;
  customFhirPath?: string;
}

export interface MrnTaskValues
  extends Partial<Omit<MrnIntake, 'hasMultipleMrn' | 'isCalledMrn' | 'canSearchByIdentifier' | 'variesByFacility' | 'changesOverTime'>> {
  hasMultipleMrn?: boolean;
  isCalledMrn?: boolean;
  canSearchByIdentifier?: boolean;
  variesByFacility?: boolean;
  changesOverTime?: boolean;
  sampleSource?: MrnSampleSource;
}

export interface TaskValuesByKey {
  Facility: FacilityTaskValues;
  Server: ServerTaskValues;
  Hsloc: HslocTaskValues;
  Encounter: EncounterTaskValues;
  Poi: PoiTaskValues;
  Identity: IdentityTaskValues;
  Mrn: MrnTaskValues;
}

export type AutoSavedTaskKey = keyof TaskValuesByKey;

export interface OnboardingTaskDetail<K extends OnboardingTaskKey = OnboardingTaskKey> {
  key: K;
  status: TaskDisplayStatus;
  recheckReason?: OnboardingTaskKey;
  rowVersion: string | null;
  dataHash?: string | null;
  values: K extends AutoSavedTaskKey ? TaskValuesByKey[K] : null;
  evidence: TaskEvidence;
}

export interface ConnectionTestResponse extends TaskSaved {
  result: ConnectionResult;
}

export interface CensusListSummary {
  listKey: CensusListKey;
  found: boolean;
  patientCount?: number;
}

export interface CernerCensusFile {
  fileName: string;
  readable: boolean;
  patientCount: number;
  patients: CensusPatient[];
}

export interface CernerCensusResponse extends TaskSaved {
  result: ConnectionResult;
  allFilesRead: boolean;
  files: CernerCensusFile[];
}

export interface CensusPullResponse extends TaskSaved {
  allListsFound: boolean;
  failedListKey?: CensusListKey;
  lists: CensusListSummary[];
}
