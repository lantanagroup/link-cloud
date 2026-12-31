import type {ApiClient} from '../../core/api/ApiClient';
import {createEmptyDraft, migrateDraft} from '../../core/onboarding/types';
import type {Operation} from '../../core/api/http';
import type * as C from '../../core/api/contracts';
import {ENCOUNTER_REFERENCE_CODES} from './fixtures/encounterReferenceCodes';
import {MOCK_HSLOC_CODES} from './hslocCodes';
import {FACILITY_TASK, HSLOC_REFERENCE, ONBOARDING_TASK_KEYS, SERVER_TASK, TASK_COMPLETE, TASK_DISPLAY_STATUS, TASK_IN_PROGRESS} from '../../core/shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../core/shared/censusConstants';
import {isValidFhirServerUrl} from '../../core/onboarding/tasks/rules';
import {connectionKey} from '../../core/onboarding/steps/server/connection';
import {HTTP_STATUS, HttpError} from '../../core/api/http';
import {mockFacilityStatus} from './facilityTask';
import {MOCK_CERNER_FILES, mockCensusPull, mockCernerValidation, mockListPatientCount, mockPoiEvidence, mockPoiStatus, type MockCensusPull, type MockCensusReview} from './poiTask';
import {mockServerEvidence, mockServerStatus, type MockConnectionTest} from './serverTask';

const DRAFT_KEY_PREFIX = 'nhsn-app-ui.mockDraft.';
const LATENCY_MS = 120;
const TASKS_KEY_PREFIX = 'nhsn-app-ui.mockTasks.';
const FACILITY_NAME_KEY_PREFIX = 'nhsn-app-ui.mockFacilityName.';

interface MockTaskRow {
  version: number;
  status: typeof TASK_COMPLETE | typeof TASK_IN_PROGRESS;
  values?: unknown;
  connectionTest?: MockConnectionTest;
  censusPull?: MockCensusPull;
  censusReview?: MockCensusReview;
}

type MockTaskRows = Partial<Record<C.OnboardingTaskKey, MockTaskRow>>;

const US_TIMEZONE_DEFINITIONS: ReadonlyArray<{id: string; label: string}> = [
  {id: 'America/New_York', label: 'Eastern Time'},
  {id: 'America/Detroit', label: 'Eastern Time'},
  {id: 'America/Kentucky/Louisville', label: 'Eastern Time'},
  {id: 'America/Kentucky/Monticello', label: 'Eastern Time'},
  {id: 'America/Indiana/Indianapolis', label: 'Eastern Time'},
  {id: 'America/Indiana/Vincennes', label: 'Eastern Time'},
  {id: 'America/Indiana/Winamac', label: 'Eastern Time'},
  {id: 'America/Indiana/Marengo', label: 'Eastern Time'},
  {id: 'America/Indiana/Petersburg', label: 'Eastern Time'},
  {id: 'America/Indiana/Vevay', label: 'Eastern Time'},
  {id: 'America/Indiana/Tell_City', label: 'Central Time'},
  {id: 'America/Indiana/Knox', label: 'Central Time'},
  {id: 'America/Chicago', label: 'Central Time'},
  {id: 'America/Menominee', label: 'Central Time'},
  {id: 'America/North_Dakota/Center', label: 'Central Time'},
  {id: 'America/North_Dakota/New_Salem', label: 'Central Time'},
  {id: 'America/North_Dakota/Beulah', label: 'Central Time'},
  {id: 'America/Denver', label: 'Mountain Time'},
  {id: 'America/Boise', label: 'Mountain Time'},
  {id: 'America/Phoenix', label: 'Mountain Time (no DST)'},
  {id: 'America/Los_Angeles', label: 'Pacific Time'},
  {id: 'America/Anchorage', label: 'Alaska Time'},
  {id: 'America/Juneau', label: 'Alaska Time'},
  {id: 'America/Sitka', label: 'Alaska Time'},
  {id: 'America/Metlakatla', label: 'Alaska Time'},
  {id: 'America/Yakutat', label: 'Alaska Time'},
  {id: 'America/Nome', label: 'Alaska Time'},
  {id: 'America/Adak', label: 'Hawaii-Aleutian Time'},
  {id: 'Pacific/Honolulu', label: 'Hawaii Time (no DST)'},
  {id: 'America/Puerto_Rico', label: 'Atlantic Time (Puerto Rico / US Virgin Islands)'},
  {id: 'Pacific/Guam', label: 'Chamorro Time (Guam)'},
  {id: 'Pacific/Saipan', label: 'Chamorro Time (N. Mariana Islands)'},
  {id: 'Pacific/Pago_Pago', label: 'Samoa Time (American Samoa)'}
];

function currentUtcOffsetMinutes(timeZone: string, at: Date): number {
  const offsetPart = new Intl.DateTimeFormat('en-US', {timeZone, timeZoneName: 'longOffset'})
    .formatToParts(at)
    .find(part => part.type === 'timeZoneName')?.value;
  const match = /GMT([+-])(\d{2}):(\d{2})/.exec(offsetPart ?? '');
  if (!match) {
    return 0;
  }
  const sign = match[1] === '-' ? -1 : 1;
  return sign * (Number(match[2]) * 60 + Number(match[3]));
}

