import type {Operation} from './http';
import type {
  Acknowledgement,
  ActionCompletedTaskKey,
  AutoSavedTaskKey,
  AvailableMeasure,
  CensusPullResponse,
  CensusReviewAnswer,
  CernerCensusResponse,
  ConnectionTestResponse,
  EhrVendor,
  OnboardingTaskDetail,
  OnboardingTaskKey,
  OnboardingTaskState,
  TaskSaved,
  TaskValuesByKey,
  CensusListKey,
  CensusListResult,
  CensusPatient,
  CommitResult,
  ConnectionResult,
  EncounterCode,
  EncounterCodeDetail,
  EncounterMapping,
  FhirConfig,
  HslocCode,
  HslocMapping,
  ImportResult,
  LocationCandidate,
  LocationMethod,
  Measure,
  MrnIntake,
  MrnIntakeOptions,
  Paged,
  CensusPatientQuery,
  PageRequest,
  PatientIdentifier,
  PatientPipeline,
  PreQualIssue,
  QueryPlan,
  AcquisitionLogEntry,
  ReportDetail,
  ReportPatientEntry,
  PatientMappingEvidence,
  LocationOrgMapping,
  ReportRequest,
  ReportSummary,
  ReportingPlan,
  SftpConfig,
  SftpCredentials,
  SftpFile,
  Timezone,
  UserInfoResponse,
  VendorProfile,
  WorksheetId
} from './contracts';

export interface ApiClient {
  // session
  getUserInfo(): Promise<UserInfoResponse>;

  // draft
  importDraft(file: File): Promise<ImportResult>;
  getWorksheet(id: WorksheetId, locale: string): Promise<Blob>;
  completeOnboarding(): Promise<CommitResult>;
  getCommitState(): Promise<CommitResult | null>;

  // onboarding tasks (Phase 2) — statuses are derived by the BFF; the UI holds no unlock rules
  getOnboardingTasks(): Promise<OnboardingTaskState[]>;
  getOnboardingTask<K extends OnboardingTaskKey>(task: K): Promise<OnboardingTaskDetail<K>>;
  getOnboardingTaskDetails(): Promise<OnboardingTaskDetail[]>;
  /**
   * The auto-save. `rowVersion` is the If-Match value from the last read or save, null only before
   * the task's first save. Rejects with a 422 HttpError (field errors, nothing saved) or a 412
   * (another tab or person saved first). `keepalive` lets the request finish after the page goes.
   */
  saveOnboardingTask<K extends AutoSavedTaskKey>(
    task: K,
    values: TaskValuesByKey[K],
    rowVersion: string | null,
    options?: {keepalive?: boolean}
  ): Promise<TaskSaved>;
  /** A failed test resolves with `result.success` false; an aborted one is not recorded by the BFF. */
  testServerConnection(rowVersion: string | null, signal?: AbortSignal): Promise<ConnectionTestResponse>;
  /** Pulls the census for the saved list ids. A list that can't be read resolves with `allListsFound` false. */
  pullCensus(rowVersion: string | null): Promise<CensusPullResponse>;
  /** The census accuracy sign-off, kept on the Poi task. A vendor change clears it (VENDOR_CHANGE_QUERY_KEYS). */
  validateCernerCensus(credentials: SftpCredentials, rowVersion: string | null): Promise<CernerCensusResponse>;
  reviewCensus(answer: CensusReviewAnswer, rowVersion: string | null, usernameHash?: string): Promise<TaskSaved>;
  /** Test FHIR Reports after Generate Report succeeds; FHIR Report Status on Next. */
  completeOnboardingTask(task: ActionCompletedTaskKey): Promise<TaskSaved>;
  /**
   * Sets the facility's EHR vendor (the facility's, not a task value) and returns every task's
   * status. Switching vendor resets the Complete tasks that depend on it; no task's RowVersion changes.
   */
  selectVendor(vendor: EhrVendor): Promise<OnboardingTaskState[]>;
  /**
   * Renames the facility (the facility's, not a task value). /userinfo returns the new name.
   * 422 when the trimmed name is empty, over 100 characters, or holds `<`, `>`, control or format characters.
   */
  renameFacility(facilityName: string): Promise<void>;

  // reference data — drives vendor branching, so no step names a vendor
  getVendorProfiles(): Promise<VendorProfile[]>;
  getTimezones(): Promise<Timezone[]>;
  getMeasures(): Promise<Measure[]>;
  getHslocCodes(): Promise<HslocCode[]>;
  /** One page of the HSLOC vocabulary, filtered and paged by the server; `search` matches code or description text. */
  getHslocCodesPage(request: PageRequest & {search?: string}): Promise<Paged<HslocCode>>;
  getEncounterCodes(query?: string): Promise<EncounterCode[]>;
  /** One page of CPT/SNOMED codes, searched and paged by the server; `system` is a code system label such as CPT, and none combines every system. `search` needs at least 3 characters. */
  getEncounterCodesPage(request: PageRequest & {search?: string; system?: string}): Promise<Paged<EncounterCode>>;
  lookupEncounterCode(system: string, code: string): Promise<EncounterCodeDetail | null>;
  /** Authenticated fetch — a plain <a href> will not work. Key from the vendor profile. */
  getDocument(documentKey: string): Promise<Blob>;

