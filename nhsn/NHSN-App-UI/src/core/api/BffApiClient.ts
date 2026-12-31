import type {ApiClient} from './ApiClient';
import {HttpClient, pollOperation, RESPONSE_TYPE, type Operation} from './http';
import {cachedReference} from './referenceCache';
import {taskPayload} from './taskPayload';
import type {
  Acknowledgement,
  AcquisitionLogEntry,
  ActionCompletedTaskKey,
  AutoSavedTaskKey,
  AvailableMeasure,
  CensusListKey,
  CensusListResult,
  CensusPatient,
  CensusPullResponse,
  CensusReviewAnswer,
  CernerCensusResponse,
  CommitResult,
  ConnectionResult,
  ConnectionTestResponse,
  EhrVendor,
  EncounterCode,
  EncounterCodeDetail,
  EncounterMapping,
  FhirConfig,
  HslocCode,
  HslocMapping,
  ImportResult,
  LocationCandidate,
  LocationMethod,
  MrnIntake,
  MrnIntakeOptions,
  OnboardingTaskDetail,
  OnboardingTaskKey,
  OnboardingTaskState,
  Paged,
  CensusPatientQuery,
  PageRequest,
  PatientIdentifier,
  PatientPipeline,
  PreQualIssue,
  QueryPlan,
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
  TaskSaved,
  TaskValuesByKey,
  Timezone,
  UserInfoResponse,
  VendorProfile,
  WorksheetId
} from './contracts';
import {IF_MATCH_HEADER, PATIENTS_OF_INTEREST_ROUTE, TASK_ACTION_ROUTE, TASK_DETAILS_ROUTE} from '../shared/appConstants';

/** The pull reads six lists from the EHR in one request, which can outlast the default timeout. */
const CENSUS_PULL_TIMEOUT_MS = 3 * 60_000;

interface PageResponse<T> {
  records: T[];
  metadata: {pageNumber: number; pageSize: number; totalCount: number};
}

export class BffApiClient implements ApiClient {
  private readonly http: HttpClient;
  private readonly bffBaseUrl: string;

  constructor(apiBaseUrl = '/api') {
    this.bffBaseUrl = `${normalizeBase(apiBaseUrl)}/nhsn-app-bff`;
    this.http = new HttpClient(this.bffBaseUrl);
  }

  // ------------------------------------------------------------ session

  async getUserInfo(): Promise<UserInfoResponse> {
    const {data} = await this.http.get<UserInfoResponse>('/userinfo');
    return data;
  }

  // ------------------------------------------------------------ draft

  async importDraft(file: File): Promise<ImportResult> {
    const form = new FormData();
    form.append('file', file);
    const {data} = await this.http.post<ImportResult>('/onboarding/import', form);
    return data;
  }

  async getWorksheet(id: WorksheetId, locale: string): Promise<Blob> {
    const query = new URLSearchParams({[WORKSHEET_LOCALE_PARAM]: locale});
    const {data} = await this.http.get<Blob>(`/worksheets/${encodeURIComponent(id)}?${query}`, BLOB_OPTIONS);
    return data;
  }

  async completeOnboarding(): Promise<CommitResult> {
    const {data} = await this.http.post<CommitResult>('/onboarding/completion');
    return data;
  }

  async getCommitState(): Promise<CommitResult | null> {
    const {data} = await this.http.get<CommitResult | null>('/onboarding/completion');
    return data ?? null;
  }

  // ------------------------------------------------------------ onboarding tasks (Phase 2)

  async getOnboardingTasks(): Promise<OnboardingTaskState[]> {
    const {data} = await this.http.get<TasksResponse>('/onboarding/tasks');
    return data.tasks;
  }

  async getOnboardingTask<K extends OnboardingTaskKey>(task: K): Promise<OnboardingTaskDetail<K>> {
    const {data} = await this.http.get<OnboardingTaskDetail<K>>(taskPath(task));
    return data;
  }

  async getOnboardingTaskDetails(): Promise<OnboardingTaskDetail[]> {
    const {data} = await this.http.get<TasksResponse<OnboardingTaskDetail>>(TASK_DETAILS_ROUTE);
    return data.tasks;
  }