function formatUtcOffset(totalMinutes: number): string {
  const sign = totalMinutes < 0 ? '-' : '+';
  const magnitude = Math.abs(totalMinutes);
  const hours = Math.floor(magnitude / 60).toString().padStart(2, '0');
  const minutes = (magnitude % 60).toString().padStart(2, '0');
  return `${sign}${hours}:${minutes}`;
}

// Sorted by current offset, ascending: most-negative (e.g. Pago Pago) first, most-positive
// (e.g. Guam) last. Ties - the many zones sharing a region's current offset - keep the
// array's declaration order, since Array#sort is stable.
function buildTimezones(): C.Timezone[] {
  const now = new Date();
  return US_TIMEZONE_DEFINITIONS.map(zone => ({...zone, offsetMinutes: currentUtcOffsetMinutes(zone.id, now)}))
    .sort((a, b) => a.offsetMinutes - b.offsetMinutes)
    .map(zone => ({id: zone.id, displayName: `${zone.id} — (UTC${formatUtcOffset(zone.offsetMinutes)}) ${zone.label}`}));
}

export class MockApiClient implements ApiClient {
  constructor(
    private readonly facilityId = 'MOCK-FACILITY-001',
    private readonly facilityName = 'Mock Facility',
    private readonly capabilities: C.Capabilities = {
      patientListWithNames: false,
      fhirConnectionProbe: false,
      sftpFileListing: false,
      onboardingRevisit: false,
      hslocLocationDisplayUpdate: false
    }
  ) {}

  private get draftKey(): string {
    return `${DRAFT_KEY_PREFIX}${this.facilityId}`;
  }

  private storedVendor(): C.EhrVendor | undefined {
    const raw = window.localStorage.getItem(this.draftKey);
    return raw ? migrateDraft(JSON.parse(raw)).facilityInfo.vendor : undefined;
  }

  // ------------------------------------------------------------ onboarding tasks (Phase 2)
  //
  // Stores each task's values and a version counter, and honours If-Match so the auto-save's
  // conflict path can be exercised. It does not re-implement prerequisites or invalidation - those
  // rules live only in the BFF - and of completion only Server's (see serverTask.ts), so the screen's
  // completed-task states can be reached offline. Any other saved task stays In Progress until
  // completeOnboardingTask, and every task without a row is Ready.

  private get tasksKey(): string {
    return `${TASKS_KEY_PREFIX}${this.facilityId}`;
  }

  private readTaskRows(): MockTaskRows {
    const raw = window.localStorage.getItem(this.tasksKey);
    return raw ? (JSON.parse(raw) as MockTaskRows) : {};
  }

  private writeTaskRow(task: C.OnboardingTaskKey, row: MockTaskRow): C.TaskSaved {
    const rows = {...this.readTaskRows(), [task]: row};
    window.localStorage.setItem(this.tasksKey, JSON.stringify(rows));
    return {rowVersion: mockRowVersion(row.version), dataHash: mockDataHash(row.values), tasks: mockTaskStates(rows)};
  }

  // Mirrors the BFF: a version for a missing row, or a missing version for an existing row, is a 412.
  private requireVersion(task: C.OnboardingTaskKey, rowVersion: string | null): MockTaskRow | undefined {
    const row = this.readTaskRows()[task];
    const current = row ? mockRowVersion(row.version) : null;
    if (current !== rowVersion) {
      throw new HttpError(HTTP_STATUS.preconditionFailed, `mock://onboarding/tasks/${task}`, {
        status: HTTP_STATUS.preconditionFailed,
        title: 'This task was changed in another tab or by another person.'
      });
    }
    return row;
  }

  // The vendor lives where /userinfo reads it in this mock (the stored draft's facilityInfo).
  async selectVendor(vendor: C.EhrVendor): Promise<C.OnboardingTaskState[]> {
    await tick();
    const raw = window.localStorage.getItem(this.draftKey);
    const draft = raw ? migrateDraft(JSON.parse(raw)) : createEmptyDraft();
    window.localStorage.setItem(this.draftKey, JSON.stringify({...draft, facilityInfo: {...draft.facilityInfo, vendor}}));
    return mockTaskStates(this.readTaskRows());
  }

  // Kept apart from the draft, as the BFF keeps it on the facility row; /userinfo prefers it.
  async renameFacility(facilityName: string): Promise<void> {
    await tick();
    window.localStorage.setItem(`${FACILITY_NAME_KEY_PREFIX}${this.facilityId}`, facilityName.trim());
  }

  async getOnboardingTasks(): Promise<C.OnboardingTaskState[]> {
    await tick();
    return mockTaskStates(this.readTaskRows());
  }

  async getOnboardingTask<K extends C.OnboardingTaskKey>(task: K): Promise<C.OnboardingTaskDetail<K>> {
    await tick();
    const row = this.readTaskRows()[task];
    const state = mockTaskStates(this.readTaskRows()).find(entry => entry.key === task);
    return {
      key: task,
      status: state?.status ?? 'Ready',
      rowVersion: row ? mockRowVersion(row.version) : null,
      dataHash: row ? mockDataHash(row.values) : null,
      values: (task === 'Poi'
        ? {...(row?.values as object), vendor: this.storedVendor()}
        : (row?.values ?? (task === 'Test' || task === 'Status' ? null : {}))) as C.OnboardingTaskDetail<K>['values'],
      evidence: mockEvidence(task, row)
    };
  }

