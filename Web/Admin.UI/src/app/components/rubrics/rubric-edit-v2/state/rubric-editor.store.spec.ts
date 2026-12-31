import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { map, of, switchMap, throwError, timer } from 'rxjs';

import { RubricApiError } from '../../../../services/gateway/validation/rubric.service';
import { FakeRubricEditorApi } from '../data/fake-rubric-editor-api';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
import { SETTINGS_RETRY_MS } from '../../rubric-v2-shared/settings-labels';
import { RubricEditorStore } from './rubric-editor.store';

describe('RubricEditorStore', () => {
  let store: RubricEditorStore;
  let api: FakeRubricEditorApi;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [RubricEditorStore, { provide: RUBRIC_EDITOR_API, useExisting: FakeRubricEditorApi }]
    });
    store = TestBed.inject(RubricEditorStore);
    api = TestBed.inject(FakeRubricEditorApi);
  });

  it('loads a draft as editable, with its checksum, checks in order and the draft menu', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    expect(store.loading()).toBeTrue();
    tick(300);

    expect(store.loading()).toBeFalse();
    expect(store.status()).toBe('DRAFT');
    expect(store.readOnly()).toBeFalse();
    expect(store.checksum()).toContain('1.2.0');
    expect(store.heading()).toBe('piqi.patient');
    expect(store.checks().map(c => c.ordinal)).toEqual([1, 2, 3, 4, 5]);
    expect(store.versionCount()).toBe(3);
    expect(store.menuSections().length).toBe(3);
    expect(store.settings()).not.toBeNull();
  }));

  it('loads in one request for the version: its rubric\'s versions and active version come with it', fakeAsync(() => {
    const getRubric = spyOn(api, 'getRubric').and.callThrough();
    const getVersion = spyOn(api, 'getVersion').and.callThrough();
    store.load('piqi.patient', '1.2.0');
    tick(300);

    expect(getRubric).not.toHaveBeenCalled();
    expect(getVersion).toHaveBeenCalledOnceWith('piqi.patient', '1.2.0');
    expect(store.rubric()).toEqual({
      rubricId: 'piqi.patient',
      versions: [{ semver: '1.2.0', status: 'DRAFT' }, { semver: '1.1.0', status: 'PUBLISHED' }, { semver: '1.0.0', status: 'RETIRED' }],
      latestPublishedSemver: '1.1.0'
    });
  }));

  it('still opens a version when the service leaves out its rubric\'s versions, saying less about them', fakeAsync(() => {
    const real = api.getVersion.bind(api);
    spyOn(api, 'getVersion').and.callFake((id: string, semver: string) =>
      real(id, semver).pipe(map(version => ({ ...version, rubricVersions: undefined }))));
    store.load('piqi.patient', '1.2.0');
    tick(300);

    expect(store.status()).toBe('DRAFT');
    expect(store.rubric()).toBeNull();
    expect(store.versionCount()).toBe(0);
  }));

  it('imports into a draft: keeps its id and version, leaves it unsaved, and starts a new load (which resets open check forms)', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    tick(300);
    const loadId = store.loadId();
    store.importDefinition({
      id: 'other', semver: '9.0.0', description: 'Imported', dimensions: ['COMPLETENESS'],
      scoringPolicy: { type: 'piqi-dimension-status', rollup: 'worst-of' }, checks: []
    });
    expect(store.draft()?.id).toBe('piqi.patient');
    expect(store.draft()?.semver).toBe('1.2.0');
    expect(store.draft()?.description).toBe('Imported');
    expect(store.checks()).toEqual([]);
    expect(store.dirty()).toBeTrue();
    expect(store.loadId()).toBe(loadId + 1);
  }));

  it('ignores an import into a published version', fakeAsync(() => {
    store.load('piqi.patient', '1.1.0');
    tick(300);
    const before = store.draft();
    store.importDefinition({ id: 'x', semver: '1.0.0', dimensions: [], scoringPolicy: { type: 'piqi-pass-fail' }, checks: [] });
    expect(store.draft()).toBe(before);
  }));

  it('loads a published version as read-only', fakeAsync(() => {
    store.load('piqi.patient', '1.1.0');
    tick(300);
    expect(store.readOnly()).toBeTrue();
  }));

  it('shows the rubric id as the heading, with or without a description', fakeAsync(() => {
    store.load('piqi.labs', '0.1.0');
    tick(300);
    expect(store.heading()).toBe('piqi.labs');
  }));

  it('keeps the error, and nothing else, when the version does not exist', fakeAsync(() => {
    store.load('piqi.patient', '9.9.9');
    tick(300);
    expect(store.error()?.notFound).toBeTrue();
    expect(store.version()).toBeNull();
    expect(store.loading()).toBeFalse();
  }));

  it('shows a draft read-only while the settings cannot be read, and editable once Try again reads them', fakeAsync(() => {
    const real = api.getSettings.bind(api);
    const settings = spyOn(api, 'getSettings').and.returnValue(throwError(() => new RubricApiError('down', 503)));
    store.load('piqi.patient', '1.2.0');
    tick(300);
    expect(store.version()).withContext('the settings are asked for again before anything shows').toBeNull();
    tick(SETTINGS_RETRY_MS);
    expect(settings).toHaveBeenCalledTimes(2);
    expect(store.version()).not.toBeNull();
    expect(store.settings()).toBeNull();
    expect(store.settingsFailed()).toBeTrue();
    expect(store.settingsReason()).toBe('down');
    expect(store.settingsRetried()).toBeFalse();
    expect(store.readOnly()).withContext('no editing against guessed rules').toBeTrue();
    expect(store.canPublish()).toBeFalse();
    expect(store.dirty()).toBeFalse();
    const before = store.draft();
    store.setDraft({ ...before!, description: 'Changed' });
    expect(store.draft()).toBe(before);

    store.retrySettings();
    tick(0);
    expect(store.settingsFailed()).withContext('Try again asks once, with no quiet retry').toBeTrue();
    expect(store.settingsRetried()).toBeTrue();

    settings.and.callFake(real);
    store.retrySettings();
    tick(300);
    expect(store.settings()).not.toBeNull();
    expect(store.settingsRetried()).toBeFalse();
    expect(store.settingsReason()).toBeNull();
    expect(store.readOnly()).toBeFalse();
    expect(store.dirty()).withContext('reading the settings changes nothing').toBeFalse();
  }));

  it('keeps a new rubric unsaved and read-only until the settings are read', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    tick(300);
    const copy = { ...store.draft()!, id: 'piqi.new', semver: '1.0.0' };
    const real = api.getSettings.bind(api);
    const settings = spyOn(api, 'getSettings').and.returnValue(throwError(() => new RubricApiError('down', 503)));
    store.loadNew(copy);
    tick(300 + SETTINGS_RETRY_MS);
    expect(store.settingsFailed()).toBeTrue();
    expect(store.readOnly()).toBeTrue();
    expect(store.dirty()).withContext('leaving still warns: the copy is not saved').toBeTrue();
    settings.and.callFake(real);
    store.retrySettings();
    tick(300);
    expect(store.readOnly()).toBeFalse();
    expect(store.dirty()).toBeTrue();
  }));

  it('shows nothing wrong when the settings fail once and the quiet second read gets them', fakeAsync(() => {
    const real = api.getSettings.bind(api);
    let calls = 0;
    spyOn(api, 'getSettings').and.callFake(() => ++calls === 1 ? throwError(() => new RubricApiError('blip', 0)) : real());
    store.load('piqi.patient', '1.2.0');
    tick(SETTINGS_RETRY_MS + 300);
    expect(calls).toBe(2);
    expect(store.settingsFailed()).toBeFalse();
    expect(store.readOnly()).toBeFalse();
  }));

  it('drops the answer of an older load when a newer one starts', fakeAsync(() => {
    store.load('piqi.patient', '1.1.0');
    store.load('piqi.patient', '1.2.0');
    tick(300);
    expect(store.version()?.semver).toBe('1.2.0');
  }));

  it('has no menu before anything is loaded', () => {
    spyOn(api, 'getVersion').and.returnValue(of());
    expect(store.menuSections()).toEqual([]);
  });
  it('tracks unsaved edits, and an edit undone by hand is clean again', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    tick(300);
    const saved = store.draft()!;
    expect(store.dirty()).toBeFalse();

    store.setDraft({ ...saved, description: 'Patient basics' });
    expect(store.dirty()).toBeTrue();
    expect(store.heading()).toBe('piqi.patient');

    store.setDraft({ ...saved, description: 'Patient demographics' });
    expect(store.dirty()).toBeFalse();
  }));

  it('ignores edits to a published version', fakeAsync(() => {
    store.load('piqi.patient', '1.1.0');
    tick(300);
    store.setDraft({ ...store.draft()!, description: 'Changed' });
    expect(store.draft()!.description).toBe('Patient demographics');
    expect(store.dirty()).toBeFalse();
  }));

  it('cannot publish a draft that has had no dry run, or has no dimensions', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    tick(300);
    expect(store.readiness().map(item => [item.key, item.ok])).toEqual([['dimensions', true], ['checks', true], ['dryRun', false]]);
    expect(store.canPublish()).toBeFalse();

    store.setDraft({ ...store.draft()!, dimensions: [] });
    expect(store.readiness()[0].ok).toBeFalse();
    expect(store.issues().some(issue => issue.field === 'dimensions')).toBeTrue();
  }));

  it('leaves the dry run out of the checklist when the service does not require one', fakeAsync(() => {
    const real = api.getSettings.bind(api);
    spyOn(api, 'getSettings').and.callFake(() => real().pipe(map(settings => settings && { ...settings, dryRunRequiredForPublish: false })));
    store.load('piqi.patient', '1.2.0');
    tick(300);
    expect(store.dryRunRequired()).toBeFalse();
    expect(store.readiness().map(item => item.key)).toEqual(['dimensions', 'checks']);
    expect(store.canPublish()).toBeTrue();
  }));

  it('lists numeric scoring problems with the other issues, so the issues card, its count and Publish agree', fakeAsync(() => {
    const real = api.getSettings.bind(api);
    spyOn(api, 'getSettings').and.callFake(() => real().pipe(map(settings => settings && { ...settings, dryRunRequiredForPublish: false })));
    store.load('piqi.patient', '1.2.0');
    tick(300);
    store.setDraft({
      ...store.draft()!,
      scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 0.5 }
    });
    const numeric = store.issues().filter(issue => issue.field.startsWith('scoringPolicy.'));
    expect(numeric.map(issue => issue.message)).toEqual(['With warnings must be lower than Acceptable']);
    expect(store.numericProblems()).withContext('the settings box shows the same words').toEqual(['With warnings must be lower than Acceptable']);
    expect(store.canPublish()).toBeFalse();

    store.setDraft({ ...store.draft()!, scoringPolicy: { ...store.draft()!.scoringPolicy, thresholds: { acceptable: 90, acceptableWithWarnings: 70 } } });
    expect(store.issues().filter(issue => issue.field.startsWith('scoringPolicy.'))).toEqual([]);
  }));

  it('marks the scoring invalid while the policy has a problem, so checks can\'t be tested', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    tick(300);
    expect(store.scoringInvalid()).toBeFalse();
    store.setDraft({
      ...store.draft()!,
      scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 0.5 }
    });
    expect(store.scoringInvalid()).toBeTrue();
    store.setDraft({ ...store.draft()!, scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 } });
    expect(store.scoringInvalid()).toBeFalse();
  }));

  it('still asks for a dry run when the settings cannot be read', fakeAsync(() => {
    spyOn(api, 'getSettings').and.returnValue(throwError(() => new RubricApiError('down', 503)));
    store.load('piqi.patient', '1.2.0');
    tick(300 + SETTINGS_RETRY_MS);
    expect(store.dryRunRequired()).toBeTrue();
    expect(store.readiness().map(item => item.key)).toContain('dryRun');
  }));

  it('counts a dry run only while the definition is unchanged', fakeAsync(() => {
    const real = api.getVersion.bind(api);
    spyOn(api, 'getVersion').and.callFake((id: string, semver: string) =>
      real(id, semver).pipe(map(version => ({ ...version, dryRunCompletedAt: '2026-12-15T10:00:00Z' }))));
    store.load('piqi.patient', '1.2.0');
    tick(300);
    expect(store.canPublish()).toBeTrue();

    store.setDraft({ ...store.draft()!, owner: 'Someone else' });
    expect(store.readiness()[2].ok).toBeFalse();
    expect(store.canPublish()).toBeFalse();
  }));

  it('shows every step done for a published version', fakeAsync(() => {
    store.load('piqi.patient', '1.1.0');
    tick(300);
    expect(store.readiness().every(item => item.ok)).toBeTrue();
    expect(store.issues()).toEqual([]);
  }));
  it('does not ask a numeric policy for a roll-up', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    tick(300);
    store.setDraft({ ...store.draft()!, scoringPolicy: { type: 'piqi-dimension-score', thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 } });
    expect(store.issues().some(issue => issue.field === 'scoringPolicy.rollup')).toBeFalse();
  }));

  it('opens a new rubric unsaved, creates it on the first save, and refuses one that already exists', fakeAsync(() => {
    store.load('piqi.patient', '1.2.0');
    tick(300);
    const copy = { ...store.draft()!, id: 'piqi.patient-copy', semver: '1.0.0' };
    store.loadNew(copy);
    tick(300);

    expect(store.isNew()).toBeTrue();
    expect(store.readOnly()).toBeFalse();
    expect(store.dirty()).toBeTrue();
    expect(store.menuSections()).toEqual([]);
    expect(store.heading()).toBe('piqi.patient-copy');

    spyOn(api, 'saveDraft').and.callThrough();
    let outcome: unknown;
    store.save().then(result => outcome = result);
    tick(300);
    expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ id: 'piqi.patient-copy' }), null, true);
    expect(outcome).toEqual({ kind: 'saved', semver: '1.0.0' });

    store.loadNew({ ...copy, id: 'piqi.patient', semver: '1.2.0' });
    store.save().then(result => outcome = result);
    tick(300);
    expect(outcome).withContext('nothing is saved before the settings are read').toEqual({ kind: 'failed', message: 'There is nothing to save.' });
    store.save().then(result => outcome = result);
    tick(300);
    expect(outcome).toEqual({ kind: 'conflict' });
  }));

  describe('save', () => {
    beforeEach(fakeAsync(() => {
      store.load('piqi.patient', '1.2.0');
      tick(300);
    }));

    it('sends the cleaned draft with its checksum, then takes the new checksum and is no longer dirty', fakeAsync(() => {
      const before = store.checksum();
      spyOn(api, 'saveDraft').and.callThrough();
      const draft = { ...store.draft()!, owner: '  Labs team  ' };
      store.setDraft(draft);
      expect(store.dirty()).toBeTrue();

      let outcome: unknown;
      store.save().then(result => outcome = result);
      expect(store.saving()).toBeTrue();
      tick(300);

      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ owner: 'Labs team' }), before, false);
      expect(outcome).toEqual({ kind: 'saved', semver: '1.2.0' });
      expect(store.saving()).toBeFalse();
      expect(store.checksum()).not.toBe(before);
      expect(store.dirty()).toBeFalse();
      expect(store.draft()).withContext('the working copy is kept, so open check forms stay').toBe(draft);
    }));

    it('keeps edits made while the save was in flight unsaved', fakeAsync(() => {
      store.setDraft({ ...store.draft()!, owner: 'First' });
      void store.save();
      store.setDraft({ ...store.draft()!, owner: 'Second' });
      tick(300);
      expect(store.dirty()).toBeTrue();
    }));

    it('clears a dry run the save made stale, as the service leaves it out of its answer', fakeAsync(() => {
      const real = api.getVersion.bind(api);
      spyOn(api, 'getVersion').and.callFake((id: string, semver: string) =>
        real(id, semver).pipe(map(version => ({ ...version, dryRunCompletedAt: '2026-12-15T10:00:00Z', dryRunStatus: 'ACCEPTABLE' as const }))));
      store.reload();
      tick(300);
      expect(store.version()?.dryRunCompletedAt).toBeDefined();

      store.setDraft({ ...store.draft()!, owner: 'New owner' });
      void store.save();
      tick(300);
      expect(store.version()?.dryRunCompletedAt).toBeUndefined();
      expect(store.version()?.dryRunStatus).toBeUndefined();
    }));

    it('answers conflict when someone else saved first, and force replaces theirs', fakeAsync(() => {
      api.changeBehindTheScenes('piqi.patient', '1.2.0');
      store.setDraft({ ...store.draft()!, owner: 'Mine' });
      let outcome: unknown;
      store.save().then(result => outcome = result);
      tick(300);
      expect(outcome).toEqual({ kind: 'conflict' });
      expect(store.dirty()).toBeTrue();

      store.save(true).then(result => outcome = result);
      tick(300);
      expect(outcome).toEqual({ kind: 'saved', semver: '1.2.0' });
      expect(store.dirty()).toBeFalse();
    }));

    it('answers invalid with the service errors, and locked when the version is no longer a draft', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.returnValues(
        throwError(() => new RubricApiError('Invalid rubric', 400, ['checks[0].id is required'])),
        throwError(() => new RubricApiError('Published', 409)));
      store.setDraft({ ...store.draft()!, owner: 'Mine' });
      const outcomes: unknown[] = [];
      store.save().then(result => outcomes.push(result));
      tick();
      store.save().then(result => outcomes.push(result));
      tick();
      expect(outcomes).toEqual([
        { kind: 'invalid', message: 'Invalid rubric', errors: ['checks[0].id is required'] },
        { kind: 'locked' }
      ]);
    }));

    it('counts each load, so the cards can drop what they hold open', fakeAsync(() => {
      const first = store.loadId();
      store.reload();
      tick(300);
      expect(store.loadId()).toBe(first + 1);
    }));
  });

  describe('the service\'s findings from a refused save', () => {
    const SERVER_ERROR = 'checks[us-core-patient].parameters.profiles: profile is not known to the server';
    const refuse = (...errors: string[]) =>
      spyOn(api, 'saveDraft').and.returnValue(throwError(() => new RubricApiError('Invalid rubric', 400, errors)));

    beforeEach(fakeAsync(() => {
      store.load('piqi.patient', '1.2.0');
      tick(300);
      store.setDraft({ ...store.draft()!, owner: 'Mine' });
    }));

    it('are placed on the check they name, block Publish, and go after any edit', fakeAsync(() => {
      refuse(SERVER_ERROR);
      void store.save();
      tick();
      expect(store.issues()).toContain(jasmine.objectContaining({ checkIndex: 0, field: 'parameters.profiles', message: 'profile is not known to the server' }));
      expect(store.canPublish()).toBeFalse();

      store.setDraft({ ...store.draft()!, owner: 'Someone' });
      expect(store.serverIssues()).withContext('stale after an edit').toEqual([]);
    }));

    it('are never shown on a draft that changed while the save was in flight', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.returnValue(timer(200).pipe(switchMap(() => throwError(() => new RubricApiError('Invalid rubric', 400, [SERVER_ERROR])))));
      void store.save();
      store.setDraft({ ...store.draft()!, owner: 'Typed meanwhile' });
      tick(200);
      expect(store.serverIssues()).toEqual([]);
    }));

    it('list a field once when the client reports it too', fakeAsync(() => {
      store.setDraft({ ...store.draft()!, dimensions: [] });
      expect(store.issues().some(issue => issue.field === 'dimensions')).toBeTrue();
      refuse('dimensions: must not be empty');
      void store.save();
      tick();
      expect(store.issues().filter(issue => issue.field === 'dimensions').map(issue => issue.message)).toEqual(['must not be empty']);
    }));

    it('include what an import\'s $validate found, shown as soon as the new draft opens and kept once the settings arrive', fakeAsync(() => {
      const imported = { ...store.draft()!, id: 'piqi.imported', semver: '1.0.0' };
      store.loadNew(imported, [SERVER_ERROR]);
      const placed = jasmine.objectContaining({ checkIndex: 0, field: 'parameters.profiles', message: 'profile is not known to the server' });
      expect(store.issues()).withContext('before the settings are read').toContain(placed);
      tick(300);
      expect(store.issues()).withContext('after the settings are read').toContain(placed);

      store.setDraft({ ...store.draft()!, owner: 'Someone' });
      expect(store.serverIssues()).withContext('stale after an edit').toEqual([]);
    }));

    it('are forgotten when the version is loaded again', fakeAsync(() => {
      refuse(SERVER_ERROR);
      void store.save();
      tick();
      store.reload();
      tick(300);
      expect(store.serverIssues()).toEqual([]);
    }));
  });
  describe('publish', () => {
    it('publishes a ready draft, is busy meanwhile, and shows it published from the answer alone', fakeAsync(() => {
      api.completeDryRun('piqi.patient', '1.2.0');
      store.load('piqi.patient', '1.2.0');
      tick(300);
      expect(store.canPublish()).toBeTrue();
      const getVersion = spyOn(api, 'getVersion').and.callThrough();

      let outcome: unknown;
      void store.publish().then(o => outcome = o);
      expect(store.busy()).toBeTrue();
      tick(300);
      expect(outcome).toEqual({ kind: 'done', semver: '1.2.0' });
      expect(store.busy()).toBeFalse();

      expect(store.status()).toBe('PUBLISHED');
      expect(store.readOnly()).toBeTrue();
      expect(store.version()?.publishedBy).toBe('tester');
      expect(store.rubric()?.latestPublishedSemver).toBe('1.2.0');
      expect(store.rubric()?.versions?.find(v => v.semver === '1.2.0')?.status).toBe('PUBLISHED');
      expect(store.dirty()).toBeFalse();
      expect(getVersion).withContext('nothing asked again').not.toHaveBeenCalled();
    }));

    it('keeps a higher-numbered default when a lower version is published', fakeAsync(() => {
      const real = api.getVersion.bind(api);
      // a published 2.0.0 beside the others: the default, having the highest number
      spyOn(api, 'getVersion').and.callFake((id: string, semver: string) => real(id, semver).pipe(map(version => ({
        ...version, rubricVersions: [{ semver: '2.0.0', status: 'PUBLISHED' as const }, ...version.rubricVersions ?? []]
      }))));
      api.completeDryRun('piqi.patient', '1.2.0');
      store.load('piqi.patient', '1.2.0');
      tick(300);
      void store.publish();
      tick(300);
      expect(store.rubric()?.latestPublishedSemver).toBe('2.0.0');
    }));

    it('sends nothing for a draft that is not ready', fakeAsync(() => {
      spyOn(api, 'publish').and.callThrough();
      store.load('piqi.patient', '1.2.0');
      tick(300);
      let outcome: { kind: string } | undefined;
      void store.publish().then(o => outcome = o);
      tick();
      expect(outcome?.kind).toBe('failed');
      expect(api.publish).not.toHaveBeenCalled();
    }));

    it('reports the service\'s refusal and loads the version again as the service has it', fakeAsync(() => {
      // the page last read a dry run, which a save elsewhere has cleared since: the service refuses
      const real = api.getVersion.bind(api);
      const getVersion = spyOn(api, 'getVersion').and.callFake((id: string, semver: string) =>
        real(id, semver).pipe(map(version => ({ ...version, dryRunCompletedAt: '2026-12-15T10:00:00Z' }))));
      store.load('piqi.patient', '1.2.0');
      tick(300);

      let outcome: unknown;
      void store.publish().then(o => outcome = o);
      tick(300);
      expect(outcome).toEqual({ kind: 'refused', message: 'Version 1.2.0 needs a dry run before it can be published.' });
      expect(getVersion).toHaveBeenCalledTimes(2);
      tick(300);
    }));

    it('reports any other failure without loading again', fakeAsync(() => {
      api.completeDryRun('piqi.patient', '1.2.0');
      store.load('piqi.patient', '1.2.0');
      tick(300);
      spyOn(api, 'publish').and.returnValue(throwError(() => new RubricApiError('The Validation service could not be reached.', 0)));
      const getVersion = spyOn(api, 'getVersion').and.callThrough();

      let outcome: unknown;
      void store.publish().then(o => outcome = o);
      tick();
      expect(outcome).toEqual({ kind: 'failed', message: 'The Validation service could not be reached.' });
      expect(getVersion).not.toHaveBeenCalled();
      expect(store.status()).toBe('DRAFT');
    }));
  });
  describe('retire', () => {
    it('retires a published version from the answer alone, and no default is left', fakeAsync(() => {
      store.load('piqi.patient', '1.1.0');
      tick(300);
      const getVersion = spyOn(api, 'getVersion').and.callThrough();
      let outcome: unknown;
      void store.retire().then(o => outcome = o);
      expect(store.busy()).toBeTrue();
      tick(300);
      expect(outcome).toEqual({ kind: 'done', semver: '1.1.0' });
      expect(store.status()).toBe('RETIRED');
      expect(store.version()?.retiredFrom).toBe('PUBLISHED');
      expect(store.version()?.retiredBy).toBe('tester');
      expect(store.rubric()?.latestPublishedSemver).toBeUndefined();
      expect(getVersion).not.toHaveBeenCalled();
    }));

    it('will not retire a draft: a draft is deleted instead', fakeAsync(() => {
      store.load('piqi.patient', '1.2.0');
      tick(300);
      const retire = spyOn(api, 'retire').and.callThrough();
      let outcome: unknown;
      void store.retire().then(o => outcome = o);
      tick(300);
      expect(outcome).toEqual({ kind: 'failed', message: 'Only a published version can be retired.' });
      expect(retire).not.toHaveBeenCalled();
      expect(store.status()).toBe('DRAFT');
    }));

    it('reports the service\'s refusal and loads the version again', fakeAsync(() => {
      store.load('piqi.patient', '1.1.0');
      tick(300);
      spyOn(api, 'retire').and.returnValue(throwError(() =>
        new RubricApiError('It is the only published version of the rubric the pipeline validates against.', 409)));
      const getVersion = spyOn(api, 'getVersion').and.callThrough();
      let outcome: unknown;
      void store.retire().then(o => outcome = o);
      tick();
      expect(outcome).toEqual({ kind: 'refused', message: 'It is the only published version of the rubric the pipeline validates against.' });
      expect(getVersion).toHaveBeenCalled();
      tick(300);
      expect(store.status()).toBe('PUBLISHED');
    }));

    it('sends nothing for a version already retired', fakeAsync(() => {
      spyOn(api, 'retire').and.callThrough();
      store.load('piqi.patient', '1.0.0');
      tick(300);
      void store.retire();
      tick();
      expect(api.retire).not.toHaveBeenCalled();
    }));
  });

  describe('deleteDraft', () => {
    it('deletes the draft as it was read; the rubric stays, having other versions', fakeAsync(() => {
      store.load('piqi.patient', '1.2.0');
      tick(300);
      spyOn(api, 'deleteDraft').and.callThrough();
      let outcome: unknown;
      void store.deleteDraft().then(o => outcome = o);
      tick(300);
      expect(api.deleteDraft).toHaveBeenCalledWith('piqi.patient', '1.2.0', store.checksum());
      expect(outcome).toEqual({ kind: 'done', semver: '1.2.0', rubricGone: false });
    }));

    it('says the rubric went with it when it was the rubric\'s only version', fakeAsync(() => {
      store.load('piqi.labs', '0.1.0');
      tick(300);
      let outcome: unknown;
      void store.deleteDraft().then(o => outcome = o);
      tick(300);
      expect(outcome).toEqual({ kind: 'done', semver: '0.1.0', rubricGone: true });
    }));

    it('keeps a draft someone saved again since it was read, and loads theirs', fakeAsync(() => {
      store.load('piqi.patient', '1.2.0');
      tick(300);
      api.changeBehindTheScenes('piqi.patient', '1.2.0');
      let outcome: unknown;
      void store.deleteDraft().then(o => outcome = o);
      tick(300);
      expect(outcome).toEqual({ kind: 'changed' });
      tick(300);
      expect(store.checksum()).toContain('~other');
    }));

    it('sends nothing for a published version', fakeAsync(() => {
      spyOn(api, 'deleteDraft').and.callThrough();
      store.load('piqi.patient', '1.1.0');
      tick(300);
      void store.deleteDraft();
      tick();
      expect(api.deleteDraft).not.toHaveBeenCalled();
    }));
  });
});
