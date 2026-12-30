import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { IRubricDefinition, IRubricFinding, IRubricRunResult, IRubricSettings, IRubricVersionDetail } from '../../../interfaces/validation/rubric.interface';
import { RubricService } from '../../../services/gateway/validation/rubric.service';
import { By } from '@angular/platform-browser';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatTooltip } from '@angular/material/tooltip';
import { CheckRow, checkOutcome, checkRows, checkStatus, creditOf, dimensionRows, RubricDryRunV2Component, scoreRows } from './rubric-dry-run-v2.component';

const definition = (type: string, extra: object = {}): IRubricDefinition => ({
  id: 'r', semver: '1.0.0', dimensions: ['COMPLETENESS', 'TERMINOLOGY'], scoringPolicy: { type, ...extra },
  checks: [
    { id: 'name', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', weight: 3 },
    { id: 'birth', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'ERROR', weight: 2 },
    { id: 'gender', type: 'VALUESET', dimension: 'TERMINOLOGY', severityOverride: 'ERROR', weight: 5 },
    { id: 'off', type: 'FHIRPATH', dimension: 'TERMINOLOGY', enabled: false }
  ]
});

/** The service's numeric defaults, as its settings give them. */
const NUMERIC_SETTINGS = {
  numericScoringDefaults: { acceptable: 90, acceptableWithWarnings: 70, warningCredit: 0.5, weight: 1 }
} as IRubricSettings;

const result: IRubricRunResult = {
  rubricId: 'r', rubricVersion: '1.0.0', status: 'UNACCEPTABLE',
  findings: [
    { checkId: 'name', severity: 'WARNING', dimension: 'COMPLETENESS' },
    { checkId: 'birth', severity: 'ERROR', dimension: 'COMPLETENESS' }
  ],
  trace: { checkDurationsMs: { gender: 1, name: 2, birth: 3 } }
};

describe('dry run v2 scoring', () => {
  it('gives a check the status of the worst severity it found, unless the scorecard says it', () => {
    expect(checkStatus('birth', result.findings!)).toBe('UNACCEPTABLE');
    expect(checkStatus('name', result.findings!)).toBe('ACCEPTABLE_WITH_WARNINGS');
    expect(checkStatus('gender', result.findings!)).toBe('ACCEPTABLE');
    expect(checkStatus('gender', [], { gender: 'INCONCLUSIVE' })).toBe('INCONCLUSIVE');
  });

  it('passes a check whose worst finding is information, with full credit', () => {
    const info = [{ checkId: 'gender', severity: 'INFORMATION' } as IRubricFinding];
    expect(checkStatus('gender', info)).toBe('ACCEPTABLE_WITH_INFORMATION');
    expect(creditOf('ACCEPTABLE_WITH_INFORMATION', 0.5)).toBe(1);
    expect(creditOf('ACCEPTABLE_WITH_WARNINGS', 0.5)).toBe(0.5);
    expect(creditOf('ACCEPTABLE_WITH_WARNINGS')).withContext('no credit known: no settings to give the default').toBeNull();
    expect(checkOutcome({ ran: true, status: 'ACCEPTABLE_WITH_INFORMATION' } as CheckRow)).toBe('success');
  });

  it('lists the checks in the order they ran, then the ones turned off', () => {
    const rows = checkRows(result, definition('piqi-dimension-status'));
    expect(rows.map(row => row.id)).toEqual(['gender', 'name', 'birth', 'off']);
    expect(rows[3].ran).toBeFalse();
    expect(rows[1].findings).toBe(1);
  });

  it('works out the points of a numeric score by dimension, and a row for all five dimensions', () => {
    const def = definition('piqi-dimension-score', { warningCredit: 0.5 });
    const rows = scoreRows(result, def, checkRows(result, def));
    expect(rows.map(row => [row.label, row.earned, row.weight])).toEqual([['TERMINOLOGY', 5, 5], ['COMPLETENESS', 1.5, 5]]);
    const dims = dimensionRows(rows, checkRows(result, def));
    expect(dims.length).toBe(5);
    expect(dims.find(d => d.dimension === 'COMPLETENESS')).toEqual(jasmine.objectContaining({ checks: 2, percent: 30 }));
    expect(dims.find(d => d.dimension === 'CURRENCY')).toEqual(jasmine.objectContaining({ checks: 0, percent: undefined }));
  });

  it('takes a row\'s points from the service\'s breakdown when it gives them', () => {
    const def = definition('piqi-dimension-score', { warningCredit: 0.5 });
    const scored = { ...result, score: { breakdown: [{ dimension: 'COMPLETENESS' as const, weight: 5, status: 'UNACCEPTABLE' as const, earnedWeight: 2 }] } };
    const rows = scoreRows(scored, def, checkRows(scored, def));
    expect(rows.find(row => row.label === 'COMPLETENESS')).toEqual(jasmine.objectContaining({ earned: 2, weight: 5, counted: true }));
  });

  it('groups each check by how it came out', () => {
    expect(checkRows(result, definition('piqi-dimension-status')).map(checkOutcome)).toEqual(['success', 'warning', 'error', 'skipped']);
  });

  it('gives a status per check under the check scorecard, and no rows under pass or fail', () => {
    const def = definition('piqi-check-status', { rollup: 'worst-of' });
    expect(scoreRows(result, def, checkRows(result, def)).map(row => row.status))
      .toEqual(['ACCEPTABLE', 'ACCEPTABLE_WITH_WARNINGS', 'UNACCEPTABLE']);
    expect(scoreRows(result, definition('piqi-pass-fail'), [])).toEqual([]);
  });
});

describe('RubricDryRunV2Component', () => {
  let fixture: ComponentFixture<RubricDryRunV2Component>;
  const version = { rubricId: 'r', semver: '1.0.0', status: 'DRAFT', definition: definition('piqi-check-score') } as IRubricVersionDetail;
  const rubrics = jasmine.createSpyObj<RubricService>('RubricService', ['getVersion', 'dryRun', 'getSettings']);

  beforeEach(() => {
    rubrics.getSettings.and.returnValue(of(NUMERIC_SETTINGS));
    rubrics.getVersion.and.returnValue(of(version));
    rubrics.dryRun.and.returnValue(of({ ...result, score: { interpretation: 'UNACCEPTABLE', totalWeight: 20, totalEarnedWeight: 13, valueInPercentage: 65 } }));
    TestBed.configureTestingModule({
      imports: [RubricDryRunV2Component],
      providers: [provideRouter([]), { provide: RubricService, useValue: rubrics },
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ rubricId: 'r', semver: '1.0.0' })) } }]
    });
    fixture = TestBed.createComponent(RubricDryRunV2Component);
    fixture.detectChanges();
  });

  it('runs the sample and shows the score and one table of the checks, opening on the errors', () => {
    (fixture.nativeElement.querySelector('.run-row .btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(rubrics.dryRun).toHaveBeenCalledWith('r', '1.0.0', jasmine.objectContaining({ resourceType: 'Bundle' }));
    expect(el.querySelector('.g-val')?.textContent).toContain('65.00');
    expect(el.querySelector('.formula')?.textContent).withContext('the service\'s totals').toContain('13 ÷ 20 × 100 = 65.00');
    expect(el.querySelector('#rdr-findings .count')?.textContent).toContain('2');
    expect(el.querySelector('.tabs .on')?.textContent).toContain('Errors (1)');
    expect(el.textContent).toContain('All (4)');
    // numeric scoring: a Score column, its working out on hover
    const score = fixture.debugElement.query(By.css('.score'));
    expect(score.nativeElement.textContent.trim()).toBe('0%');
    expect(score.injector.get(MatTooltip).message).toBe('Unacceptable earns 0 credit. Weight 2 × 0 = 0 of 2 points.');
  });

  it('opens what a check found in a popup', () => {
    (fixture.nativeElement.querySelector('.run-row .btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('.fn') as HTMLButtonElement).click();
    fixture.detectChanges();
    const popup = document.querySelector('.popup');
    expect(popup?.querySelector('h2')?.textContent).toContain('birth');
    expect(popup?.querySelectorAll('tbody tr').length).toBe(1);
    TestBed.inject(MatDialog).closeAll();
  });

  it('says what is wrong with a sample that is not JSON, without running it', () => {
    const box = fixture.nativeElement.querySelector('textarea') as HTMLTextAreaElement;
    box.value = 'not json';
    box.dispatchEvent(new Event('input'));
    (fixture.nativeElement.querySelector('.run-row .btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(rubrics.dryRun).not.toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('.err').textContent).toContain('not valid JSON');
  });

  afterEach(() => rubrics.dryRun.calls.reset());
});

describe('RubricDryRunV2Component testing checks of the editor', () => {
  it('tests only the checks it was given, with the draft policy, and closes', () => {
    const rubrics = jasmine.createSpyObj<RubricService>('RubricService', ['getVersion', 'dryRun', 'testChecks', 'getSettings']);
    rubrics.getSettings.and.returnValue(of(NUMERIC_SETTINGS));
    rubrics.testChecks.and.returnValue(of({ ...result, score: { interpretation: 'UNACCEPTABLE', valueInPercentage: 0 } }));
    const draft = definition('piqi-check-score');
    const close = jasmine.createSpy('close');
    TestBed.configureTestingModule({
      imports: [RubricDryRunV2Component],
      providers: [provideRouter([]), { provide: RubricService, useValue: rubrics },
        { provide: MAT_DIALOG_DATA, useValue: { definition: { ...draft, checks: [draft.checks[2]] } } },
        { provide: MatDialogRef, useValue: { close } }]
    });
    const fixture = TestBed.createComponent(RubricDryRunV2Component);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent).toContain('Test 1 check');
    expect(rubrics.getVersion).not.toHaveBeenCalled();

    (el.querySelector('.run-row .btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(rubrics.testChecks).toHaveBeenCalledWith([draft.checks[2]], draft.scoringPolicy, jasmine.stringContaining('Bundle'));
    expect(rubrics.dryRun).not.toHaveBeenCalled();
    expect(el.querySelectorAll('#rdr-findings tbody tr').length).toBe(1);

    (el.querySelector('.head .btn') as HTMLButtonElement).click();
    expect(close).toHaveBeenCalled();
  });
});
