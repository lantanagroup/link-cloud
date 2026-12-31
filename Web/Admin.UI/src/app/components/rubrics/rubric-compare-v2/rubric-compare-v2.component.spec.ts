import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { IRubricDefinition, IRubricDetail, IRubricVersionDetail } from '../../../interfaces/validation/rubric.interface';
import { RubricService } from '../../../services/gateway/validation/rubric.service';
import { compareDefinitions } from '../rubric-compare';
import { displayChanges, listTokens, RubricCompareV2Component } from './rubric-compare-v2.component';

const rubric: IRubricDetail = {
  rubricId: 'r', description: 'Rubric', versions: [
    { rubricVersionId: 2, rubricId: 'r', semver: '1.0.1', status: 'DRAFT', checksum: 'b' },
    { rubricVersionId: 1, rubricId: 'r', semver: '1.0.0', status: 'PUBLISHED', checksum: 'a' }
  ]
};
const older: IRubricDefinition = {
  id: 'r', semver: '1.0.0', description: 'Rubric', dimensions: ['CONFORMANCE'],
  scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 },
  checks: [
    { id: 'same', type: 'FHIRPATH', dimension: 'CONFORMANCE', severityOverride: 'ERROR', parameters: { expression: 'a' } },
    { id: 'gone', type: 'FHIRPATH', dimension: 'CONFORMANCE', severityOverride: 'ERROR', parameters: { expression: 'b' } },
    { id: 'heavier', type: 'FHIRPATH', dimension: 'CONFORMANCE', severityOverride: 'ERROR', weight: 1, parameters: { expression: 'c' } }
  ]
};
const newer: IRubricDefinition = {
  ...older, semver: '1.0.1', dimensions: ['CONFORMANCE', 'TERMINOLOGY'],
  scoringPolicy: { ...older.scoringPolicy, thresholds: { acceptable: 95, acceptableWithWarnings: 70 } },
  checks: [older.checks[0], { ...older.checks[2], weight: 4 }, { id: 'new', type: 'FHIRPATH', dimension: 'TERMINOLOGY', parameters: { expression: 'd' } }]
};
const detail = (definition: IRubricDefinition): IRubricVersionDetail =>
  ({ rubricVersionId: 1, rubricId: 'r', semver: definition.semver, status: 'DRAFT', checksum: 'x', definition });

describe('compare v2', () => {
  it('marks the tokens only one side of a list setting has', () => {
    expect(listTokens('Conformance, Terminology', 'Conformance')).toEqual([{ value: 'Conformance', only: false }, { value: 'Terminology', only: true }]);
    expect(listTokens('', 'Conformance')).toEqual([]);
  });

  it('relabels the changes and puts them in display order', () => {
    const changes = [{ label: 'Scoring', before: 'a', after: 'b' }, { label: 'Resource types', before: '', after: 'Patient' }, { label: 'Description', before: 'x', after: 'y' }];
    expect(displayChanges(changes, ['Description', 'Applies to', 'Scored by']).map(c => c.label)).toEqual(['Description', 'Applies to', 'Scored by']);
    expect(displayChanges([{ label: 'Expression', before: 'a', after: 'b' }, { label: 'Enabled', before: 'Yes', after: 'No' }], ['Turned on']).map(c => c.label)).toEqual(['Turned on', 'Expression']);
  });

  it('compares the numeric thresholds and the check weights, and lists the unchanged checks', () => {
    const c = compareDefinitions(older, newer);
    expect(c.settings.map(s => s.label)).toEqual(['Dimensions', 'Acceptable at or above']);
    expect(c.changed).toEqual([{ id: 'heavier', changes: [{ label: 'Weight', before: '1', after: '4' }] }]);
    expect(c.unchanged.map(check => check.id)).toEqual(['same']);
  });

  it('shows the summary pills and each part of the difference', () => {
    const rubrics = jasmine.createSpyObj<RubricService>('RubricService', ['getRubric', 'getVersion']);
    rubrics.getRubric.and.returnValue(of(rubric));
    rubrics.getVersion.and.callFake((_: string, semver: string) => of(detail(semver === '1.0.0' ? older : newer)));
    TestBed.configureTestingModule({
      imports: [RubricCompareV2Component],
      providers: [provideRouter([]), { provide: RubricService, useValue: rubrics }, {
        provide: ActivatedRoute,
        useValue: { paramMap: of(convertToParamMap({ rubricId: 'r' })), queryParamMap: of(convertToParamMap({ from: '1.0.0', to: '1.0.1' })) }
      }]
    });
    const fixture = TestBed.createComponent(RubricCompareV2Component);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const pills = Array.from(el.querySelectorAll('.pill')).map(pill => pill.textContent?.replace(/\s+/g, ' ').trim());
    expect(pills).toEqual(['2 settings changed', '1 check added', '1 check removed', '1 check changed', 'Same check order', '1 unchanged']);
    expect(el.querySelector('#cmp-settings .tok.add')?.textContent).toBe('Terminology');
    expect(el.querySelector('#cmp-removed .id')?.textContent).toBe('gone');
    expect(el.querySelector('#cmp-same table')).toBeNull();
    (el.querySelector('#cmp-same .collapse') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('#cmp-same .id')?.textContent).toBe('same');
  });
});