  async saveOnboardingTask<K extends AutoSavedTaskKey>(
    task: K,
    values: TaskValuesByKey[K],
    rowVersion: string | null,
    options?: {keepalive?: boolean}
  ): Promise<TaskSaved> {
    const {data} = await this.http.put<TaskSaved>(taskPath(task), taskPayload(task, values), {
      headers: ifMatch(rowVersion),
      keepalive: options?.keepalive
    });
    return data;
  }

  async testServerConnection(rowVersion: string | null, signal?: AbortSignal): Promise<ConnectionTestResponse> {
    const {data} = await this.http.post<ConnectionTestResponse>(TASK_ACTION_ROUTE.SERVER_TEST_CONNECTION, undefined, {
      headers: ifMatch(rowVersion),
      signal
    });
    return data;
  }

  async pullCensus(rowVersion: string | null): Promise<CensusPullResponse> {
    const {data} = await this.http.post<CensusPullResponse>('/onboarding/tasks/poi/census-pull', undefined, {
      headers: ifMatch(rowVersion),
      timeoutMs: CENSUS_PULL_TIMEOUT_MS
    });
    return data;
  }

  async validateCernerCensus(credentials: SftpCredentials, rowVersion: string | null): Promise<CernerCensusResponse> {
    const {data} = await this.http.post<CernerCensusResponse>('/onboarding/tasks/poi/sftp-validation', credentials, {
      headers: ifMatch(rowVersion),
      timeoutMs: CENSUS_PULL_TIMEOUT_MS
    });
    return data;
  }

  async reviewCensus(answer: CensusReviewAnswer, rowVersion: string | null, usernameHash?: string): Promise<TaskSaved> {
    const {data} = await this.http.post<TaskSaved>('/onboarding/tasks/poi/census-review', {answer, usernameHash}, {
      headers: ifMatch(rowVersion)
    });
    return data;
  }

  async completeOnboardingTask(task: ActionCompletedTaskKey): Promise<TaskSaved> {
    const {data} = await this.http.post<TaskSaved>(`${taskPath(task)}/completion`);
    return data;
  }

  async selectVendor(vendor: EhrVendor): Promise<OnboardingTaskState[]> {
    const {data} = await this.http.put<TasksResponse>('/onboarding/vendor', {vendor});
    return data.tasks;
  }

  async renameFacility(facilityName: string): Promise<void> {
    await this.http.put<void>('/onboarding/facility-name', {facilityName});
  }

  // ------------------------------------------------------------ reference data

  // These four are static, same bytes for every facility and user, and back
  // dropdowns that several steps mount independently — cachedReference is what
  // keeps walking back and forth across onboarding from refetching each one.
  async getVendorProfiles(): Promise<VendorProfile[]> {
    return cachedReference('vendors', async () => {
      const {data} = await this.http.get<VendorProfile[]>('/reference/vendors');
      return data;
    });
  }

  async getTimezones(): Promise<Timezone[]> {
    return cachedReference('timezones', async () => {
      const {data} = await this.http.get<Timezone[]>('/reference/timezones');
      return data;
    });
  }

  getMeasures(): Promise<never> {
    return unavailable(UNAVAILABLE_ROUTE.MEASURES);
  }

  async getHslocCodes(): Promise<HslocCode[]> {
    return cachedReference('hsloc-codes', async () => {
      const {data} = await this.http.get<HslocCode[]>('/reference/hsloc-codes');
      return data;
    });
  }

  async getHslocCodesPage({page, pageSize, search}: PageRequest & {search?: string}): Promise<Paged<HslocCode>> {
    const query = new URLSearchParams({pageNumber: String(page), pageSize: String(pageSize)});
    const text = search?.trim();
    if (text) {
      query.set('search', text);
    }

    const {data} = await this.http.get<PageResponse<HslocCode>>(`/reference/hsloc-codes/page?${query}`);
    return {
      items: data.records,
      page: data.metadata.pageNumber,
      pageSize: data.metadata.pageSize,
      totalCount: data.metadata.totalCount
    };
  }

