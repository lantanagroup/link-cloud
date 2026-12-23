import {
  IPagedRetentionRuns,
  IRetentionRun,
  IRetentionRunDetail,
  IRetentionRunService,
  IRetentionRunStarted,
  IRetentionSettings
} from '../../src/app/interfaces/report/retention-run.interface';

/** A run where every service completed. */
export const completedRun: IRetentionRun = {
  runId: '11111111-1111-4111-8111-111111111111',
  initiatedBy: 'Scheduled',
  initiatedByUserName: 'SystemUser',
  window: 'P3M',
  cutoffDateTime: '2026-09-18T07:00:00+00:00',
  status: 'Completed',
  isActive: false,
  startedDateTime: '2026-12-18T07:00:00+00:00',
  completedDateTime: '2026-12-18T07:04:00+00:00',
  reportCount: 3
};

/** A run that is over, where one service failed. */
export const partialRun: IRetentionRun = {
  ...completedRun,
  runId: '22222222-2222-4222-8222-222222222222',
  initiatedBy: 'Manual',
  initiatedByUserName: 'Test Admin',
  window: 'P90D',
  status: 'Partial',
  startedDateTime: '2026-12-17T15:00:00+00:00',
  completedDateTime: null
};

/** A run with a failure, where other services still work. */
export const activePartialRun: IRetentionRun = {
  ...partialRun,
  runId: '33333333-3333-4333-8333-333333333333',
  isActive: true
};

export const inProgressRun: IRetentionRun = {
  ...completedRun,
  runId: '44444444-4444-4444-8444-444444444444',
  status: 'InProgress',
  isActive: true,
  completedDateTime: null
};

/** A run that asked no service, because the list of expected services was not valid. */
export const failedRun: IRetentionRun = {
  ...completedRun,
  runId: '55555555-5555-4555-8555-555555555555',
  status: 'Failed',
  completedDateTime: null
};

/** A cleanup of one chosen report, the only kind of run without a window. */
export const singleReportRun: IRetentionRun = {
  ...completedRun,
  runId: '99999999-9999-4999-8999-999999999999',
  initiatedBy: 'SingleReport',
  initiatedByUserName: 'Test Admin',
  window: null,
  reportCount: 1
};

export const retentionRuns: IRetentionRun[] =
  [inProgressRun, completedRun, activePartialRun, partialRun, failedRun, singleReportRun];

export function pagedRetentionRuns(records = retentionRuns, totalCount = records.length): IPagedRetentionRuns {
  return {
    records,
    metadata: { pageSize: 10, pageNumber: 1, totalCount, totalPages: Math.ceil(totalCount / 10) }
  };
}

export function retentionService(overrides: Partial<IRetentionRunService> = {}): IRetentionRunService {
  return {
    serviceName: 'Report',
    scope: 'Report',
    status: 'Completed',
    isActive: false,
    pendingCount: 0,
    completedCount: 3,
    failedCount: 0,
    recordsAffected: 1200,
    completedDateTime: '2026-12-17T15:01:00+00:00',
    failures: [],
    ...overrides
  };
}

export const FAILED_FACILITY = 'TestFacility01';
export const FAILED_REPORT = '66666666-6666-4666-8666-666666666666';

/** The detail of `partialRun`: one cleanup, where Validation failed one report. */
export const partialRunDetail: IRetentionRunDetail = {
  ...partialRun,
  cleanups: [{
    retentionCleanupId: '77777777-7777-4777-8777-777777777777',
    status: 'Partial',
    isActive: false,
    failureReason: null,
    initiatedDateTime: partialRun.startedDateTime,
    completedDateTime: null,
    reportCount: 3,
    services: [
      retentionService(),
      retentionService({
        serviceName: 'Validation',
        status: 'Partial',
        completedCount: 2,
        failedCount: 1,
        recordsAffected: 40,
        failures: [{
          reportScheduleId: FAILED_REPORT,
          facilityId: FAILED_FACILITY,
          errorMessage: 'The validation results could not be deleted.'
        }]
      })
    ]
  }]
};

/**
 * The detail of `activePartialRun`: the first cleanup is over and failed. In the second one, MeasureEval failed
 * one report and still works on the other.
 */
export const severalCleanupsDetail: IRetentionRunDetail = {
  ...activePartialRun,
  cleanups: [
    {
      ...partialRunDetail.cleanups[0],
      status: 'Failed',
      reportCount: 1,
      services: [retentionService({
        serviceName: 'Audit',
        scope: 'Cutoff',
        status: 'Failed',
        completedCount: 0,
        failedCount: 1,
        recordsAffected: 0,
        failures: [{ reportScheduleId: null, facilityId: null, errorMessage: null }]
      })]
    },
    {
      ...partialRunDetail.cleanups[0],
      retentionCleanupId: '88888888-8888-4888-8888-888888888888',
      status: 'Partial',
      isActive: true,
      reportCount: 2,
      services: [
        retentionService({ completedCount: 2 }),
        retentionService({
          serviceName: 'MeasureEval',
          status: 'Failed',
          isActive: true,
          pendingCount: 1,
          completedCount: 0,
          failedCount: 1,
          recordsAffected: 0,
          completedDateTime: null,
          failures: [{
            reportScheduleId: FAILED_REPORT,
            facilityId: FAILED_FACILITY,
            errorMessage: 'The evaluation results could not be deleted.'
          }]
        })
      ]
    }
  ]
};

/** The detail of `failedRun`. */
export const failedRunDetail: IRetentionRunDetail = {
  ...failedRun,
  cleanups: [{
    ...partialRunDetail.cleanups[0],
    status: 'Failed',
    failureReason: 'Retention:Participants:0 has no Scope.',
    services: []
  }]
};

/** A run that waited for a service that has since left the configuration, so it never finishes. */
export const abandonedRunDetail: IRetentionRunDetail = {
  ...inProgressRun,
  runId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
  isActive: false,
  cleanups: [{
    ...partialRunDetail.cleanups[0],
    status: 'InProgress',
    services: [
      retentionService({
        serviceName: 'DataAcquisition',
        status: 'InProgress',
        pendingCount: 3,
        completedCount: 0,
        recordsAffected: 0,
        completedDateTime: null
      }),
      retentionService()
    ]
  }]
};

export const retentionSettings: IRetentionSettings = { window: 'P3M', maxMonths: 36, maxDays: 1095 };

export const startedRun: IRetentionRunStarted = {
  runId: '77777777-7777-4777-8777-777777777777',
  window: 'P3M',
  cutoffDateTime: '2026-09-18T07:00:00+00:00',
  cleanupCount: 1,
  reportCount: 4,
  skippedReportCount: 0
};

/** The answer when no report was old enough. Nothing is recorded, so there is no run. */
export const nothingEligible: IRetentionRunStarted = {
  ...startedRun,
  runId: null,
  cleanupCount: 0,
  reportCount: 0
};