  async getOnboardingTaskDetails(): Promise<C.OnboardingTaskDetail[]> {
    const open = mockTaskStates(this.readTaskRows()).filter(state => state.status !== TASK_DISPLAY_STATUS.NOT_AVAILABLE);
    const details = await Promise.all(open.map(state => this.getOnboardingTask(state.key)));
    return details.filter(detail => detail.values !== null);
  }

  async saveOnboardingTask<K extends C.AutoSavedTaskKey>(
    task: K,
    values: C.TaskValuesByKey[K],
    rowVersion: string | null
  ): Promise<C.TaskSaved> {
    await tick();
    const row = this.requireVersion(task, rowVersion);
    if (task === SERVER_TASK) {
      const server = values as C.ServerTaskValues;
      return this.writeTaskRow(task, {...bumped(row), values, status: mockServerStatus(server, row?.connectionTest)});
    }
    if (task === FACILITY_TASK) {
      return this.writeTaskRow(task, {...bumped(row), values, status: mockFacilityStatus(values as C.FacilityTaskValues, this.storedVendor())});
    }
    if (task === 'Poi') {
      return this.writeTaskRow(task, {...bumped(row), values, status: mockPoiStatus(values as C.PoiTaskValues, row?.censusPull, row?.censusReview)});
    }
    return this.writeTaskRow(task, {...bumped(row), values});
  }

  async testServerConnection(rowVersion: string | null, signal?: AbortSignal): Promise<C.ConnectionTestResponse> {
    await tick();
    if (signal?.aborted) {
      throw new DOMException('The connection test was cancelled.', 'AbortError');
    }
    const row = this.requireVersion(SERVER_TASK, rowVersion);
    const url = (row?.values as C.ServerTaskValues | undefined)?.fhirServerBaseUrl ?? '';
    const result: C.ConnectionResult = isValidFhirServerUrl(url)
      ? {success: true, messageKey: 'fhirServerInfo.messages.testSuccess', simulated: true}
      : {success: false, messageKey: 'fhirServerInfo.messages.invalidBaseUrl', simulated: true};
    const values = (row?.values ?? {}) as C.ServerTaskValues;
    const connectionTest: MockConnectionTest = {success: result.success, testedOn: new Date().toISOString(), valuesKey: connectionKey(values)};
    const saved = this.writeTaskRow(SERVER_TASK, {...bumped(row), connectionTest});
    return {...saved, result};
  }

  async pullCensus(rowVersion: string | null): Promise<C.CensusPullResponse> {
    await tick();
    const row = this.requireVersion('Poi', rowVersion);
    const {pull, lists} = mockCensusPull((row?.values ?? {}) as C.PoiTaskValues);
    const saved = this.writeTaskRow('Poi', {...bumped(row), censusPull: pull, censusReview: undefined, status: TASK_IN_PROGRESS});
    return {...saved, allListsFound: pull.allListsFound, failedListKey: pull.failedListKey, lists};
  }

  async validateCernerCensus(credentials: C.SftpCredentials, rowVersion: string | null): Promise<C.CernerCensusResponse> {
    await tick();
    const row = this.requireVersion('Poi', rowVersion);
    const {pull, response} = await mockCernerValidation((row?.values ?? {}) as C.PoiTaskValues, credentials.username);
    const saved = this.writeTaskRow('Poi', {...bumped(row), censusPull: pull, censusReview: undefined, status: TASK_IN_PROGRESS});
    return {...saved, ...response};
  }

  async reviewCensus(answer: C.CensusReviewAnswer, rowVersion: string | null, usernameHash?: string): Promise<C.TaskSaved> {
    await tick();
    const row = this.requireVersion('Poi', rowVersion);
    const values = (row?.values ?? {}) as C.PoiTaskValues;
    if (!row?.censusPull?.allListsFound || (row.censusPull.usernameHash && row.censusPull.usernameHash !== usernameHash)) {
      throw new HttpError(HTTP_STATUS.conflict, '/onboarding/tasks/poi/census-review');
    }
    const censusReview: MockCensusReview = {answer, reviewedOn: new Date().toISOString(), valuesKey: row.censusPull.valuesKey};
    return this.writeTaskRow('Poi', {...bumped(row), censusReview, status: mockPoiStatus(values, row.censusPull, censusReview)});
  }

  async completeOnboardingTask(task: C.ActionCompletedTaskKey): Promise<C.TaskSaved> {
    await tick();
    const row = this.readTaskRows()[task];
    return this.writeTaskRow(task, {...bumped(row), status: TASK_COMPLETE});
  }

  // ------------------------------------------------------------ session