  async getEncounterCodes(query?: string): Promise<EncounterCode[]> {
    const q = query?.trim();
    if (!q) {
      return cachedReference('encounter-codes', async () => {
        const {data} = await this.http.get<EncounterCode[]>('/encounter/encounter-codes');
        return data;
      });
    }

    const {data} = await this.http.get<EncounterCode[]>(
      `/encounter/encounter-codes?q=${encodeURIComponent(q)}`
    );
    return data;
  }

  async getEncounterCodesPage({page, pageSize, search, system}: PageRequest & {search?: string; system?: string}): Promise<Paged<EncounterCode>> {
    const query = new URLSearchParams({pageNumber: String(page), pageSize: String(pageSize)});
    const text = search?.trim();
    if (text) {
      query.set('search', text);
    }
    if (system) {
      query.set('system', system);
    }

    const {data} = await this.http.get<PageResponse<EncounterCode>>(`/encounter/encounter-codes/page?${query}`);
    return {
      items: data.records,
      page: data.metadata.pageNumber,
      pageSize: data.metadata.pageSize,
      totalCount: data.metadata.totalCount
    };
  }

  async lookupEncounterCode(system: string, code: string): Promise<EncounterCodeDetail | null> {
    const {data} = await this.http.get<EncounterCodeDetail | null>(
      `/encounter/encounter-codes/lookup?system=${encodeURIComponent(system)}&code=${encodeURIComponent(code)}`
    );
    return data ?? null;
  }

  async getDocument(documentKey: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(`/documents/${encodeURIComponent(documentKey)}`, BLOB_OPTIONS);
    return data;
  }

  // ------------------------------------------------------------ fhir server

  async testFhirConnection(config: FhirConfig): Promise<ConnectionResult> {
    const {data} = await this.http.post<ConnectionResult>('/fhir-server/test-connection', config);
    return data;
  }

  // ------------------------------------------------------------ patients of interest

  async queryPatientList(key: CensusListKey): Promise<CensusListResult> {
    const {data} = await this.http.post<CensusListResult>('/patients-of-interest/list-queries', {
      listKey: key
    });
    return data;
  }

  async queryPatientLists(): Promise<CensusListResult[]> {
    const {data} = await this.http.get<CensusListResult[]>('/patients-of-interest/list-queries');
    return data;
  }

  async getPatientListPage(key: CensusListKey, {page, pageSize, search, sortBy, descending}: CensusPatientQuery): Promise<Paged<CensusPatient>> {
    const query = new URLSearchParams({page: String(page), pageSize: String(pageSize)});
    if (search) {
      query.set('search', search);
    }
    if (sortBy) {
      query.set('sortBy', sortBy);
      query.set('descending', String(Boolean(descending)));
    }
    const {data} = await this.http.get<Paged<CensusPatient>>(
      `${PATIENTS_OF_INTEREST_ROUTE}/lists/${encodeURIComponent(key)}/patients?${query}`
    );
    return data;
  }

  async exportPatientList(key: CensusListKey, language: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(
      `${PATIENTS_OF_INTEREST_ROUTE}/lists/${encodeURIComponent(key)}/export?locale=${encodeURIComponent(language)}`,
      BLOB_OPTIONS
    );
    return data;
  }

  async exportAllPatientLists(language: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(`${PATIENTS_OF_INTEREST_ROUTE}/lists/export?locale=${encodeURIComponent(language)}`, BLOB_OPTIONS);
    return data;
  }

  async exportSftpFile(fileName: string, language: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(
      `${PATIENTS_OF_INTEREST_ROUTE}/sftp-files/${encodeURIComponent(fileName)}/export?locale=${encodeURIComponent(language)}`,
      BLOB_OPTIONS
    );
    return data;
  }

  async exportAllSftpFiles(language: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(`${PATIENTS_OF_INTEREST_ROUTE}/sftp-files/export?locale=${encodeURIComponent(language)}`, BLOB_OPTIONS);
    return data;
  }

  async listSftpFiles(): Promise<SftpFile[]> {
    const {data} = await this.http.get<SftpFile[]>('/patients-of-interest/sftp-files');
    return data;
  }

  async testSftpConnection(config: SftpConfig): Promise<ConnectionResult> {
    const {data} = await this.http.post<ConnectionResult>(
      '/patients-of-interest/sftp-connection-tests',
      config
    );
    return data;
  }

