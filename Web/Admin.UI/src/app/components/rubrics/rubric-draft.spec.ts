import { IRubricCheck, IRubricDefinition, IRubricSettings } from '../../interfaces/validation/rubric.interface';
import {
  bumpVersion,
  checkKind,
  cleanDefinition,
  cloneDefinition,
  compareVersions,
  customChecksSupported,
  findIssues,
  issuesFor,
  issuesForCheck,
  newCheck,
  newDefinition,
  nextVersion,
  normalizeDefinition,
  placeServerError,
  readOnlyReason,
  requiredDimension,
  rollupRequired,
  sameDefinition,
  semverProblem
} from './rubric-draft';

function check(overrides: Partial<IRubricCheck> = {}): IRubricCheck {
  return {
    id: 'ck-1', type: 'FHIRPATH', dimension: 'CONFORMANCE', severityOverride: 'ERROR', enabled: true,
    parameters: { expression: 'Patient.name.exists()' }, ...overrides
  };
}

function definition(overrides: Partial<IRubricDefinition> = {}): IRubricDefinition {
  return {
    id: 'piqi.core', semver: '1.0.0', description: 'PIQI Core', owner: 'lcg',
    dimensions: ['CONFORMANCE', 'TERMINOLOGY'],
    scoringPolicy: { type: 'piqi-dimension-status', rollup: 'worst-of' },
    checks: [check()], ...overrides
  };
}

const fields = (d: IRubricDefinition, settings?: IRubricSettings | null) =>
  findIssues(d, settings).map(issue => `${issue.checkIndex ?? ''}|${issue.field}`);

