import {importPKCS8, SignJWT} from 'jose';
import type {ApiClient} from '../../core/api/ApiClient';
import type {TestUserProfile} from './models';

export class TestAuthApiClient implements ApiClient {
  constructor(
    private readonly inner: ApiClient,
    private readonly profile: TestUserProfile,
    private readonly onFacilityRenamed?: (facilityName: string) => void
  ) {
    installAuthHeaderInterceptor(profile);
  }

  // Every method delegates; the header is attached by the interceptor below.
  getUserInfo = () => this.inner.getUserInfo();
  importDraft: ApiClient['importDraft'] = file => this.inner.importDraft(file);
  getWorksheet: ApiClient['getWorksheet'] = (id, locale) => this.inner.getWorksheet(id, locale);
  completeOnboarding = () => this.inner.completeOnboarding();
  getCommitState = () => this.inner.getCommitState();

  getOnboardingTasks = () => this.inner.getOnboardingTasks();
  getOnboardingTask: ApiClient['getOnboardingTask'] = task => this.inner.getOnboardingTask(task);
  getOnboardingTaskDetails = () => this.inner.getOnboardingTaskDetails();
  saveOnboardingTask: ApiClient['saveOnboardingTask'] = (task, values, rowVersion, options) =>
    this.inner.saveOnboardingTask(task, values, rowVersion, options);
  testServerConnection: ApiClient['testServerConnection'] = (rowVersion, signal) => this.inner.testServerConnection(rowVersion, signal);
  pullCensus: ApiClient['pullCensus'] = rowVersion => this.inner.pullCensus(rowVersion);
  validateCernerCensus: ApiClient['validateCernerCensus'] = (credentials, rowVersion) => this.inner.validateCernerCensus(credentials, rowVersion);
  reviewCensus: ApiClient['reviewCensus'] = (answer, rowVersion, usernameHash) => this.inner.reviewCensus(answer, rowVersion, usernameHash);
  completeOnboardingTask: ApiClient['completeOnboardingTask'] = task => this.inner.completeOnboardingTask(task);
  selectVendor: ApiClient['selectVendor'] = vendor => this.inner.selectVendor(vendor);
  renameFacility: ApiClient['renameFacility'] = async facilityName => {
    await this.inner.renameFacility(facilityName);
    this.onFacilityRenamed?.(facilityName);
  };

  getVendorProfiles = () => this.inner.getVendorProfiles();
  getTimezones = () => this.inner.getTimezones();
  getMeasures = () => this.inner.getMeasures();
  getHslocCodes = () => this.inner.getHslocCodes();
  getHslocCodesPage: ApiClient['getHslocCodesPage'] = request => this.inner.getHslocCodesPage(request);
  getEncounterCodes: ApiClient['getEncounterCodes'] = q => this.inner.getEncounterCodes(q);
  getEncounterCodesPage: ApiClient['getEncounterCodesPage'] = request => this.inner.getEncounterCodesPage(request);
  lookupEncounterCode: ApiClient['lookupEncounterCode'] = (system, code) => this.inner.lookupEncounterCode(system, code);
  getDocument: ApiClient['getDocument'] = key => this.inner.getDocument(key);

  testFhirConnection: ApiClient['testFhirConnection'] = c => this.inner.testFhirConnection(c);

  queryPatientList: ApiClient['queryPatientList'] = k => this.inner.queryPatientList(k);
  queryPatientLists = () => this.inner.queryPatientLists();
  getPatientListPage: ApiClient['getPatientListPage'] = (k, p) => this.inner.getPatientListPage(k, p);
  exportPatientList: ApiClient['exportPatientList'] = (k, language) => this.inner.exportPatientList(k, language);
  exportAllPatientLists: ApiClient['exportAllPatientLists'] = language => this.inner.exportAllPatientLists(language);
  exportSftpFile: ApiClient['exportSftpFile'] = (fileName, language) => this.inner.exportSftpFile(fileName, language);
  exportAllSftpFiles: ApiClient['exportAllSftpFiles'] = language => this.inner.exportAllSftpFiles(language);
  listSftpFiles = () => this.inner.listSftpFiles();
  testSftpConnection: ApiClient['testSftpConnection'] = c => this.inner.testSftpConnection(c);
  saveSftpCredentials: ApiClient['saveSftpCredentials'] = c => this.inner.saveSftpCredentials(c);
  acknowledgeCensus: ApiClient['acknowledgeCensus'] = a => this.inner.acknowledgeCensus(a);

  getLocationCandidates: ApiClient['getLocationCandidates'] = m =>
    this.inner.getLocationCandidates(m);
  getHslocMappings = () => this.inner.getHslocMappings();
  saveHslocMappings: ApiClient['saveHslocMappings'] = m => this.inner.saveHslocMappings(m);
  getEncounterMappings = () => this.inner.getEncounterMappings();
  saveEncounterMappings: ApiClient['saveEncounterMappings'] = m => this.inner.saveEncounterMappings(m);

  getMrnIntake = () => this.inner.getMrnIntake();
  saveMrnIntake: ApiClient['saveMrnIntake'] = i => this.inner.saveMrnIntake(i);
  getPatientIdentifiers = () => this.inner.getPatientIdentifiers();
  getMrnIntakeOptions = () => this.inner.getMrnIntakeOptions();