  // fhir server
  testFhirConnection(config: FhirConfig): Promise<ConnectionResult>;

  // patients of interest
  queryPatientList(key: CensusListKey): Promise<CensusListResult>;
  /** All six lists in one call. Preferred over calling queryPatientList six times. */
  queryPatientLists(): Promise<CensusListResult[]>;
  getPatientListPage(key: CensusListKey, query: CensusPatientQuery): Promise<Paged<CensusPatient>>;
  /** One list as a CSV file, its header row in the language (the BFF's English when it has no text for it). */
  exportPatientList(key: CensusListKey, language: string): Promise<Blob>;
  /** All six lists as one zip of CSV files, header rows as above. */
  exportAllPatientLists(language: string): Promise<Blob>;
  /** One Cerner census file from the last validation as a CSV; 404 once the validation has expired. */
  exportSftpFile(fileName: string, language: string): Promise<Blob>;
  /** Every Cerner census file from the last validation as a zip of CSV files. */
  exportAllSftpFiles(language: string): Promise<Blob>;
  listSftpFiles(): Promise<SftpFile[]>;
  testSftpConnection(config: SftpConfig): Promise<ConnectionResult>;
  /** Write-only: forwarded to Data Acquisition, never persisted here, never read back. */
  saveSftpCredentials(credentials: SftpCredentials): Promise<void>;
  /** A vendor change clears this sign-off; read it under a key in VENDOR_CHANGE_QUERY_KEYS. */
  acknowledgeCensus(acknowledgement: Acknowledgement): Promise<void>;

  // mapping steps
  getLocationCandidates(method: LocationMethod): Promise<LocationCandidate[]>;
  getHslocMappings(): Promise<HslocMapping[]>;
  saveHslocMappings(mappings: HslocMapping[]): Promise<void>;
  getEncounterMappings(): Promise<EncounterMapping[]>;
  saveEncounterMappings(mappings: EncounterMapping[]): Promise<void>;

  // mrn intake — normalized server-side, mirrored into the draft
  getMrnIntake(): Promise<MrnIntake | null>;
  saveMrnIntake(intake: MrnIntake): Promise<void>;
  getPatientIdentifiers(): Promise<PatientIdentifier[]>;
  /** The step's checkbox option sets — same for every facility, so callers may cache it. */
  getMrnIntakeOptions(): Promise<MrnIntakeOptions>;

  // reporting
  requestReport(request: ReportRequest): Promise<Operation<ReportSummary>>;
  // Each item carries its measure mapping too (ReportDetail, not just ReportSummary), so the
  // list can resolve friendly measure names the same way the detail view does.
  listReports(page: PageRequest): Promise<Paged<ReportDetail>>;
  getReport(reportId: string): Promise<ReportDetail>;
  getReportPatients(reportId: string): Promise<ReportPatientEntry[]>;
  getPatientMappingEvidence(reportId: string, patientId: string): Promise<PatientMappingEvidence>;
  /** Every Location Org mapping DataAcquisition has recorded for the current facility -- found and missing/unmatched alike. */
  getFacilityLocationOrgMappings(): Promise<LocationOrgMapping[]>;
  getPatientPreQualResults(reportId: string, patientId: string): Promise<PreQualIssue[]>;
  getPatientStatuses(reportId: string): Promise<PatientPipeline[]>;
  getQueryPlan(reportId: string): Promise<QueryPlan>;
  getAcquisitionLogs(reportId: string): Promise<AcquisitionLogEntry[]>;
  exportReportSummary(reportId: string): Promise<Blob>;
  exportPatientReport(reportId: string, patientId: string, reportType: string): Promise<Blob>;
  /**
   * The most recently recorded ReportAccuracy acknowledgement for this report, or null if none yet. A vendor change
   * clears it: cache it under [QUERY_KEYS.REPORT_ACKNOWLEDGEMENT, reportId] so useEhrEditor refetches it.
   */
  getReportAcknowledgement(reportId: string): Promise<boolean | null>;
  acknowledgeReport(reportId: string, acknowledgement: Acknowledgement): Promise<void>;

  // reporting plan
  getReportingPlan(): Promise<ReportingPlan>;
  /**
   * The current facility's reporting-plan measures MeasureEval can actually evaluate. Read fresh
   * by both the Reporting Plan step (its completion gate) and the Generate Test Report step (its
   * measure picker) — neither caches it, so neither goes stale relative to the other.
   */
  getAvailableMeasures(): Promise<AvailableMeasure[]>;

  // vendor instruction PDFs — served from the BFF's anonymous static-asset routes, not `getDocument`
  getJwksInstructionsPdf(vendor: string): Promise<Blob>;
  getLocationOrgResolutionPdf(): Promise<Blob>;
  getCensusInstructionsPdf(vendor: string): Promise<Blob>;
}