  async getUserInfo(): Promise<C.UserInfoResponse> {
    await tick();
    const vendor = this.storedVendor();
    return {
      accessState: 'Allowed',
      email: 'facility.admin@example.invalid',
      name: 'Sample Facility Admin',
      isFacilityAdmin: true,
      isOnboarded: false,
      hasFacility: true,
      facilityId: this.facilityId,
      facilityName: window.localStorage.getItem(`${FACILITY_NAME_KEY_PREFIX}${this.facilityId}`) ?? this.facilityName,
      groups: ['FACADMIN'],
      availableNavigation: ['onboarding'],
      vendor,
      onboardingStatus: vendor ? 'InProgress' : 'NotStarted',
      capabilities: {
        patientListWithNames: false,
        fhirConnectionProbe: false,
        sftpFileListing: false,
        onboardingRevisit: false,
        hslocLocationDisplayUpdate: false
      }
    };
  }

  // ------------------------------------------------------------ draft

  async importDraft(): Promise<C.ImportResult> {
    await tick();
    return {accepted: true, cellErrors: [], fieldsImported: 0, totalFields: 17};
  }

  async getWorksheet(id: C.WorksheetId): Promise<Blob> {
    await tick();
    throw new Error(`The ${id} worksheet is served by the BFF. Switch the harness to live mode to download it.`);
  }

  async completeOnboarding(): Promise<C.CommitResult> {
    await tick();
    return {
      facilityId: this.facilityId,
      services: [
        {service: 'Tenant', stage: 1, status: 'committed'},
        {service: 'DataAcquisition', stage: 1, status: 'committed'},
        {service: 'Census', stage: 2, status: 'committed'},
        {service: 'QueryDispatch', stage: 2, status: 'committed'},
        {service: 'Report', stage: 2, status: 'committed'}
      ]
    };
  }

  async getCommitState(): Promise<C.CommitResult | null> {
    await tick();
    return null;
  }

  // ------------------------------------------------------------ reference data

  async getVendorProfiles(): Promise<C.VendorProfile[]> {
    await tick();
    return [
      {
        vendor: 'Epic',
        displayName: 'Epic',
        censusAcquisition: 'PatientList',
        patientListKeys: [...CENSUS_LIST_KEYS],
        locationMethods: ['location-identifier', 'custom-fhir-path'],
        documentKeys: {
          censusInstructions: 'epic-census-instructions',
          jwksInstructions: 'epic-jwks-instructions',
          locationOrgResolution: 'location-org-resolution'
        },
        hslocSourceLabel: 'Location.identifier.value'
      },
      {
        vendor: 'Cerner',
        displayName: 'Cerner',
        censusAcquisition: 'Sftp',
        patientListKeys: [],
        locationMethods: ['location-type', 'managing-org', 'custom-fhir-path'],
        documentKeys: {
          censusInstructions: 'cerner-census-instructions',
          jwksInstructions: 'cerner-jwks-instructions',
          locationOrgResolution: 'location-org-resolution'
        },
        hslocSourceLabel: 'Location.alias'
      }
    ];
  }

  async getTimezones(): Promise<C.Timezone[]> {
    await tick();
    return buildTimezones();
  }

  async getMeasures(): Promise<C.Measure[]> {
    await tick();
    return [
      {id: 'SAMPLE-MEASURE-1', name: 'Sample Measure One (simulated)'},
      {id: 'SAMPLE-MEASURE-2', name: 'Sample Measure Two (simulated)'}
    ];
  }

  async getHslocCodes(): Promise<C.HslocCode[]> {
    await tick();
    const labels = new Map<string, string>(HSLOC_REFERENCE.map(row => [row.code, row.label]));
    return MOCK_HSLOC_CODES.map(code => ({...code, cdcLabel: labels.get(code.code)}));
  }

  async getHslocCodesPage({page, pageSize, search}: C.PageRequest & {search?: string}): Promise<C.Paged<C.HslocCode>> {
    await tick();
    const q = search?.trim().toLowerCase();
    const matches = q
      ? MOCK_HSLOC_CODES.filter(c => `${c.code} ${c.display} ${c.definition ?? ''}`.toLowerCase().includes(q))
      : MOCK_HSLOC_CODES;
    const start = (page - 1) * pageSize;
    return {items: matches.slice(start, start + pageSize), page, pageSize, totalCount: matches.length};
  }

  async getEncounterCodes(query?: string): Promise<C.EncounterCode[]> {
    await tick();
    const q = query?.trim().toLowerCase();
    if (!q) {
      return ENCOUNTER_REFERENCE_CODES;
    }
    return ENCOUNTER_REFERENCE_CODES.filter(c =>
      `${c.system} ${c.code} ${c.display} ${c.category ?? ''} ${c.categoryName ?? ''}`
        .toLowerCase()
        .includes(q)
    );
  }

  async getEncounterCodesPage({page, pageSize, search, system}: C.PageRequest & {search?: string; system?: string}): Promise<C.Paged<C.EncounterCode>> {
    await tick();
    const q = search?.trim().toLowerCase();
    const matches = ENCOUNTER_REFERENCE_CODES.filter(
      c => (!system || c.system.toLowerCase() === system.toLowerCase()) && (!q || `${c.code} ${c.display}`.toLowerCase().includes(q))
    );
    const start = (page - 1) * pageSize;
    return {items: matches.slice(start, start + pageSize), page, pageSize, totalCount: matches.length};
  }

