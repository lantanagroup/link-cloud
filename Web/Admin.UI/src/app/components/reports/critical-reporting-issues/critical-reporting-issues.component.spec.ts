import { CriticalReportingIssuesComponent } from './critical-reporting-issues.component';

// LEGLINK-1236: the indicator shows while a report has failed patients and clears once it has none.
describe('CriticalReportingIssuesComponent', () => {
  function withCount(failedPatientCount: number | null | undefined): CriticalReportingIssuesComponent {
    const component = new CriticalReportingIssuesComponent();
    component.failedPatientCount = failedPatientCount;
    return component;
  }

  // Null and absent mean "not counted": the single-report call, or a Report service or BFF that
  // predates the count. Neither may read as a problem.
  [undefined, null, 0].forEach(count => {
    it(`shows nothing when the failed patient count is ${JSON.stringify(count)}`, () => {
      expect(withCount(count).hasIssues).toBeFalse();
    });
  });

  it('shows for a single failed patient, in the singular', () => {
    const component = withCount(1);

    expect(component.hasIssues).toBeTrue();
    expect(component.label).toBe('1 failed patient');
  });

  it('says how many patients failed and what activating it does', () => {
    const component = withCount(3);

    expect(component.hasIssues).toBeTrue();
    expect(component.label).toBe('3 failed patients');
    expect(component.description).toBe('Critical reporting issues: 3 failed patients. View the errors.');
  });

  it('says what it does where it does something else', () => {
    const component = withCount(2);
    component.actionHint = 'Show them in the patient list.';

    expect(component.description).toBe('Critical reporting issues: 2 failed patients. Show them in the patient list.');
  });
});