  async saveSftpCredentials(credentials: SftpCredentials): Promise<void> {
    await this.http.put<void>('/patients-of-interest/sftp-credentials', credentials);
  }

  async acknowledgeCensus(acknowledgement: Acknowledgement): Promise<void> {
    await this.http.put<void>('/patients-of-interest/acknowledgement', acknowledgement);
  }

  // ------------------------------------------------------------ mapping steps

  async getLocationCandidates(method: LocationMethod): Promise<LocationCandidate[]> {
    const {data} = await this.http.get<LocationCandidate[]>(
      `/organization-identification/location-candidates?method=${encodeURIComponent(method)}`
    );
    return data;
  }

  async getHslocMappings(): Promise<HslocMapping[]> {
    const {data} = await this.http.get<HslocMapping[]>('/hsloc-mappings');
    return data;
  }

  async saveHslocMappings(mappings: HslocMapping[]): Promise<void> {
    await this.http.put<void>('/hsloc-mappings', mappings);
  }

  async getEncounterMappings(): Promise<EncounterMapping[]> {
    const {data} = await this.http.get<EncounterMapping[]>('/encounter-mappings');
    return data;
  }

  async saveEncounterMappings(mappings: EncounterMapping[]): Promise<void> {
    await this.http.put<void>('/encounter-mappings', mappings);
  }

  // ------------------------------------------------------------ mrn intake

  async getMrnIntake(): Promise<MrnIntake | null> {
    const {data} = await this.http.get<MrnIntake | null>('/mrn-intake');
    return data ?? null;
  }

  async saveMrnIntake(intake: MrnIntake): Promise<void> {
    await this.http.put<void>('/mrn-intake', intake);
  }

  async getPatientIdentifiers(): Promise<PatientIdentifier[]> {
    const {data} = await this.http.get<PatientIdentifier[]>('/mrn-intake/patient-identifiers');
    return data;
  }

  async getMrnIntakeOptions(): Promise<MrnIntakeOptions> {
    return cachedReference('mrn-intake-options', async () => {
      const {data} = await this.http.get<MrnIntakeOptions>('/mrn-intake/options');
      return data;
    });
  }

  // ------------------------------------------------------------ reporting

  async requestReport(request: ReportRequest): Promise<Operation<ReportSummary>> {
    const initial = await this.http.post<ReportSummary>('/reports', request);
    return pollOperation(this.http, initial, {isDone: isReportSettled});
  }

  async listReports(page: PageRequest): Promise<Paged<ReportDetail>> {
    const {data} = await this.http.get<Paged<ReportDetail>>(
      `/reports?page=${page.page}&pageSize=${page.pageSize}`
    );
    return data;
  }

  async getReport(reportId: string): Promise<ReportDetail> {
    const {data} = await this.http.get<ReportDetail>(`/reports/${encodeURIComponent(reportId)}`);
    return data;
  }

  async getReportPatients(reportId: string): Promise<ReportPatientEntry[]> {
    const {data} = await this.http.get<ReportPatientEntry[]>(
      `/reports/${encodeURIComponent(reportId)}/patients`
    );
    return data;
  }

  async getPatientMappingEvidence(reportId: string, patientId: string): Promise<PatientMappingEvidence> {
    const {data} = await this.http.get<PatientMappingEvidence>(
      `/reports/${encodeURIComponent(reportId)}/patients/${encodeURIComponent(patientId)}/mapping-evidence`
    );
    return data;
  }

  async getFacilityLocationOrgMappings(): Promise<LocationOrgMapping[]> {
    const {data} = await this.http.get<LocationOrgMapping[]>('/reports/location-org-mappings');
    return data;
  }

  async getPatientPreQualResults(reportId: string, patientId: string): Promise<PreQualIssue[]> {
    const {data} = await this.http.get<PreQualIssue[]>(
      `/reports/${encodeURIComponent(reportId)}/patients/${encodeURIComponent(patientId)}/pre-qual-results`
    );
    return data;
  }

  async getPatientStatuses(reportId: string): Promise<PatientPipeline[]> {
    const {data} = await this.http.get<PatientPipeline[]>(
      `/reports/${encodeURIComponent(reportId)}/patient-statuses`
    );
    return data;
  }

