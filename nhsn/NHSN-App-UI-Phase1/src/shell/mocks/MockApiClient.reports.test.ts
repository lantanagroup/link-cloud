import {beforeEach, describe, expect, it} from 'vitest';
import type {ReportRequest} from '../../core/api/contracts';
import {createEmptyDraft} from '../../core/onboarding/types';
import {MockApiClient} from './MockApiClient';

/**
 * The reports mock mode remembers (LEGLINK-1771). `listReports` used to answer an empty page
 * whatever had been requested, so a report could be generated but never listed, opened or
 * acknowledged, and Report Results was a dead end in mock mode.
 */
const GLYCEMIC = 'NHSNGlycemicControlHypoglycemicInitialPopulation';
const ACUTE_CARE = 'NHSNAcuteCareHospitalMonthlyInitialPopulation';
const FIRST_PAGE = {page: 1, pageSize: 50};
const ACCEPTED = {kind: 'ReportAccuracy', accepted: true, statementKey: 'report-accuracy'} as const;

function request(overrides: Partial<ReportRequest> = {}): ReportRequest {
  return {
    measures: [GLYCEMIC],
    startDate: '2026-10-01',
    endDate: '2026-10-31',
    patientIds: ['patient-001', 'patient-002'],
    ...overrides
  };
}

async function generate(client: MockApiClient, overrides: Partial<ReportRequest> = {}) {
  return (await client.requestReport(request(overrides))).result();
}

describe('MockApiClient, generated reports', () => {
  beforeEach(() => {
    window.localStorage.clear();
  });

  it('lists nothing until a report has been generated', async () => {
    const page = await new MockApiClient().listReports(FIRST_PAGE);

    expect(page.items).toEqual([]);
    expect(page.totalCount).toBe(0);
  });

  it('accepts a request as Pending and lists the report it generated', async () => {
    const client = new MockApiClient();

    const accepted = await generate(client);

    expect(accepted.reportId).toBe('SIMULATED-REPORT-0001');
    expect(accepted.status).toBe('Pending');
    const page = await client.listReports(FIRST_PAGE);
    expect(page.totalCount).toBe(1);
    expect(page.items[0]).toMatchObject({
      reportId: 'SIMULATED-REPORT-0001',
      measures: [GLYCEMIC],
      patientCount: 2,
      startDate: '2026-10-01',
      endDate: '2026-10-31',
      status: 'Complete',
      measureMapping: [{nhsnMeasure: 'Glycemic Control (simulated)', digitalQualityMeasure: GLYCEMIC}]
    });
  });

  it('gives every report its own id and lists the newest first', async () => {
    const client = new MockApiClient();

    await generate(client);
    await generate(client, {measures: [ACUTE_CARE]});
    await generate(client);

    const page = await client.listReports(FIRST_PAGE);
    expect(page.items.map(report => report.reportId)).toEqual([
      'SIMULATED-REPORT-0003',
      'SIMULATED-REPORT-0002',
      'SIMULATED-REPORT-0001'
    ]);
  });

  it('pages the list, and counts every report whatever the page size', async () => {
    const client = new MockApiClient();
    await generate(client);
    await generate(client);
    await generate(client);

    // What Enrollment Complete asks for: a page of one, read for its total.
    const first = await client.listReports({page: 1, pageSize: 1});
    const third = await client.listReports({page: 3, pageSize: 1});
    const beyond = await client.listReports({page: 4, pageSize: 1});

    expect(first.items.map(report => report.reportId)).toEqual(['SIMULATED-REPORT-0003']);
    expect(first.totalCount).toBe(3);
    expect(third.items.map(report => report.reportId)).toEqual(['SIMULATED-REPORT-0001']);
    expect(beyond.items).toEqual([]);
    expect(beyond.totalCount).toBe(3);
  });

  it('opens a generated report as it was requested', async () => {
    const client = new MockApiClient();
    await generate(client);
    await generate(client, {measures: [ACUTE_CARE], startDate: '2026-11-01', endDate: '2026-11-30'});

    const report = await client.getReport('SIMULATED-REPORT-0002');

    expect(report).toMatchObject({
      reportId: 'SIMULATED-REPORT-0002',
      measures: [ACUTE_CARE],
      startDate: '2026-11-01',
      endDate: '2026-11-30'
    });
  });

  it('still opens an id nothing was generated under, on an invented report', async () => {
    const report = await new MockApiClient().getReport('SOME-OTHER-REPORT');

    expect(report.reportId).toBe('SOME-OTHER-REPORT');
    expect(report.measures).toEqual([GLYCEMIC]);
  });

  it('reports patients against the measures the report was generated for', async () => {
    const client = new MockApiClient();
    await generate(client, {measures: [ACUTE_CARE, GLYCEMIC]});

    const generated = await client.getReportPatients('SIMULATED-REPORT-0001');
    const invented = await client.getReportPatients('SOME-OTHER-REPORT');

    expect(generated.length).toBeGreaterThan(0);
    generated.forEach(patient =>
      expect(patient.measureReports.map(measure => measure.reportType)).toEqual([ACUTE_CARE, GLYCEMIC])
    );
    invented.forEach(patient =>
      expect(patient.measureReports.map(measure => measure.reportType)).toEqual([GLYCEMIC])
    );
  });

  it('holds an acknowledgement against the one report it was given for', async () => {
    const client = new MockApiClient();
    await generate(client);
    await generate(client);
    expect(await client.getReportAcknowledgement('SIMULATED-REPORT-0001')).toBeNull();

    await client.acknowledgeReport('SIMULATED-REPORT-0001', ACCEPTED);

    expect(await client.getReportAcknowledgement('SIMULATED-REPORT-0001')).toBe(true);
    // A newer report has not been acknowledged just because an older one was.
    expect(await client.getReportAcknowledgement('SIMULATED-REPORT-0002')).toBeNull();
  });

  it('keeps reports and acknowledgements across a reload, beside the draft', async () => {
    const before = new MockApiClient();
    await generate(before);
    await before.acknowledgeReport('SIMULATED-REPORT-0001', ACCEPTED);

    // A reload builds a new client over the same storage.
    const after = new MockApiClient();

    expect((await after.listReports(FIRST_PAGE)).items.map(report => report.reportId)).toEqual([
      'SIMULATED-REPORT-0001'
    ]);
    expect(await after.getReportAcknowledgement('SIMULATED-REPORT-0001')).toBe(true);
    expect((await generate(after)).reportId).toBe('SIMULATED-REPORT-0002');
  });

  it('keeps each facility\'s reports to itself', async () => {
    await generate(new MockApiClient('FACILITY-A'));

    const other = await new MockApiClient('FACILITY-B').listReports(FIRST_PAGE);

    expect(other.items).toEqual([]);
  });

  it('lists nothing for a draft that only says a report was requested', async () => {
    // A draft seeded straight into storage has generated nothing. The list is its own record,
    // not a reading of the draft - every spec that seeds a draft past Generate Test Report
    // depends on that.
    const client = new MockApiClient();
    const draft = createEmptyDraft();
    await client.saveDraft({...draft, report: {...draft.report, lastRequestedReportId: 'SIMULATED-REPORT-0001'}});

    expect((await client.listReports(FIRST_PAGE)).items).toEqual([]);
  });
});