describe('rubric draft', () => {
  describe('custom checks', () => {
    const pluginsLoaded = { checkTypes: [{ type: 'CUSTOM', supported: true, parameters: ['customCheckId', 'className', 'path', 'min', 'max', 'code', 'failureMessage'] }] } as never;
    const custom = (parameters: Record<string, unknown>) => check({ id: 'range', type: 'CUSTOM', dimension: 'CONFORMANCE', parameters });
    const messages = (parameters: Record<string, unknown>) =>
      findIssues(definition({ checks: [custom(parameters)] }), pluginsLoaded, { customChecks: true }).map(issue => `${issue.field}|${issue.message}`);

    it('can be edited only by a form that asks to, while the service lists CUSTOM as supported', () => {
      expect(customChecksSupported(null)).toBeFalse();
      expect(customChecksSupported({ checkTypes: [{ type: 'CUSTOM', supported: false }] } as never)).toBeFalse();
      expect(customChecksSupported(pluginsLoaded)).toBeTrue();
      expect(readOnlyReason(custom({}))).toBe('Custom checks cannot be edited here.');
      expect(readOnlyReason(custom({}), true)).toBeNull();
    });

    it('are left to the service when the form does not edit them, as V1 does', () => {
      expect(findIssues(definition({ checks: [custom({})] }), pluginsLoaded)).toEqual([]);
    });

    it('need a plug-in id, numbers for the range, and the range the right way round', () => {
      expect(messages({ customCheckId: '' })).toEqual(['parameters.customCheckId|Plug-in id is required']);
      expect(messages({ customCheckId: 'numeric-range', path: 'Observation.value', min: 10, max: 5 }))
        .toEqual(['parameters.max|Maximum can\'t be less than minimum']);
      expect(messages({ customCheckId: 'numeric-range', min: Number.NaN })).toEqual(['parameters.min|Must be a number']);
      expect(messages({ customCheckId: 'future-date', path: 'Patient.birthDate' })).toEqual([]);
    });

    it('are saved with every setting the plug-in reads, trimmed, and without the ones left empty', () => {
      const saved = cleanDefinition(definition({ checks: [custom({ customCheckId: ' numeric-range ', path: '', min: 0, max: undefined, unit: 'mmHg' })] }));
      expect(saved.checks[0].parameters).toEqual({ customCheckId: 'numeric-range', min: 0, unit: 'mmHg' });
    });
  });

  describe('checkKind and readOnlyReason', () => {
    it('tells the kinds of check apart', () => {
      expect(checkKind(check())).toBe('expression');
      expect(checkKind(check({ type: 'COMPLETENESS' }))).toBe('expression');
      expect(checkKind(check({ type: 'VALUESET', parameters: { path: 'p', valueSet: 'v' } }))).toBe('valueset');
      expect(checkKind(check({ type: 'VALUESET', parameters: { checks: [] } }))).toBe('combined');
      expect(checkKind(check({ type: 'FHIR_CONFORMANCE' }))).toBe('conformance');
      expect(checkKind(check({ type: 'TERMINOLOGY' }))).toBe('terminology');
      expect(checkKind(check({ type: 'CUSTOM' }))).toBe('custom');
    });

    it('lets the form edit ordinary checks and a combined check one level deep', () => {
      expect(readOnlyReason(check())).toBeNull();
      expect(readOnlyReason(check({
        type: 'VALUESET', parameters: { checks: [{ id: 'a', type: 'FHIRPATH', parameters: { expression: 'true' } }] }
      }))).toBeNull();
    });

    it('does not let the form edit a custom check, or a combined check that nests another or holds a custom one', () => {
      expect(readOnlyReason(check({ type: 'CUSTOM' }))).toContain('Custom checks');
      expect(readOnlyReason(check({
        type: 'VALUESET', parameters: { checks: [{ id: 'a', type: 'VALUESET', parameters: { checks: [] } }] }
      }))).toContain('nested this deep');
      expect(readOnlyReason(check({
        type: 'VALUESET', parameters: { checks: [{ id: 'a', type: 'CUSTOM', parameters: {} }] }
      }))).toContain('custom check');
    });
  });

  describe('requiredDimension and newCheck', () => {
    it('pins the self-named types and leaves FHIRPath free', () => {
      expect(requiredDimension('VALUESET')).toBe('TERMINOLOGY');
      expect(requiredDimension('COMPLETENESS')).toBe('COMPLETENESS');
      expect(requiredDimension('FHIRPATH')).toBeNull();
    });

    it('uses the service\'s answer when it has one', () => {
      const settings = { checkTypes: [{ type: 'FHIRPATH', dimension: 'CURRENCY', parameters: [], supported: true }] } as unknown as IRubricSettings;
      expect(requiredDimension('FHIRPATH', settings)).toBe('CURRENCY');
      expect(requiredDimension('VALUESET', settings)).toBe('TERMINOLOGY'); // not described: the built-in rule
    });

    it('starts a check with the dimension its type needs, or the rubric\'s first when the type is free', () => {
      const draft = definition({ dimensions: ['TERMINOLOGY', 'CONFORMANCE'] });
      expect(newCheck('COMPLETENESS', draft).dimension).toBe('COMPLETENESS');
      expect(newCheck('FHIRPATH', draft).dimension).toBe('TERMINOLOGY');
      expect(newCheck('FHIRPATH', draft)).toEqual(jasmine.objectContaining({ id: '', severityOverride: 'ERROR', enabled: true }));
    });
  });

  describe('cleanDefinition', () => {
    it('trims text and leaves out what is empty', () => {
      const cleaned = cleanDefinition(definition({
        id: ' piqi.core ', semver: ' 1.0.0 ', description: '  ', owner: '',
        applicableContext: { fhirResources: [], workflowTags: [' ', ''] }
      }));

      expect(cleaned.id).toBe('piqi.core');
      expect(cleaned.semver).toBe('1.0.0');
      expect('description' in cleaned).toBeFalse();
      expect('owner' in cleaned).toBeFalse();
      // the service refuses an empty list where it accepts none at all
      expect('applicableContext' in cleaned).toBeFalse();
    });

    it('keeps the lists that have something in them, trimmed', () => {
      const cleaned = cleanDefinition(definition({ applicableContext: { fhirResources: [' Patient '], workflowTags: [] } }));

      expect(cleaned.applicableContext).toEqual({ fhirResources: ['Patient'] });
    });

    it('drops the roll-up for a policy that has none, and keeps it for one that needs it', () => {
      expect(cleanDefinition(definition({ scoringPolicy: { type: 'piqi-pass-fail', rollup: 'worst-of' } })).scoringPolicy)
        .toEqual({ type: 'piqi-pass-fail' });
      expect(cleanDefinition(definition()).scoringPolicy).toEqual({ type: 'piqi-dimension-status', rollup: 'worst-of' });
    });

    it('numbers the checks by their place in the list, whatever they were numbered before', () => {
      const cleaned = cleanDefinition(definition({
        checks: [check({ id: 'b', ordinal: 9 }), check({ id: 'a' }), check({ id: 'c', ordinal: 1 })]
      }));

      expect(cleaned.checks.map(c => [c.id, c.ordinal])).toEqual([['b', 1], ['a', 2], ['c', 3]]);
    });

    it('sends each check only the settings its kind uses, without the empty ones', () => {
      const cleaned = cleanDefinition(definition({
        checks: [
          check({ id: 'e', parameters: { expression: ' Patient.name.exists() ', failureMessage: '', code: ' ', path: 'left over' } }),
          check({ id: 'v', type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: { path: 'Patient.gender', valueSet: 'http://vs', system: '', expression: 'left over' } }),
          check({ id: 'p', type: 'FHIR_CONFORMANCE', parameters: { profiles: [' http://a ', ''] } }),
          check({ id: 'n', type: 'FHIR_CONFORMANCE', parameters: { profiles: [] } }),
          check({ id: 't', type: 'TERMINOLOGY', dimension: 'TERMINOLOGY', parameters: { validateCodings: false, valueSetWhitelistRegex: '' } })
        ]
      }));

      expect(cleaned.checks.map(c => c.parameters)).toEqual([
        { expression: 'Patient.name.exists()' },
        { path: 'Patient.gender', valueSet: 'http://vs' },
        { profiles: ['http://a'] },
        {},
        { validateCodings: false }
      ]);
    });

    it('keeps the failure message and code of a single value-set check, which the service accepts', () => {
      const valueSetCheck = check({
        id: 'v', type: 'VALUESET', dimension: 'TERMINOLOGY',
        parameters: { path: 'Patient.gender', valueSet: 'http://vs', failureMessage: ' Not a gender ', code: 'GENDER' }
      });

      const cleaned = cleanDefinition(definition({ checks: [valueSetCheck] }));

      expect(cleaned.checks[0].parameters).toEqual(
        { path: 'Patient.gender', valueSet: 'http://vs', failureMessage: 'Not a gender', code: 'GENDER' });
      // so opening and saving it changes nothing
      expect(sameDefinition(definition({ checks: [valueSetCheck] }), cleaned)).toBeTrue();
    });

    it('defaults a check to enabled and a combined check to "any", and cleans its children', () => {
      const cleaned = cleanDefinition(definition({
        checks: [check({
          id: 'combo', type: 'VALUESET', dimension: 'TERMINOLOGY', enabled: undefined,
          parameters: { checks: [{ id: ' a ', type: 'FHIRPATH', parameters: { expression: ' true ', code: '' } }] }
        })]
      }));

      expect(cleaned.checks[0].enabled).toBeTrue();
      expect(cleaned.checks[0].parameters).toEqual({
        matchMode: 'ANY', checks: [{ id: 'a', type: 'FHIRPATH', parameters: { expression: 'true' } }]
      });
    });

    it('sends a check the form cannot edit exactly as it came', () => {
      const custom = check({ id: 'x', type: 'CUSTOM', parameters: { customCheckId: 'plugin', somethingElse: [1, 2] } });
      const deep = check({
        id: 'deep', type: 'VALUESET', dimension: 'TERMINOLOGY',
        parameters: { matchMode: 'ALL', checks: [{ id: 'inner', type: 'VALUESET', parameters: { checks: [{ id: 'leaf', type: 'FHIRPATH', parameters: { expression: 'true' } }] } }] }
      });

      const cleaned = cleanDefinition(definition({ checks: [custom, deep] }));

      expect(cleaned.checks[0].parameters).toEqual(custom.parameters);
      expect(cleaned.checks[1].parameters).toEqual(deep.parameters);
    });

    it('does not change the definition it was given', () => {
      const original = definition({ description: '  spaced  ' });
      const snapshot = cloneDefinition(original);

      cleanDefinition(original);

      expect(original).toEqual(snapshot);
    });
  });

  describe('normalizeDefinition', () => {
    it('gives what a partial definition leaves out an empty value, so the form can work on it', () => {
      const partial = { id: 'piqi.core', semver: '1.2.0' } as unknown as IRubricDefinition;

      const normalized = normalizeDefinition(partial);

      expect(normalized).toEqual({
        id: 'piqi.core', semver: '1.2.0', description: '', owner: '', dimensions: [], scoringPolicy: { type: '' }, checks: []
      });
      expect(() => findIssues(normalized)).not.toThrow();
      expect(() => cleanDefinition(normalized)).not.toThrow();
      expect(findIssues(normalized).map(found => found.field)).toEqual(['dimensions', 'scoringPolicy.type', 'checks']);
    });

    it('reads null the same as missing, down to the checks and what they combine', () => {
      const nulls = {
        id: null, semver: null, description: null, owner: null, dimensions: null, scoringPolicy: null, applicableContext: null,
        checks: [
          null,
          { id: null, type: 'FHIR_CONFORMANCE', dimension: null, severityOverride: null, enabled: null, parameters: { profiles: null } },
          { id: 'combo', type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: { checks: [{ id: null, type: 'VALUESET', parameters: null }] } }
        ]
      } as unknown as IRubricDefinition;

      const normalized = normalizeDefinition(nulls);

      expect(normalized.id).toBe('');
      expect(normalized.applicableContext).toBeUndefined();
      expect(normalized.checks.length).toBe(2);
      expect(normalized.checks[0]).toEqual({ id: '', type: 'FHIR_CONFORMANCE', parameters: {} });
      expect(normalized.checks[1].parameters?.checks).toEqual([{ id: '', type: 'VALUESET' }]);
      expect(() => findIssues(normalized)).not.toThrow();
      expect(() => cleanDefinition(normalized)).not.toThrow();
    });

    it('puts the checks in the order they run: those without an ordinal first, then by ordinal', () => {
      const scrambled = definition({
        checks: [check({ id: 'b', ordinal: 2 }), check({ id: 'none' }), check({ id: 'a', ordinal: 1 })]
      });

      expect(normalizeDefinition(scrambled).checks.map(found => found.id)).toEqual(['none', 'a', 'b']);
      // and saving numbers them in that order, so the run order does not change
      expect(cleanDefinition(normalizeDefinition(scrambled)).checks.map(found => [found.id, found.ordinal]))
        .toEqual([['none', 1], ['a', 2], ['b', 3]]);
    });

    it('leaves a whole definition as it was, without sharing anything with it', () => {
      const whole = definition({ applicableContext: { fhirResources: ['Patient'], workflowTags: ['ach'] } });

      const normalized = normalizeDefinition(whole);

      expect(normalized).toEqual(whole);
      normalized.checks[0].id = 'changed';
      expect(whole.checks[0].id).toBe('ck-1');
    });
  });

  describe('sameDefinition', () => {
    it('ignores differences that would not be saved', () => {
      expect(sameDefinition(definition(), definition({ description: ' PIQI Core ', applicableContext: { fhirResources: [] } }))).toBeTrue();
    });

    it('sees a changed setting, and a changed order of checks', () => {
      expect(sameDefinition(definition(), definition({ owner: 'other' }))).toBeFalse();
      const two = [check({ id: 'a' }), check({ id: 'b' })];
      expect(sameDefinition(definition({ checks: two }), definition({ checks: [two[1], two[0]] }))).toBeFalse();
    });
  });

  describe('version numbers', () => {
    it('compares by number, not by text', () => {
      expect(compareVersions('1.10.0', '1.9.0')).toBeGreaterThan(0);
      expect(compareVersions('2.0.0', '10.0.0')).toBeLessThan(0);
      expect(compareVersions('1.2.3', '1.2.3')).toBe(0);
    });

    it('steps a part and zeroes the parts below it', () => {
      expect(bumpVersion('1.2.3', 'patch')).toBe('1.2.4');
      expect(bumpVersion('1.2.3', 'minor')).toBe('1.3.0');
      expect(bumpVersion('1.2.3', 'major')).toBe('2.0.0');
    });

    it('offers a step above the newest version, whatever order they are in', () => {
      expect(nextVersion(['1.2.0', '1.10.0', '1.9.4'])).toBe('1.10.1');
      expect(nextVersion(['1.2.0', '1.10.0'], 'minor')).toBe('1.11.0');
      expect(nextVersion(['1.2.0', '1.10.0'], 'major')).toBe('2.0.0');
    });

    it('starts at 1.0.0 when there is nothing to step from', () => {
      expect(nextVersion([])).toBe('1.0.0');
      expect(nextVersion(['not-a-version'])).toBe('1.0.0');
    });
  });

  describe('semverProblem', () => {
    it('accepts three plain numbers, zero included', () => {
      for (const ok of ['1.0.0', '0.1.0', '10.20.30', '1.0.10', ' 2.0.0 ']) {
        expect(semverProblem(ok)).withContext(ok).toBeNull();
      }
    });

    it('says what to change, the same words in the editor and the New version popup', () => {
      expect(semverProblem('')).toBe('Version is required');
      expect(semverProblem('v1.0.0')).toBe('Use three numbers with dots, like 1.0.0');
      expect(semverProblem('1.0')).toBe('Use three numbers with dots, like 1.0.0');
      expect(semverProblem('0.0.0')).toBe('0.0.0 is reserved');
    });

    it('refuses leading zeros and shows the number the user meant', () => {
      expect(semverProblem('01.0.0')).toBe('Remove the leading zeros: 1.0.0');
      expect(semverProblem('1.01.01')).toBe('Remove the leading zeros: 1.1.1');
      expect(semverProblem('1.0.007')).toBe('Remove the leading zeros: 1.0.7');
      expect(semverProblem('00.0.0')).withContext('cleaned, it is still 0.0.0').toBe('Remove the leading zeros: 0.0.0');
    });

    it('takes the length limit from the settings', () => {
      const long = `1.0.${'1'.repeat(30)}`;
      expect(semverProblem(long, { semverMaxLength: 32 } as IRubricSettings)).toBe('Use three numbers with dots, like 1.0.0');
      expect(semverProblem(long)).withContext('without settings the service judges the length').toBeNull();
    });
  });

  describe('findIssues', () => {
    it('finds nothing wrong with a complete definition', () => {
      expect(findIssues(definition())).toEqual([]);
    });

    it('finds the problems with a blank new rubric', () => {
      expect(fields(newDefinition())).toEqual(['|id', '|checks']);
    });

    it('checks the id', () => {
      const limits = { idMinLength: 3, idMaxLength: 128 } as IRubricSettings;
      expect(fields(definition({ id: 'ab' }), limits)).toEqual(['|id']);
      expect(fields(definition({ id: 'Has Spaces' }))).toEqual(['|id']);
      expect(fields(definition({ id: 'trailing.' }))).toEqual(['|id']);
      expect(fields(definition({ id: 'a'.repeat(129) }), limits)).toEqual(['|id']);
      expect(fields(definition({ id: 'bundle-all-dimensions-v1' }))).toEqual([]);
    });

    it('checks the version', () => {
      expect(fields(definition({ semver: '' }))).toEqual(['|semver']);
      expect(fields(definition({ semver: '1.0' }))).toEqual(['|semver']);
      expect(fields(definition({ semver: '1.0.0-beta' }))).toEqual(['|semver']);
      expect(fields(definition({ semver: '0.0.0' }))).toEqual(['|semver']);
      expect(fields(definition({ semver: '0.0.1' }))).toEqual([]);
      expect(fields(definition({ semver: '01.0.0' }))).withContext('the service would strip the zero').toEqual(['|semver']);
    });

    it('checks the lengths of the description and the owner against the service\'s limits', () => {
      const limits = { descriptionMaxLength: 600, ownerMaxLength: 128 } as IRubricSettings;
      const long = definition({ description: 't'.repeat(601), owner: 'o'.repeat(129) });
      expect(fields(long, limits)).toEqual(['|description', '|owner']);
      expect(fields(definition({ description: 't'.repeat(600), owner: 'o'.repeat(128) }), limits)).toEqual([]);
      expect(fields(long)).withContext('without settings the service judges the lengths on save').toEqual([]);
    });

    it('needs a dimension, a scoring policy, and a roll-up where the policy has one', () => {
      expect(fields(definition({ dimensions: [], checks: [] }))).toEqual(['|dimensions', '|checks']);
      expect(fields(definition({ scoringPolicy: { type: '' } }))).toEqual(['|scoringPolicy.type']);
      expect(fields(definition({ scoringPolicy: { type: 'piqi-check-status' } }))).toEqual(['|scoringPolicy.rollup']);
      expect(fields(definition({ scoringPolicy: { type: 'piqi-pass-fail' } }))).toEqual([]);
    });

    it('checks what the rubric applies to', () => {
      const settings = { fhirResourceTypes: ['Patient', 'Observation'] } as IRubricSettings;
      expect(fields(definition({ applicableContext: { fhirResources: ['Patient', 'NotAThing'] } }), settings))
        .toEqual(['|applicableContext.fhirResources']);
      expect(fields(definition({ applicableContext: { fhirResources: ['Patient', 'Patient'] } }), settings))
        .toEqual(['|applicableContext.fhirResources']);
      const tagLimit = { workflowTagMaxLength: 128 } as IRubricSettings;
      expect(fields(definition({ applicableContext: { workflowTags: ['t'.repeat(129)] } }), tagLimit))
        .toEqual(['|applicableContext.workflowTags']);
      expect(fields(definition({ applicableContext: { workflowTags: ['t'.repeat(128)] } }), tagLimit)).toEqual([]);
      expect(fields(definition({ applicableContext: { workflowTags: ['t'.repeat(129)] } })))
        .withContext('the length limit comes only from the settings').toEqual([]);
      // without the service's list there is nothing to check a resource type against
      expect(fields(definition({ applicableContext: { fhirResources: ['NotAThing'] } }))).toEqual([]);
    });

    it('needs a check, at least one enabled, and no more than the limit', () => {
      expect(fields(definition({ checks: [] }))).toEqual(['|checks']);
      expect(fields(definition({ checks: [check({ enabled: false })] }))).toEqual(['|checks']);
      const many = Array.from({ length: 3 }, (_, i) => check({ id: `ck-${i}` }));
      expect(fields(definition({ checks: many }), { maxChecks: 2 } as IRubricSettings)).toEqual(['|checks']);
    });

    it('checks each check\'s id, and that no two share one', () => {
      expect(fields(definition({ checks: [check({ id: ' ' })] }))).toEqual(['0|id']);
      expect(fields(definition({ checks: [check(), check({ parameters: { expression: 'other' } })] }))).toEqual(['1|id']);
    });

    it('checks that a check\'s dimension is the one its type needs, and one the rubric has', () => {
      expect(fields(definition({ checks: [check({ type: 'COMPLETENESS', dimension: 'CONFORMANCE' })] }))).toEqual(['0|dimension']);
      expect(fields(definition({ checks: [check({ dimension: 'CURRENCY' })] }))).toEqual(['0|dimension']);
      expect(fields(definition({ checks: [check({ dimension: undefined })] }))).toEqual(['0|dimension']);
    });

    it('checks the settings of each kind of check', () => {
      expect(fields(definition({ checks: [check({ parameters: { expression: ' ' } })] }))).toEqual(['0|parameters.expression']);
      const lengths = { codeMaxLength: 128, regexMaxLength: 512 } as IRubricSettings;
      expect(fields(definition({ checks: [check({ parameters: { expression: 'x', code: 'c'.repeat(129) } })] }), lengths))
        .toEqual(['0|parameters.code']);
      expect(fields(definition({ checks: [check({ parameters: { expression: 'x', code: 'c'.repeat(129) } })] })))
        .withContext('the length limit comes only from the settings').toEqual([]);
      const text = { checkTextMaxLength: 10 } as IRubricSettings;
      expect(fields(definition({ checks: [check({ parameters: { expression: 'x'.repeat(11), failureMessage: 'm'.repeat(11) } })] }), text))
        .toEqual(['0|parameters.expression', '0|parameters.failureMessage']);
      expect(fields(definition({ checks: [check({ parameters: { expression: 'x'.repeat(10) } })] }), text)).withContext('at the limit is fine').toEqual([]);
      expect(fields(definition({ checks: [check({ parameters: { expression: 'x'.repeat(11) } })] })))
        .withContext('no limit of its own without the settings').toEqual([]);
      expect(fields(definition({ checks: [check({ type: 'TERMINOLOGY', dimension: 'TERMINOLOGY', parameters: { valueSetWhitelistRegex: 'a'.repeat(513) } })] }), lengths))
        .toEqual(['0|parameters.valueSetWhitelistRegex']);
      expect(fields(definition({ checks: [check({ type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: {} })] })))
        .toEqual(['0|parameters.path', '0|parameters.valueSet']);
      expect(fields(definition({ checks: [check({ type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: { path: 'p', valueSet: 'not a url', system: 'also not' } })] })))
        .toEqual(['0|parameters.valueSet', '0|parameters.system']);
      expect(fields(definition({ checks: [check({ type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: { path: 'p', valueSet: 'http://hl7.org/fhir/ValueSet/x|4.0.1' } })] })))
        .toEqual([]);
      expect(fields(definition({ checks: [check({ type: 'FHIR_CONFORMANCE', parameters: { profiles: ['http://a', 'http://a', 'nope'] } })] })))
        .toEqual(['0|parameters.profiles', '0|parameters.profiles']);
      expect(fields(definition({ checks: [check({ type: 'TERMINOLOGY', dimension: 'TERMINOLOGY', parameters: { valueSetWhitelistRegex: '([' } })] })))
        .toEqual(['0|parameters.valueSetWhitelistRegex']);
    });

    it('checks the checks a combined check holds', () => {
      const combined = (children: IRubricCheck[]) =>
        definition({ checks: [check({ id: 'combo', type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: { matchMode: 'ANY', checks: children } })] });

      expect(fields(combined([]))).toEqual(['0|parameters.checks']);
      expect(fields(combined([
        { id: '', type: 'FHIRPATH', parameters: {} },
        { id: 'a', type: 'VALUESET', parameters: { path: 'p' } },
        { id: 'a', type: 'FHIRPATH', parameters: { expression: 'true' } }
      ]))).toEqual([
        '0|parameters.checks[0].id', '0|parameters.checks[0].parameters.expression',
        '0|parameters.checks[1].parameters.valueSet',
        '0|parameters.checks[2].id'
      ]);
    });

    describe('in the mockup\'s words', () => {
      const messages = (d: IRubricDefinition, settings?: IRubricSettings | null) => findIssues(d, settings).map(issue => issue.message);
      const settings = {
        idMinLength: 4, idMaxLength: 10, matchModes: ['ALL', 'ANY'],
        checkTypes: [
          { type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: ['checks', 'matchMode', 'path', 'valueSet', 'system', 'code', 'failureMessage'], supported: true, label: 'Value set' },
          { type: 'FHIRPATH', dimension: null, parameters: ['expression', 'failureMessage', 'code'], supported: true, label: 'FHIRPath' }
        ],
        dimensionDetails: [{ code: 'TERMINOLOGY', label: 'Terminology' }, { code: 'PLAUSIBILITY', label: 'Plausibility' }]
      } as unknown as IRubricSettings;

      it('says exactly what is wrong with an id', () => {
        expect(messages(definition({ id: '' }))).toEqual(['Rubric id is required']);
        expect(messages(definition({ id: 'Has-Caps' }))).toEqual(['Only lowercase letters, numbers, dots and hyphens']);
        expect(messages(definition({ id: 'sampl-' }))).toEqual(["Can't start or end with a dot or hyphen"]);
        expect(messages(definition({ id: 'two--hyphens' }))).toEqual(['Use one dot or hyphen between words']);
      });

      it('takes the id length limits from the service', () => {
        expect(messages(definition({ id: 'abc' }), settings)).toEqual(['Must be 4 to 10 characters']);
        expect(messages(definition({ id: 'abcd' }), settings)).toEqual([]);
        expect(messages(definition({ id: 'ab' }))).withContext('without settings the service judges the length').toEqual([]);
      });

      it('holds a check id to the rubric id\'s rules', () => {
        const checkId = (id: string, given?: IRubricSettings) => messages(definition({ checks: [check({ id })] }), given);
        expect(checkId(' ')).toEqual(['Check id is required']);
        expect(checkId('Name_Present')).toEqual(['Only lowercase letters, numbers, dots and hyphens']);
        expect(checkId('-name')).toEqual(["Can't start or end with a dot or hyphen"]);
        expect(checkId('name..present')).toEqual(['Use one dot or hyphen between words']);
        expect(checkId('name-present')).toEqual([]);
        expect(checkId('name.v2')).toEqual([]);
        expect(checkId('abc', settings)).withContext('the service\'s id limits apply too').toEqual(['Must be 4 to 10 characters']);
        expect(checkId('a'.repeat(11), settings)).toEqual(['Must be 4 to 10 characters']);
      });

      it('holds a condition id to the rubric id\'s rules', () => {
        const conditionIds = (ids: string[], given?: IRubricSettings) => messages(definition({ checks: [check({ id: 'combo',
          type: 'VALUESET', dimension: 'TERMINOLOGY',
          parameters: { checks: ids.map(id => ({ id, type: 'FHIRPATH' as const, parameters: { expression: 'true' } })) } })] }), given);
        expect(conditionIds([''])).toEqual(['Condition 1: id is required']);
        expect(conditionIds(['Has Text'])).toEqual(['Condition 1 (Has Text): Only lowercase letters, numbers, dots and hyphens']);
        expect(conditionIds(['has-text-'])).toEqual(["Condition 1 (has-text-): Can't start or end with a dot or hyphen"]);
        expect(conditionIds(['has..text'])).toEqual(['Condition 1 (has..text): Use one dot or hyphen between words']);
        expect(conditionIds(['abc'], settings)).toEqual(['Condition 1 (abc): Must be 4 to 10 characters']);
        expect(conditionIds(['has-text', 'has-text'])).toEqual(['Condition 2 (has-text): id is already used in this group']);
        expect(conditionIds(['has-text', 'has.code'])).toEqual([]);
      });

      it('names the first check that already uses an id', () => {
        expect(messages(definition({ checks: [check(), check()] })))
          .toEqual(['Check id must be different. "ck-1" is already used by check #1']);
      });

      it('names a pinned dimension by the service\'s labels', () => {
        expect(messages(definition({ checks: [check({ type: 'VALUESET', dimension: 'CONFORMANCE', parameters: { path: 'p', valueSet: 'http://vs' } })] }), settings))
          .toEqual(['Value set checks always score Terminology']);
        expect(messages(definition({ checks: [check({ dimension: 'PLAUSIBILITY' })] }), settings))
          .toEqual(["Plausibility isn't one of this checklist's dimensions"]);
      });

      it('catches brackets and quotes left open in an expression', () => {
        const withExpression = (expression: string) => messages(definition({ checks: [check({ parameters: { expression } })] }));
        expect(withExpression('Patient.name.where(use = \'official\'')).toEqual(['Expression has unbalanced brackets or quotes']);
        expect(withExpression('Patient.name.where(text = \'it\\\'s (fine\')')).toEqual([]);
        expect(withExpression('Observation.code.coding[0].exists()')).toEqual([]);
      });

      it('names the condition a problem is in, and refuses a match mode the service does not know', () => {
        const combined = definition({ checks: [check({ id: 'combo', type: 'VALUESET', dimension: 'TERMINOLOGY',
          parameters: { matchMode: 'SOME' as never, checks: [{ id: 'has-text', type: 'FHIRPATH', parameters: {} }] } })] });
        expect(messages(combined, settings)).toEqual([
          'Match mode must be ALL or ANY',
          'Condition 1 (has-text): A FHIRPath expression is required'
        ]);
      });

      it('refuses a setting the service does not accept for the type', () => {
        expect(messages(definition({ checks: [check({ parameters: { expression: 'true', profiles: ['http://p'] } })] }), settings))
          .toEqual(['Setting "profiles" isn\'t allowed for this check type']);
      });
    });

    it('leaves a check the form cannot edit to the service', () => {
      expect(findIssues(definition({ checks: [check({ id: '', type: 'CUSTOM', dimension: undefined, parameters: {} }), check()] }))).toEqual([]);
    });

    it('names each problem the way the service would, by the check\'s id or its place', () => {
      const issues = findIssues(definition({ checks: [check({ id: '', parameters: {} }), check({ id: 'named', parameters: {} })] }));

      expect(issues.map(issue => issue.path)).toEqual([
        'checks[#1].id', 'checks[#1].parameters.expression', 'checks[named].parameters.expression']);
    });
  });

  describe('issuesFor and issuesForCheck', () => {
    const issues = findIssues(definition({ id: '', checks: [check({ id: '' }), check({ id: 'ok-check', parameters: {} })] }));

    it('picks out the problems of one field, of the rubric or of a check', () => {
      expect(issuesFor(issues, 'id').length).toBe(1);
      expect(issuesFor(issues, 'id', 0).length).toBe(1);
      expect(issuesFor(issues, 'id', 1)).toEqual([]);
    });

    it('picks out every problem of one check', () => {
      expect(issuesForCheck(issues, 1).map(issue => issue.field)).toEqual(['parameters.expression']);
    });
  });

  describe('placeServerError', () => {
    const draft = definition({
      checks: [
        check({ id: 'first' }),
        check({ id: 'combo', type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: { checks: [{ id: 'child', type: 'FHIRPATH', parameters: {} }] } })
      ]
    });

    it('places an error about the rubric on its field', () => {
      expect(placeServerError('semver: 0.0.0 is reserved', draft)).toEqual({ path: 'semver', message: '0.0.0 is reserved', field: 'semver' });
      expect(placeServerError('scoringPolicy.rollup: is required and must be one of [worst-of]', draft).field).toBe('scoringPolicy.rollup');
      expect(placeServerError('scoringPolicy: is required', draft).field).toBe('scoringPolicy.type');
      expect(placeServerError('checks: at least one check must be enabled', draft).field).toBe('checks');
    });

    it('drops the code some errors start with, and places the rest', () => {
      expect(placeServerError('NUMERIC_VALUE_INVALID: scoringPolicy.warningCredit: must be a number from 0 to 1 with at most 2 decimals (got 2)', draft))
        .toEqual({ path: 'scoringPolicy.warningCredit', message: 'must be a number from 0 to 1 with at most 2 decimals (got 2)', field: 'scoringPolicy.warningCredit' });
      expect(placeServerError('NUMERIC_VALUE_INVALID: checks[first].weight: must be a whole number from 1 to 100 (got 0)', draft))
        .toEqual(jasmine.objectContaining({ field: 'weight', checkIndex: 0 }));
    });

    it('places an error about one entry of a list on the list', () => {
      expect(placeServerError('applicableContext.fhirResources[1]: \'Nope\' is not a valid FHIR R4 resource type', draft).field)
        .toBe('applicableContext.fhirResources');
    });

    it('finds a check by its id', () => {
      expect(placeServerError('checks[first].parameters.code: must be at most 128 characters', draft))
        .toEqual(jasmine.objectContaining({ checkIndex: 0, field: 'parameters.code', message: 'must be at most 128 characters' }));
    });

    it('finds a check by its place when the service had no id to name it by', () => {
      expect(placeServerError('checks[1].id: must not be blank', draft)).toEqual(jasmine.objectContaining({ checkIndex: 1, field: 'id' }));
    });

    it('puts an error about a child of a combined check with its parent', () => {
      expect(placeServerError('checks[combo.child]: id is required', draft).checkIndex).toBe(1);
    });

    it('works out the field from the message when the service names only the check', () => {
      expect(placeServerError('checks[first]: FHIRPATH requires parameters.expression', draft).field).toBe('parameters.expression');
      expect(placeServerError('checks[first]: invalid FHIRPath expression: unexpected token', draft).field).toBe('parameters.expression');
      expect(placeServerError('checks[first]: duplicate check id', draft).field).toBe('id');
      expect(placeServerError('checks[first]: dimension CURRENCY is not declared in the rubric\'s dimensions', draft).field).toBe('dimension');
      expect(placeServerError('checks[first]: severityOverride is required', draft).field).toBe('severityOverride');
    });

    it('keeps an error it cannot place, whole', () => {
      expect(placeServerError('checks[gone]: something', draft)).toEqual({ path: 'checks[gone]', message: 'something', field: '' });
      expect(placeServerError('payload: unknown property \'colour\'', draft)).toEqual({ path: 'payload', message: 'unknown property \'colour\'', field: '' });
      expect(placeServerError('Malformed YAML rubric payload', draft)).toEqual({ path: '', message: 'Malformed YAML rubric payload', field: '' });
    });
  });

  it('rollupRequired follows the service\'s policies when it has them', () => {
    const settings = { scoringPolicies: [{ type: 'new-policy', rollupRequired: false }] } as IRubricSettings;
    expect(rollupRequired('new-policy', settings)).toBeFalse();
    expect(rollupRequired('piqi-pass-fail')).toBeFalse();
    expect(rollupRequired('piqi-check-status')).toBeTrue();
  });
});