  requestReport: ApiClient['requestReport'] = r => this.inner.requestReport(r);
  listReports: ApiClient['listReports'] = p => this.inner.listReports(p);
  getReport: ApiClient['getReport'] = id => this.inner.getReport(id);
  getReportPatients: ApiClient['getReportPatients'] = id => this.inner.getReportPatients(id);
  getPatientMappingEvidence: ApiClient['getPatientMappingEvidence'] = (reportId, patientId) =>
    this.inner.getPatientMappingEvidence(reportId, patientId);
  getFacilityLocationOrgMappings: ApiClient['getFacilityLocationOrgMappings'] = () =>
    this.inner.getFacilityLocationOrgMappings();
  getPatientPreQualResults: ApiClient['getPatientPreQualResults'] = (reportId, patientId) =>
    this.inner.getPatientPreQualResults(reportId, patientId);
  getPatientStatuses: ApiClient['getPatientStatuses'] = id => this.inner.getPatientStatuses(id);
  getQueryPlan: ApiClient['getQueryPlan'] = id => this.inner.getQueryPlan(id);
  getAcquisitionLogs: ApiClient['getAcquisitionLogs'] = id => this.inner.getAcquisitionLogs(id);
  exportReportSummary: ApiClient['exportReportSummary'] = id => this.inner.exportReportSummary(id);
  exportPatientReport: ApiClient['exportPatientReport'] = (reportId, patientId, reportType) =>
    this.inner.exportPatientReport(reportId, patientId, reportType);
  getReportAcknowledgement: ApiClient['getReportAcknowledgement'] = id => this.inner.getReportAcknowledgement(id);
  acknowledgeReport: ApiClient['acknowledgeReport'] = (id, a) => this.inner.acknowledgeReport(id, a);

  getReportingPlan = () => this.inner.getReportingPlan();
  getAvailableMeasures = () => this.inner.getAvailableMeasures();

  getJwksInstructionsPdf: ApiClient['getJwksInstructionsPdf'] = vendor =>
    this.inner.getJwksInstructionsPdf(vendor);
  getLocationOrgResolutionPdf = () => this.inner.getLocationOrgResolutionPdf();
  getCensusInstructionsPdf: ApiClient['getCensusInstructionsPdf'] = vendor =>
    this.inner.getCensusInstructionsPdf(vendor);
}

let installed = false;
let currentProfile: TestUserProfile | null = null;

function installAuthHeaderInterceptor(profile: TestUserProfile): void {
  currentProfile = profile;
  if (installed) {
    return;
  }
  installed = true;

  const originalFetch = window.fetch.bind(window);
  window.fetch = async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    if (!url.includes('/nhsn-app-bff/') || !currentProfile) {
      return originalFetch(input, init);
    }

    const headers = new Headers(init?.headers);
    headers.set('Authorization', `Bearer ${await createSignedJwt(currentProfile)}`);
    return originalFetch(input, {...init, headers});
  };
}

async function createSignedJwt(profile: TestUserProfile): Promise<string> {
  const pem = normalizePem(profile.privateKeyPem);
  if (!pem) {
    throw new Error('A private key PEM is required for the harness to sign test JWTs.');
  }
  if (!profile.issuer.trim()) {
    throw new Error('An issuer is required for the harness to sign test JWTs.');
  }

  let privateKey;
  try {
    privateKey = await importPKCS8(pem, 'ES256');
  } catch (error) {
    const detail = error instanceof Error && error.message ? ` ${error.message}` : '';
    throw new Error(
      'The JWT private key PEM could not be parsed for ES256 signing. Make sure the key is a ' +
        'valid PKCS#8 private key, includes BEGIN/END PRIVATE KEY lines, and uses real line ' +
        'breaks instead of escaped \\n sequences.' +
        detail
    );
  }

  const header: {alg: 'ES256'; typ: 'JWT'; kid?: string} = {alg: 'ES256', typ: 'JWT'};
  if (profile.keyId.trim()) {
    header.kid = profile.keyId.trim();
  }

  return new SignJWT({
    upn: profile.email,
    userId: profile.email,
    userName: profile.name,
    userLoggedInAs: profile.name,
    groups: profile.groups,
    facility: profile.facilityId,
    facilityName: profile.facilityName
  })
    .setProtectedHeader(header)
    .setIssuer(profile.issuer)
    .setSubject(profile.email)
    .setAudience('nhsn-app-bff')
    .setIssuedAt()
    .setExpirationTime('15m')
    .sign(privateKey);
}

function normalizePem(value: string): string {
  const normalized = value.replace(/\r\n/g, '\n').replace(/\\n/g, '\n').trim();
  const match = normalized.match(
    /-----BEGIN PRIVATE KEY-----([A-Za-z0-9+/=\s]+)-----END PRIVATE KEY-----/s
  );
  if (!match) {
    return normalized;
  }
  const body = match[1].replace(/\s+/g, '');
  const wrapped = body.match(/.{1,64}/g)?.join('\n') ?? body;
  return ['-----BEGIN PRIVATE KEY-----', wrapped, '-----END PRIVATE KEY-----'].join('\n');
}
