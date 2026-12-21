import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { IRubricDefinition, IRubricRunResult, IRubricVersionDetail } from '../../../interfaces/validation/rubric.interface';
import { RubricService } from '../../../services/gateway/validation/rubric.service';
import { checkRows, checkStatus, RubricDryRunV2Component, scoreRows } from './rubric-dry-run-v2.component';

const definition = (type: string, extra: object = {}): IRubricDefinition => ({
  id: 'r', semver: '1.0.0', dimensions: ['COMPLETENESS', 'TERMINOLOGY'], scoringPolicy: { type, ...extra },
  checks: [
    { id: 'name', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', weight: 3 },
    { id: 'birth', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'ERROR', weight: 2 },
    { id: 'gender', type: 'VALUESET', dimension: 'TERMINOLOGY', severityOverride: 'ERROR', weight: 5 },
    { id: 'off', type: 'FHIRPATH', dimension: 'TERMINOLOGY', enabled: false }
  ]
});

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

  it('lists the checks in the order they ran, then the ones turned off', () => {
    const rows = checkRows(result, definition('piqi-dimension-scorecard'));
    expect(rows.map(row => row.id)).toEqual(['gender', 'name', 'birth', 'off']);
    expect(rows[3].ran).toBeFalse();
    expect(rows[1].findings).toBe(1);
  });

  it('works out the points of a numeric score by dimension, biggest loss first', () => {
    const def = definition('piqi-numeric-dimension-scorecard', { warningCredit: 0.5 });
    const rows = scoreRows(result, def, checkRows(result, def));
    expect(rows.map(row => [row.label, row.earned, row.weight])).toEqual([['Completeness', 1.5, 5], ['Terminology', 5, 5]]);
    expect(rows[0].formula).toBe('name (3 × 0.5) + birth (2 × 0) = 1.5 points');
  });

  it('gives a status per check under the check scorecard, and no rows under pass or fail', () => {
    const def = definition('piqi-check-scorecard', { rollup: 'worst-of' });
    expect(scoreRows(result, def, checkRows(result, def)).map(row => row.status))
      .toEqual(['UNACCEPTABLE', 'ACCEPTABLE_WITH_WARNINGS', 'ACCEPTABLE']);
    expect(scoreRows(result, definition('piqi-pass-fail'), [])).toEqual([]);
  });
});

describe('RubricDryRunV2Component', () => {
  let fixture: ComponentFixture<RubricDryRunV2Component>;
  const version = { rubricId: 'r', semver: '1.0.0', status: 'DRAFT', definition: definition('piqi-numeric-check-scorecard') } as IRubricVersionDetail;
  const rubrics = jasmine.createSpyObj<RubricService>('RubricService', ['getVersion', 'dryRun']);

  beforeEach(() => {
    rubrics.getVersion.and.returnValue(of(version));
    rubrics.dryRun.and.returnValue(of({ ...result, score: { interpretation: 'UNACCEPTABLE', value: 65 } }));
    TestBed.configureTestingModule({
      imports: [RubricDryRunV2Component],
      providers: [provideRouter([]), { provide: RubricService, useValue: rubrics },
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ rubricId: 'r', semver: '1.0.0' })) } }]
    });
    fixture = TestBed.createComponent(RubricDryRunV2Component);
    fixture.detectChanges();
  });

  it('runs the sample and shows the score, the findings and the checks', () => {
    (fixture.nativeElement.querySelector('.run-row .btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(rubrics.dryRun).toHaveBeenCalledWith('r', '1.0.0', jasmine.objectContaining({ resourceType: 'Bundle' }));
    expect(el.querySelector('.g-val')?.textContent).toContain('65.0');
    expect(el.querySelector('#rdr-findings .count')?.textContent).toContain('2');
    expect(el.textContent).toContain('All (4)');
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