  async lookupEncounterCode(system: string, code: string): Promise<C.EncounterCodeDetail | null> {
    await tick();
    const match = ENCOUNTER_REFERENCE_CODES.find(c => c.system === system && c.code === code);
    if (!match) {
      return null;
    }
    return {system, code, display: match.display, name: `${system} (simulated)`, version: '1.0.0-simulated'};
  }

  async getDocument(documentKey: string): Promise<Blob> {
    await tick();
    return new Blob([`simulated document: ${documentKey}`], {type: 'text/plain'});
  }

  // ------------------------------------------------------------ capability-gated

  async testFhirConnection(config: C.FhirConfig): Promise<C.ConnectionResult> {
    await tick();
    if (!isValidFhirServerUrl(config.fhirServerBaseUrl)) {
      return {success: false, messageKey: 'fhirServerInfo.messages.invalidBaseUrl', simulated: true};
    }
    return {success: true, messageKey: 'fhirServerInfo.messages.testSuccess', simulated: true};
  }

  async queryPatientList(key: C.CensusListKey): Promise<C.CensusListResult> {
    await tick();
    const count = 5 + Math.floor(Math.random() * 46);
    return {listKey: key, patientCount: count, patients: patients(count), simulated: true};
  }

  async queryPatientLists(): Promise<C.CensusListResult[]> {
    return Promise.all(CENSUS_LIST_KEYS.map(key => this.queryPatientList(key)));
  }

  async getPatientListPage(
    key: C.CensusListKey,
    {page, pageSize, search, sortBy = 'Id', descending = false}: C.CensusPatientQuery
  ): Promise<C.Paged<C.CensusPatient>> {
    await tick();
    const term = (search ?? '').toLowerCase();
    const field = {Id: 'id', LastName: 'lastName', FirstName: 'firstName'}[sortBy] as 'id' | 'lastName' | 'firstName';
    const values = (this.readTaskRows().Poi?.values ?? {}) as C.PoiTaskValues;
    const matching = patients(mockListPatientCount(values, key))
      .filter(patient => `${patient.id} ${patient.lastName} ${patient.firstName}`.toLowerCase().includes(term))
      .sort((a, b) => (a[field] ?? '').localeCompare(b[field] ?? '', undefined, {numeric: true}) * (descending ? -1 : 1));
    return {items: matching.slice((page - 1) * pageSize, page * pageSize), page, pageSize, totalCount: matching.length};
  }

  async exportPatientList(key: C.CensusListKey): Promise<Blob> {
    await tick();
    const values = (this.readTaskRows().Poi?.values ?? {}) as C.PoiTaskValues;
    const rows = patients(mockListPatientCount(values, key)).map(patient => `${patient.id},${patient.lastName},${patient.firstName}`);
    return new Blob([['FHIR Patient ID,Last name,First name', ...rows].join('\n')], {type: 'text/csv'});
  }

  async exportAllPatientLists(): Promise<Blob> {
    await tick();
    throw new Error('The zip of all lists is built by the BFF. Switch the harness to live mode to download it.');
  }

  async exportSftpFile(fileName: string): Promise<Blob> {
    await tick();
    const file = MOCK_CERNER_FILES.find(candidate => candidate.fileName === fileName);
    if (!file) {
      throw new Error('That file is not part of the last validation.');
    }
    const rows = file.patients.map(patient => `${patient.id},${patient.lastName},${patient.firstName},${patient.admitDate}`);
    return new Blob([['FHIR Patient ID,Last name,First name,Admit date', ...rows].join('\n')], {type: 'text/csv'});
  }

  async exportAllSftpFiles(): Promise<Blob> {
    await tick();
    throw new Error('The zip of all files is built by the BFF. Switch the harness to live mode to download it.');
  }

  async listSftpFiles(): Promise<C.SftpFile[]> {
    await tick();
    const queriedAt = new Date().toISOString();
    const fileCount = 2 + Math.floor(Math.random() * 4);
    let patientSeq = 0;
    return Array.from({length: fileCount}, (_, fileIndex) => {
      const patientCount = 3 + Math.floor(Math.random() * 13);
      const patientIds = Array.from({length: patientCount}, () => {
        patientSeq += 1;
        return `SIMULATED-PATIENT-${String(patientSeq).padStart(4, '0')}`;
      });
      return {
        fileName: `census_extract_${fileIndex + 1}_${queriedAt.slice(0, 10)}.csv`,
        queriedAt,
        patientIds,
        simulated: true
      };
    });
  }

  async testSftpConnection(): Promise<C.ConnectionResult> {
    await tick();
    return {success: true, messageKey: 'census.sftp.simulated', simulated: true};
  }

  async saveSftpCredentials(): Promise<void> {
    await tick();
  }

  async acknowledgeCensus(): Promise<void> {
    await tick();
  }

  // ------------------------------------------------------------ mapping steps