  async getQueryPlan(reportId: string): Promise<QueryPlan> {
    const {data} = await this.http.get<QueryPlan>(
      `/reports/${encodeURIComponent(reportId)}/query-plan`
    );
    return data;
  }

  async getAcquisitionLogs(reportId: string): Promise<AcquisitionLogEntry[]> {
    const {data} = await this.http.get<AcquisitionLogEntry[]>(
      `/reports/${encodeURIComponent(reportId)}/acquisition-logs`
    );
    return data;
  }

  async exportReportSummary(reportId: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(
      `/reports/${encodeURIComponent(reportId)}/summary-export`,
      BLOB_OPTIONS
    );
    return data;
  }

  async exportPatientReport(reportId: string, patientId: string, reportType: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(
      `/reports/${encodeURIComponent(reportId)}/patients/${encodeURIComponent(patientId)}/export?measure=${encodeURIComponent(reportType)}`,
      BLOB_OPTIONS
    );
    return data;
  }

  async getReportAcknowledgement(reportId: string): Promise<boolean | null> {
    const {data} = await this.http.get<{accepted: boolean | null}>(`/reports/${encodeURIComponent(reportId)}/acknowledgement`);
    return data.accepted;
  }

  async acknowledgeReport(reportId: string, acknowledgement: Acknowledgement): Promise<void> {
    await this.http.put<void>(`/reports/${encodeURIComponent(reportId)}/acknowledgement`, acknowledgement);
  }

  // ------------------------------------------------------------ reporting plan

  async getReportingPlan(): Promise<ReportingPlan> {
    const {data} = await this.http.get<ReportingPlan>('/reporting-plan');
    return data;
  }

  async getAvailableMeasures(): Promise<AvailableMeasure[]> {
    const {data} = await this.http.get<AvailableMeasure[]>('/reporting-plan/measures');
    return data;
  }

  // ------------------------------------------------------------ vendor instruction PDFs

  async getJwksInstructionsPdf(vendor: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(`/static/jwks-instructions/${encodeURIComponent(vendor)}`, BLOB_OPTIONS);
    return data;
  }

  async getLocationOrgResolutionPdf(): Promise<Blob> {
    const {data} = await this.http.get<Blob>('/static/location-org-resolution', BLOB_OPTIONS);
    return data;
  }

  async getCensusInstructionsPdf(vendor: string): Promise<Blob> {
    const {data} = await this.http.get<Blob>(`/static/census-instructions/${encodeURIComponent(vendor)}`, BLOB_OPTIONS);
    return data;
  }
}

const BLOB_OPTIONS = {responseType: RESPONSE_TYPE.blob} as const;

const WORKSHEET_LOCALE_PARAM = 'locale';

/** The task list as the BFF wraps it, on GET /onboarding/tasks and PUT /onboarding/vendor. */
interface TasksResponse<T = OnboardingTaskState> {
  tasks: T[];
}

function taskPath(task: OnboardingTaskKey): string {
  return `/onboarding/tasks/${encodeURIComponent(task)}`;
}

/** The task's RowVersion as an If-Match header, left off before the task's first save. */
function ifMatch(rowVersion: string | null): Record<string, string> | undefined {
  return rowVersion === null ? undefined : {[IF_MATCH_HEADER]: `"${rowVersion}"`};
}

const UNAVAILABLE_ROUTE = {
  MEASURES: 'GET /reference/measures'
} as const;

/** Thrown in place of a request to a route NHSN-App-BFF does not serve yet. */
export class BffEndpointUnavailableError extends Error {
  constructor(readonly route: string) {
    super(`NHSN-App-BFF does not serve ${route} yet.`);
    this.name = 'BffEndpointUnavailableError';
  }
}

function unavailable(route: string): Promise<never> {
  return Promise.reject(new BffEndpointUnavailableError(route));
}

function isReportSettled(value: unknown): boolean {
  const status = (value as ReportSummary | undefined)?.status;
  return status !== undefined && status !== 'Pending';
}

function normalizeBase(value: string): string {
  const trimmed = value.trim();
  if (!trimmed || trimmed === '/') {
    return '';
  }
  return trimmed.endsWith('/') ? trimmed.slice(0, -1) : trimmed;
}
