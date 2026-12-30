import {
  NO_PATIENT_REPORTING_STATUS_LABEL,
  PATIENT_REPORTING_STATUS_CHART_COLORS,
  PATIENT_REPORTING_STATUS_OPTIONS,
  PatientReportingStatus,
  isFailedPatientReportingStatus,
  patientReportingStatusBadgeClass,
  patientReportingStatusFromLabel,
  patientReportingStatusLabel,
  toPatientReportingStatus
} from './patient-reporting-status';

// LEGLINK-1236: one Reporting Status per patient, colour-coded green for success, yellow while in
// progress and red for a failure.
describe('patient reporting status display', () => {
  // Spelled out so a status added to the enum cannot ship with a label or a colour nobody chose.
  const expected: Array<[PatientReportingStatus, string, string]> = [
    [PatientReportingStatus.PatientIdentified, 'Patient Identified', 'in-progress'],
    [PatientReportingStatus.InitialAcquisition, 'Initial Acquisition', 'in-progress'],
    [PatientReportingStatus.InitialNormalization, 'Initial Normalization', 'in-progress'],
    [PatientReportingStatus.InitialEvaluation, 'Initial Evaluation', 'in-progress'],
    [PatientReportingStatus.SupplementalAcquisition, 'Supplemental Acquisition', 'in-progress'],
    [PatientReportingStatus.SupplementalNormalization, 'Supplemental Normalization', 'in-progress'],
    [PatientReportingStatus.SupplementalEvaluation, 'Supplemental Evaluation', 'in-progress'],
    [PatientReportingStatus.Validation, 'Validation', 'in-progress'],
    [PatientReportingStatus.Submission, 'Submission', 'in-progress'],
    [PatientReportingStatus.Submitted, 'Submitted', 'success'],
    [PatientReportingStatus.Failed, 'Failed', 'failure'],
    [PatientReportingStatus.NotReportable, 'Not Reportable', 'neutral'],
    [PatientReportingStatus.NotSubmitted, 'Not Submitted', 'neutral']
  ];

  expected.forEach(([status, label, tone]) => {
    it(`shows ${status} as "${label}" with the ${tone} badge`, () => {
      expect(patientReportingStatusLabel(status)).toBe(label);
      expect(patientReportingStatusBadgeClass(status))
        .toBe(`patient-reporting-status patient-reporting-status-${tone}`);
    });
  });

  it('covers every status the Report service can send', () => {
    expect(expected.map(([status]) => status)).toEqual(Object.values(PatientReportingStatus));
  });

  it('offers every status as a filter option, in lifecycle order', () => {
    expect(PATIENT_REPORTING_STATUS_OPTIONS).toEqual(Object.values(PatientReportingStatus));
  });

  [null, undefined, ''].forEach(missing => {
    it(`says so when a patient has no status (${JSON.stringify(missing)})`, () => {
      expect(patientReportingStatusLabel(missing)).toBe(NO_PATIENT_REPORTING_STATUS_LABEL);
      expect(patientReportingStatusBadgeClass(missing))
        .toBe('patient-reporting-status patient-reporting-status-neutral');
    });
  });

  it('shows a status this build does not know as it was sent, without a success or failure colour', () => {
    expect(patientReportingStatusLabel('Quarantined')).toBe('Quarantined');
    expect(patientReportingStatusBadgeClass('Quarantined'))
      .toBe('patient-reporting-status patient-reporting-status-neutral');
  });

  it('treats only Failed as a failure', () => {
    const failed = Object.values(PatientReportingStatus).filter(isFailedPatientReportingStatus);

    expect(failed).toEqual([PatientReportingStatus.Failed]);
    expect(isFailedPatientReportingStatus(null)).toBeFalse();
    expect(isFailedPatientReportingStatus(undefined)).toBeFalse();
  });

  describe('chart', () => {
    // The chart is keyed by label, so a relabelled status would silently lose its colour.
    it('has a colour for every label it can be given', () => {
      expected.forEach(([, label]) => {
        expect(PATIENT_REPORTING_STATUS_CHART_COLORS[label])
          .withContext(`no colour registered for "${label}"`)
          .toBeDefined();
      });
    });

    it('gives every status its own colour, so two slices never look the same', () => {
      const colours = Object.values(PATIENT_REPORTING_STATUS_CHART_COLORS);

      expect(new Set(colours).size).toBe(colours.length);
    });

    it('finds the status a slice stands for by its label', () => {
      expected.forEach(([status, label]) => expect(patientReportingStatusFromLabel(label)).toBe(status));
      expect(patientReportingStatusFromLabel('Not a status')).toBeNull();
    });
  });

  it('reads a status from an address only when it names one', () => {
    expect(toPatientReportingStatus('Failed')).toBe(PatientReportingStatus.Failed);
    expect(toPatientReportingStatus('failed')).toBeNull();
    expect(toPatientReportingStatus('Nonsense')).toBeNull();
    expect(toPatientReportingStatus(null)).toBeNull();
    // Names every object inherits are not statuses.
    expect(toPatientReportingStatus('constructor')).toBeNull();
    expect(toPatientReportingStatus('toString')).toBeNull();
    expect(toPatientReportingStatus('__proto__')).toBeNull();
  });
});