  async getLocationCandidates(method: C.LocationMethod): Promise<C.LocationCandidate[]> {
    await tick();
    if (method === 'location-type') {
      const typeCodings: C.LocationTypeCoding[] = [
        {system: 'https://fhir.cerner.com/ecosystem/codeSet/72', code: '783', display: 'Facility(s)'}
      ];
      const names = [
        this.facilityName || 'Unnamed Facility',
        'Resurrection Medical Center',
        'UI Health',
        'Endeavor Health',
        'Gottlieb Memorial',
        'Loretto Hospital',
        'Community First Medical',
        'Humboldt Health'
      ];
      return names.map((display, index) => ({
        id: `SIMULATED-LOC-${String(index + 1).padStart(3, '0')}`,
        display,
        typeText: 'Facility(s)',
        typeCodings
      }));
    }

    return [{id: 'SIMULATED-LOC-1', display: 'Simulated Location 1'}];
  }

  async getHslocMappings(): Promise<C.HslocMapping[]> {
    await tick();
    return [];
  }

  async saveHslocMappings(): Promise<void> {
    await tick();
  }

  async getEncounterMappings(): Promise<C.EncounterMapping[]> {
    await tick();
    return [];
  }

  async saveEncounterMappings(): Promise<void> {
    await tick();
  }

  // ------------------------------------------------------------ mrn intake

  async getMrnIntake(): Promise<C.MrnIntake | null> {
    await tick();
    return null;
  }

  async saveMrnIntake(): Promise<void> {
    await tick();
  }

  async getMrnIntakeOptions(): Promise<C.MrnIntakeOptions> {
    await tick();
    return {
      multipleMrnTypes: [
        {value: 'empi', labelKey: 'onboarding:mrnIntake.multipleMrn.types.empi'},
        {value: 'legacy', labelKey: 'onboarding:mrnIntake.multipleMrn.types.legacy'},
        {value: 'facility', labelKey: 'onboarding:mrnIntake.multipleMrn.types.facility'},
        {value: 'visit', labelKey: 'onboarding:mrnIntake.multipleMrn.types.visit'},
        {value: 'other', labelKey: 'onboarding:mrnIntake.multipleMrn.types.other'}
      ],
      varianceTypes: [
        {value: 'facility', labelKey: 'onboarding:mrnIntake.variance.types.facility'},
        {value: 'campus', labelKey: 'onboarding:mrnIntake.variance.types.campus'},
        {value: 'setting', labelKey: 'onboarding:mrnIntake.variance.types.setting'},
        {value: 'ehr_instance', labelKey: 'onboarding:mrnIntake.variance.types.ehrInstance'},
        {value: 'other', labelKey: 'onboarding:mrnIntake.variance.types.other'}
      ],
      changeTypes: [
        {value: 'merge', labelKey: 'onboarding:mrnIntake.changes.types.merge'},
        {value: 'transfer', labelKey: 'onboarding:mrnIntake.changes.types.transfer'},
        {value: 'correction', labelKey: 'onboarding:mrnIntake.changes.types.correction'},
        {value: 'other', labelKey: 'onboarding:mrnIntake.changes.types.other'}
      ]
    };
  }

  async getPatientIdentifiers(): Promise<C.PatientIdentifier[]> {
    await tick();
    return ids(3).map((patientId, index) => ({
      patientId,
      elements: [
        {
          value: `MPI-${1000 + index}`,
          type: 'MR (Medical record number)',
          system: 'http://example.invalid/fhir/identifier/empi',
          use: 'usual',
          assigner: this.facilityName,
          periodStart: '2019-01-01'
        },
        {
          value: `SIM-${patientId}`,
          type: 'MR (Medical record number)',
          system: 'http://example.invalid/fhir/identifier/legacy-mrn'
        }
      ]
    }));
  }

  // ------------------------------------------------------------ reporting

  // Pending, matching the real request: the id is assigned synchronously and
  // the report is generated behind it. A step that navigated on Complete here
  // would be built against a fiction.
  async requestReport(request: C.ReportRequest): Promise<Operation<C.ReportSummary>> {
    await tick();
    return immediate({...this.buildReport(request), status: 'Pending'});
  }

  async listReports(page: C.PageRequest): Promise<C.Paged<C.ReportDetail>> {
    await tick();
    return {items: [], page: page.page, pageSize: page.pageSize, totalCount: 0};
  }

  async getReport(reportId: string): Promise<C.ReportDetail> {
    await tick();
    return {
      ...this.buildReport({
        measures: ['NHSNGlycemicControlHypoglycemicInitialPopulation'],
        startDate: '',
        endDate: '',
        patientIds: []
      }),
      reportId,
      measureMapping: []
    };
  }

  async getPatientMappingEvidence(): Promise<C.PatientMappingEvidence> {
    await tick();
    return {
      locationOrg: {
        encounterCount: 3,
        orgEncounterCount: 3,
        assumedOrgEncounterCount: 0,
        matches: [
          {locationId: '783', locationName: 'UI Health', locationAlias: 'UI Health', isOrgLocation: true},
          {locationId: '783', locationName: 'Endeavor Health', locationAlias: 'Endeavor Health', isOrgLocation: true}
        ]
      },
      codeMaps: [
        {sourceSystem: 'http://mysite.org/fhir/encounter-type', targetSystem: 'CPT', mappedCount: 2, unmappedCount: 1, failureCount: 0, unmappedCodes: ['UNMAPPED-32']},
        {sourceSystem: 'Location.identifier', targetSystem: 'HSLOC', mappedCount: 0, unmappedCount: 1, failureCount: 0, unmappedCodes: ['UNMAPPED-LOC-0']}
      ]
    };
  }

  async getFacilityLocationOrgMappings(): Promise<C.LocationOrgMapping[]> {
    await tick();
    return [
      {locationId: '783', locationName: 'UI Health', locationAlias: 'UI Health', isOrgLocation: true, isActive: true},
      {locationId: '784', locationName: 'Endeavor Health', locationAlias: 'Endeavor Health', isOrgLocation: false, isActive: true}
    ];
  }

  async getPatientPreQualResults(): Promise<C.PreQualIssue[]> {
    await tick();
    return [];
  }

  async getReportPatients(): Promise<C.ReportPatientEntry[]> {
    await tick();
    return ids(3).map(patientId => ({
      patientId,
      reportingStatus: 'PassedValidation' as const,
      resourceCount: 12,
      resourceCountsByType: {Patient: 1, Encounter: 4, Location: 2, MedicationRequest: 5},
      locationOrgMapped: true,
      encounterMapped: true,
      hslocMapped: true,
      hasPreQualResults: true,
      measureReports: [
        {
          reportType: 'NHSNGlycemicControlHypoglycemicInitialPopulation',
          resourceCount: 12,
          resourceCountsByType: {Patient: 1, Encounter: 4, Location: 2, MedicationRequest: 5}
        }
      ]
    }));
  }

  async getPatientStatuses(): Promise<C.PatientPipeline[]> {
    await tick();
    return ids(3).map(patientId => ({
      patientId,
      status: 'PendingValidation',
      currentNode: 'pending-validation',
      resourceCount: 12,
      nodes: [
        {id: 'initial-acquisition', state: 'complete' as const},
        {id: 'initial-normalization', state: 'complete' as const},
        {id: 'initial-evaluation', state: 'complete' as const},
        {id: 'pending-validation', state: 'current' as const},
        {id: 'passed-validation', state: 'pending' as const}
      ]
    }));
  }

  async getQueryPlan(reportId: string): Promise<C.QueryPlan> {
    await tick();
    const planJson = JSON.stringify({
      PlanName: 'Simulated-ACHMonthly',
      EHRDescription: 'Epic (simulated)',
      LookBack: 'P0D',
      InitialQueries: {
        '0': {
          ResourceType: 'Patient',
          QueryConfigType: 'Parameter',
          Parameters: [{Name: '_id', Variable: 'patientId'}]
        },
        '1': {
          ResourceType: 'Encounter',
          QueryConfigType: 'Parameter',
          Parameters: [
            {Name: 'patient', Variable: 'patientId'},
            {Name: 'date', Literal: 'ge2026-01-01'}
          ]
        }
      },
      SupplementalQueries: {
        '0': {
          ResourceType: 'Location',
          QueryConfigType: 'Reference',
          OperationType: 'Search',
          Paged: true,
          Parameters: [{Name: '_id', Variable: 'locationId'}]
        }
      }
    });
    return {reportId, planJson};
  }

  async getAcquisitionLogs(): Promise<C.AcquisitionLogEntry[]> {
    await tick();
    return ids(3).flatMap(patientId => [
      {patientId, resource: 'Patient', queryPhase: 'Initial', queryType: 'Read', parameters: [], status: 'Completed'},
      {
        patientId,
        resource: 'Encounter',
        queryPhase: 'Initial',
        queryType: 'Search',
        parameters: [`patient=${patientId}`, 'date=ge2026-01-01'],
        status: 'Completed'
      },
      {
        patientId,
        resource: 'Location',
        queryPhase: 'Supplemental',
        queryType: 'Search',
        parameters: ['_id=SIMULATED-LOC-1'],
        status: 'Pending'
      }
    ]);
  }

  async exportReportSummary(): Promise<Blob> {
    await tick();
    return new Blob(['simulated report summary'], {type: 'text/plain'});
  }

  async exportPatientReport(reportId: string, patientId: string, reportType: string): Promise<Blob> {
    await tick();
    const measureReport = {
      resourceType: 'MeasureReport',
      id: `${reportId}-${patientId}-${reportType}`,
      status: 'complete',
      type: 'individual',
      measure: reportType,
      subject: {reference: `Patient/${patientId}`},
      extension: [{url: 'urn:nhsn-link:reportingStatus', valueString: 'PassedValidation (simulated)'}]
    };
    const patient = {resourceType: 'Patient', id: patientId};
    const location = {
      resourceType: 'Location',
      id: 'SIMULATED-LOC-1',
      physicalType: {
        coding: [
          {
            system: 'https://fhir.cerner.com/e8a84236-c258-4952-98b7-a6ff8a9c587a/codeSet/222',
            code: '801',
            display: 'Room(s)'
          }
        ]
      }
    };
    const encounter = {
      resourceType: 'Encounter',
      id: `${patientId}-enc-1`,
      subject: {reference: `Patient/${patientId}`},
      location: [{location: {reference: `Location/${location.id}`}}]
    };
    const ndjson = [measureReport, patient, encounter, location]
      .map(resource => JSON.stringify(resource))
      .join('\n');
    return new Blob([ndjson], {type: 'application/x-ndjson'});
  }

  async getReportAcknowledgement(): Promise<boolean | null> {
    await tick();
    return null;
  }

  async acknowledgeReport(): Promise<void> {
    await tick();
  }

  // ------------------------------------------------------------ reporting plan

  async getReportingPlan(): Promise<C.ReportingPlan> {
    await tick();
    const recurring: C.ReportingPlanMeasure[] = [
      {name: 'Sepsis Surveillance (simulated)', frequency: 'Monthly'},
      {name: 'Glycemic Control Module (simulated)', frequency: 'Monthly'},
      {name: 'Respiratory Pathogens Surveillance (simulated)', frequency: 'Daily'},
      {name: 'Bacteremia & Fungemia Surveillance (simulated)', frequency: 'Monthly'},
      {name: 'C. Difficile Infection (simulated)', frequency: null}
    ];
    return {
      rows: [
        {month: 'September', monthNumber: 9, year: 2026, measures: [recurring[1]]},
        {month: 'October', monthNumber: 10, year: 2026, measures: recurring.slice(0, 2)},
        {month: 'November', monthNumber: 11, year: 2026, measures: recurring.slice(0, 3)},
        {month: 'December', monthNumber: 12, year: 2026, measures: recurring},
        {month: 'January', monthNumber: 1, year: 2027, measures: recurring},
        {month: 'February', monthNumber: 2, year: 2027, measures: recurring}
      ]
    };
  }

  async getAvailableMeasures(): Promise<C.AvailableMeasure[]> {
    await tick();
    return [
      {
        name: 'Glycemic Control (simulated)',
        digitalQualityMeasure: 'NHSNGlycemicControlHypoglycemicInitialPopulation'
      },
      {
        name: 'Acute Care Hospital Monthly (simulated)',
        digitalQualityMeasure: 'NHSNAcuteCareHospitalMonthlyInitialPopulation'
      }
    ];
  }

  async getJwksInstructionsPdf(vendor: string): Promise<Blob> {
    await tick();
    const body = `Simulated ${vendor} JWKS instructions PDF.\n\nNo backend is connected in mock mode — against the real BFF this downloads the actual instructions PDF.`;
    return new Blob([body], {type: 'text/plain;charset=utf-8'});
  }

  async getLocationOrgResolutionPdf(): Promise<Blob> {
    await tick();
    const body = 'Simulated Location Org Resolution PDF.\n\nNo backend is connected in mock mode — against the real BFF this downloads the actual instructions PDF.';
    return new Blob([body], {type: 'text/plain;charset=utf-8'});
  }

  async getCensusInstructionsPdf(vendor: string): Promise<Blob> {
    await tick();
    const body = `Simulated ${vendor} census instructions PDF.\n\nNo backend is connected in mock mode — against the real BFF this downloads the actual instructions PDF.`;
    return new Blob([body], {type: 'text/plain;charset=utf-8'});
  }

  private buildReport(request: C.ReportRequest): C.ReportSummary {
    return {
      reportId: 'SIMULATED-REPORT-0001',
      measures: request.measures,
      patientCount: request.patientIds.length,
      startDate: request.startDate,
      endDate: request.endDate,
      createDate: new Date().toISOString(),
      status: 'Complete'
    };
  }
}

function ids(count: number): string[] {
  return Array.from({length: count}, (_, i) => `SIMULATED-PATIENT-${String(i + 1).padStart(4, '0')}`);
}

function patients(count: number): C.CensusPatient[] {
  return ids(count).map((id, i) => ({
    id,
    name: `Patient, Simulated ${i + 1}`,
    lastName: 'Patient',
    firstName: `Simulated ${i + 1}`
  }));
}

// The next version of a task row: evidence actions change the row, so they move the version too.
function bumped(row: MockTaskRow | undefined): MockTaskRow {
  const current: MockTaskRow = row ?? {version: 0, status: TASK_IN_PROGRESS};
  return {...current, version: current.version + 1};
}

export function mockDataHash(values: unknown): string | null {
  return values === undefined ? null : JSON.stringify(values);
}

function mockRowVersion(version: number): string {
  return btoa(`mock-row-${version}`);
}

function mockTaskStates(rows: MockTaskRows): C.OnboardingTaskState[] {
  return ONBOARDING_TASK_KEYS.map(key => ({key, status: rows[key]?.status ?? 'Ready'}));
}

function mockEvidence(task: C.OnboardingTaskKey, row: MockTaskRow | undefined): C.TaskEvidence {
  if (task === SERVER_TASK) {
    return mockServerEvidence((row?.values ?? {}) as C.ServerTaskValues, row?.connectionTest);
  }
  return task === 'Poi' ? mockPoiEvidence((row?.values ?? {}) as C.PoiTaskValues, row?.censusPull, row?.censusReview) : {};
}

function tick(): Promise<void> {
  return new Promise(resolve => setTimeout(resolve, LATENCY_MS));
}

function immediate<T>(value: T): Operation<T> {
  return {
    state: 'succeeded',
    result: () => Promise.resolve(value),
    cancel: () => undefined
  };
}
