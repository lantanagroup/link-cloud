import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { catchError, forkJoin, Observable, of, Subscription } from 'rxjs';

import {
  IRubricDefinition,
  IRubricDetail,
  IRubricSettings,
  IRubricVersionDetail,
  IRubricVersionSummary
} from '../../../../interfaces/validation/rubric.interface';
import { RubricApiError } from '../../../../services/gateway/validation/rubric.service';
import { compareVersions, findIssues, mergeIssues, placeServerError, RubricIssue } from '../../rubric-draft';
import { editorMenuSections } from '../../rubric-v2-shared/rubric-v2-actions';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
import { issueOptions } from './checks';
import { intoDraft } from './import';
import { definitionKey, isNumericScoring, numericProblems, toDraft, toSaved } from './scoring';

/** One line of the "Before you can publish" checklist. */
export interface ReadinessItem {
  key: 'dimensions' | 'checks' | 'dryRun';
  ok: boolean;
  /** Which card the item is about, so clicking it can scroll there. */
  target: 'overview' | 'checks' | 'dryRun';
}

/** How a save ended. Only `saved` changed anything on the server. */
export type SaveOutcome =
  | { kind: 'saved'; semver: string }
  /** HTTP 412: someone saved the draft after it was read. */
  | { kind: 'conflict' }
  /** HTTP 400: the service refused the definition. */
  | { kind: 'invalid'; message: string; errors: string[] }
  /** HTTP 409: the version was published or retired in the meantime. */
  | { kind: 'locked' }
  | { kind: 'failed'; message: string };

/**
 * How a publish, retire or delete ended. After `done` the page shows the version as the service answered, without
 * asking again; after `refused` and `changed` it is loaded again, since what stopped it is only known to the service.
 */
export type LifecycleOutcome =
  /** For a delete, `next` is the version to open now: the rubric's newest remaining one, null when none is left. */
  | { kind: 'done'; semver: string; next?: string | null }
  /** HTTP 409: not allowed in its current status (published or retired meanwhile, no dry run, the pipeline's last version). */
  | { kind: 'refused'; message: string }
  /** HTTP 412: the draft was saved again by someone after it was read (delete only). */
  | { kind: 'changed' }
  | { kind: 'failed'; message: string };

/**
 * The state of one rubric version open in the V2 editor: what was loaded, its checksum, whether a request is
 * in flight, and the working copy (`draft`) the form edits. Provided by the editor page, so each visit gets
 * its own instance (like a React context provider placed at the route).
 */
@Injectable()
export class RubricEditorStore {
  private readonly api = inject(RUBRIC_EDITOR_API);
  private request?: Subscription;
  private last: { rubricId: string; semver: string } | null = null;

  private readonly state = signal<{
    rubric: IRubricDetail | null;
    version: IRubricVersionDetail | null;
    settings: IRubricSettings | null;
    loading: boolean;
    error: RubricApiError | null;
  }>({ rubric: null, version: null, settings: null, loading: false, error: null });

  readonly rubric = computed(() => this.state().rubric);
  readonly version = computed(() => this.state().version);
  readonly settings = computed(() => this.state().settings);
  readonly loading = computed(() => this.state().loading);
  readonly error = computed(() => this.state().error);

  /** The definition as saved. */
  readonly definition = computed(() => this.version()?.definition ?? null);

  /** The working copy the form edits; for a published or retired version it is never changed. */
  private readonly draftState = signal<IRubricDefinition | null>(null);
  readonly draft = this.draftState.asReadonly();
  private readonly savedKey = signal<string | null>(null);
  private readonly savingState = signal(false);
  /** A save is in flight: Save draft and Publish wait for it. */
  readonly saving = this.savingState.asReadonly();
  private readonly isNewState = signal(false);
  /** A rubric version not saved yet (opened by loadNew): its first save creates it. */
  readonly isNew = this.isNewState.asReadonly();
  private readonly loads = signal(0);
  /** Goes up on every load, so the cards can drop what they hold open when a version is (re)loaded. */
  readonly loadId = this.loads.asReadonly();
  private saveRequest?: Subscription;
  private lifecycleRequest?: Subscription;
  private readonly actingState = signal(false);
  /** A publish, retire or delete is in flight. */
  readonly acting = this.actingState.asReadonly();
  /** A save or a lifecycle action is in flight: the header's buttons wait for it. */
  readonly busy = computed(() => this.saving() || this.acting());
  /**
   * What the service found wrong when it refused the last save, with the key of the draft that was sent. Shown only while the draft
   * still has that key: after any edit it may no longer hold, and the client rules take over until the next check.
   */
  private readonly serverCheck = signal<{ key: string; issues: RubricIssue[] } | null>(null);
  readonly status = computed(() => this.version()?.status ?? null);
  /** Published and retired versions are locked; only a draft can be edited. */
  readonly readOnly = computed(() => this.status() !== 'DRAFT');
  /** Sent as If-Match with the next save, so a save based on an old copy is refused (HTTP 412). */
  readonly checksum = computed(() => this.version()?.checksum ?? null);
  /** A draft with edits that are not saved yet. */
  readonly dirty = computed(() => !this.readOnly() && this.draftKey() !== null && this.draftKey() !== this.savedKey());
  /**
   * The working copy as it would be stored, worked out once per edit and shared by everything that compares
   * drafts (unsaved changes, whether the service's last answer still applies).
   */
  private readonly draftKey = computed(() => {
    const draft = this.draft();
    return draft ? definitionKey(draft) : null;
  });
  /** What the service would refuse in the draft, found as the user types. None for a locked version. */
  private readonly clientIssues = computed(() => {
    const draft = this.draft();
    if (!draft || this.readOnly()) {
      return [];
    }
    // the V1 check asks a roll-up of any type it does not know; a numeric type has none
    const numeric = isNumericScoring(draft.scoringPolicy.type);
    return findIssues(draft, this.settings(), issueOptions(this.settings())).filter(issue => !(numeric && issue.field === 'scoringPolicy.rollup'));
  });
  /** The service's findings from a refused save, while the draft is still as it was sent; empty after any edit. */
  readonly serverIssues = computed(() => {
    const check = this.serverCheck();
    return check && check.key === this.draftKey() ? check.issues : NO_ISSUES;
  });
  /** Everything to fix: the service's findings, then the client's it did not already cover. */
  readonly issues = computed(() => mergeIssues(this.serverIssues(), this.clientIssues()));
  readonly numericProblems = computed(() => {
    const draft = this.draft();
    return draft && !this.readOnly() ? numericProblems(draft.scoringPolicy) : [];
  });
  /** The heading follows the title as it is typed; with no title it is the rubric id, as in the mockup. */
  readonly heading = computed(() => this.draft()?.title?.trim() || this.draft()?.id || this.version()?.rubricId || '');
  /** In run order: the draft keeps its checks in the order they run, and saving numbers them by position. */
  readonly checks = computed(() => this.draft()?.checks ?? []);

  /**
   * Whether publishing needs a dry run first. The service decides (`dryRunRequiredForPublish`); when its settings
   * could not be read the mockup's rule stands, so a dry run is still asked for.
   */
  readonly dryRunRequired = computed(() => this.settings()?.dryRunRequiredForPublish ?? true);

  /** The checklist in the side rail. A published or retired version already went through every step. */
  readonly readiness = computed<ReadinessItem[]>(() => {
    const draft = this.draft();
    const locked = this.readOnly();
    const dryRunDone = !!this.version()?.dryRunCompletedAt && !this.dirty();
    const items: ReadinessItem[] = [
      { key: 'dimensions', ok: locked || (draft?.dimensions.length ?? 0) > 0, target: 'overview' },
      { key: 'checks', ok: locked || this.checks().some(check => check.enabled !== false), target: 'checks' }
    ];
    if (this.dryRunRequired()) {
      items.push({ key: 'dryRun', ok: locked || dryRunDone, target: 'dryRun' });
    }
    return items;
  });
  /** Every step done and nothing to fix: Publish can be offered. */
  readonly canPublish = computed(() =>
    this.readiness().every(item => item.ok) && !this.issues().length && !this.numericProblems().length);
  readonly versionCount = computed(() => this.rubric()?.versions?.length ?? 0);
  readonly menuSections = computed(() => {
    const status = this.status();
    // export, history and compare need a saved version
    return status && !this.isNew() ? editorMenuSections({ status, versionCount: this.versionCount() }) : [];
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.request?.unsubscribe();
      this.saveRequest?.unsubscribe();
      this.lifecycleRequest?.unsubscribe();
    });
  }

  /** Loads a version, its rubric and the service settings together. A newer call cancels an older one. */
  load(rubricId: string, semver: string): void {
    this.last = { rubricId, semver };
    this.isNewState.set(false);
    this.request?.unsubscribe();
    this.saveRequest?.unsubscribe();
    this.lifecycleRequest?.unsubscribe();
    this.savingState.set(false);
    this.actingState.set(false);
    this.serverCheck.set(null);
    this.state.update(s => ({ ...s, loading: true, error: null }));
    this.request = forkJoin({
      rubric: this.api.getRubric(rubricId),
      version: this.api.getVersion(rubricId, semver),
      // the editor works with its defaults when the settings cannot be read
      settings: this.api.getSettings().pipe(catchError(() => of(null)))
    }).subscribe({
      next: ({ rubric, version, settings }) => {
        const draft = version.definition ? toDraft(version.definition) : null;
        this.draftState.set(draft);
        this.savedKey.set(draft ? definitionKey(draft) : null);
        this.state.set({ rubric, version, settings, loading: false, error: null });
        this.loads.update(n => n + 1);
      },
      error: (error: RubricApiError) => {
        this.draftState.set(null);
        this.savedKey.set(null);
        this.state.set({ rubric: null, version: null, settings: null, loading: false, error });
      }
    });
  }

  /**
   * Opens a definition that is not saved yet (a blank one, a copy or an import) as an unsaved draft. Its id and
   * version can be changed until the first save, which creates it.
   */
  loadNew(definition: IRubricDefinition): void {
    this.last = null;
    this.isNewState.set(true);
    this.request?.unsubscribe();
    this.saveRequest?.unsubscribe();
    this.lifecycleRequest?.unsubscribe();
    this.savingState.set(false);
    this.actingState.set(false);
    this.serverCheck.set(null);
    const version = { rubricId: definition.id, semver: definition.semver, status: 'DRAFT', definition } as IRubricVersionDetail;
    this.draftState.set(toDraft(definition));
    // nothing saved: the draft counts as unsaved changes from the start
    this.savedKey.set(null);
    this.state.set({ rubric: null, version, settings: null, loading: true, error: null });
    this.loads.update(n => n + 1);
    this.request = this.api.getSettings().pipe(catchError(() => of(null))).subscribe(settings =>
      this.state.update(s => ({ ...s, settings, loading: false })));
  }

  /** Replaces the working copy with an edited one. Ignored for a published or retired version. */
  setDraft(draft: IRubricDefinition): void {
    if (!this.readOnly()) {
      this.draftState.set(draft);
    }
  }

  /**
   * Import into draft: the imported definition replaces the working copy, keeping the draft's own id and version.
   * Nothing is saved; check forms held open are dropped, as they belong to checks that are gone.
   */
  importDefinition(imported: IRubricDefinition): void {
    const draft = this.draftState();
    if (this.readOnly() || !draft) {
      return;
    }
    this.draftState.set(intoDraft(draft, imported));
    this.loads.update(n => n + 1);
  }

  /**
   * Saves the working copy. It is sent with the checksum it was read with (If-Match), so a save over someone
   * else's newer one is refused as a conflict; `force` sends none and replaces theirs. Edits made while the save
   * is in flight stay unsaved, and the working copy is kept as it is, so open check forms stay open.
   */
  save(force = false): Promise<SaveOutcome> {
    const draft = this.draft();
    const version = this.version();
    if (!draft || !version || this.readOnly() || this.saving()) {
      return Promise.resolve({ kind: 'failed', message: 'There is nothing to save.' });
    }
    const sent = toSaved(draft);
    const sentKey = definitionKey(draft);
    this.savingState.set(true);
    return new Promise(resolve => {
      const isNew = this.isNew();
      this.saveRequest = this.api.saveDraft(sent, force || isNew ? null : version.checksum, isNew).subscribe({
        next: summary => {
          this.savingState.set(false);
          this.state.update(s => s.version ? { ...s, version: withSaved(s.version, summary, sent) } : s);
          this.savedKey.set(sentKey);
          resolve({ kind: 'saved', semver: summary.semver ?? sent.semver });
        },
        error: (error: unknown) => {
          this.savingState.set(false);
          const outcome = saveFailure(error);
          if (outcome.kind === 'invalid' && outcome.errors.length) {
            // the refusal is about the definition that was sent: placed on its fields until the draft changes
            this.serverCheck.set({ key: sentKey, issues: outcome.errors.map(text => placeServerError(text, sent)) });
          }
          resolve(outcome);
        }
      });
    });
  }

  /**
   * Publishes the saved draft. Only offered when the checklist is clear (`canPublish`), which needs a saved draft
   * with no unsaved changes. Publishing changes no definition, so a success is shown from the service's answer alone.
   */
  publish(): Promise<LifecycleOutcome> {
    const version = this.version();
    if (!version || this.isNew() || !this.canPublish() || this.busy()) {
      return Promise.resolve({ kind: 'failed', message: 'This version is not ready to publish.' });
    }
    return this.act(version, this.api.publish(version.rubricId, version.semver), summary => this.applyLifecycle(summary));
  }

  /**
   * Retires a draft (abandoned, kept for the record) or a published version. The working copy goes back to the saved
   * definition, which is what the retired version holds: unsaved edits are dropped, as the confirmation said.
   */
  retire(): Promise<LifecycleOutcome> {
    const version = this.version();
    if (!version || this.isNew() || version.status === 'RETIRED' || this.busy()) {
      return Promise.resolve({ kind: 'failed', message: 'This version cannot be retired.' });
    }
    return this.act(version, this.api.retire(version.rubricId, version.semver), summary => {
      this.applyLifecycle(summary);
      const saved = this.version()?.definition;
      const draft = saved ? toDraft(saved) : null;
      this.draftState.set(draft);
      this.savedKey.set(draft ? definitionKey(draft) : null);
      // drops check forms held open, as a load does
      this.loads.update(n => n + 1);
    });
  }

  /**
   * Deletes the draft, only if it is still the one read (its checksum). The outcome names the version to open next:
   * the rubric's newest remaining one, or none when this was its only version and the rubric went with it.
   */
  deleteDraft(): Promise<LifecycleOutcome> {
    const version = this.version();
    if (!version || this.isNew() || version.status !== 'DRAFT' || this.busy()) {
      return Promise.resolve({ kind: 'failed', message: 'Only a saved draft can be deleted.' });
    }
    const others = (this.rubric()?.versions ?? []).map(row => row.semver).filter(semver => semver !== version.semver);
    const next = others.length ? others.reduce((a, b) => compareVersions(a, b) >= 0 ? a : b) : null;
    return this.act(version, this.api.deleteDraft(version.rubricId, version.semver, version.checksum), () => undefined, next);
  }

  /** Runs a lifecycle request, one at a time. A refusal is expected and reported, not thrown. */
  private act<T>(version: IRubricVersionDetail, request: Observable<T>, onDone: (answer: T) => void,
                 next?: string | null): Promise<LifecycleOutcome> {
    const { rubricId, semver } = version;
    this.actingState.set(true);
    return new Promise(resolve => {
      this.lifecycleRequest = request.subscribe({
        next: answer => {
          this.actingState.set(false);
          onDone(answer);
          resolve(next === undefined ? { kind: 'done', semver } : { kind: 'done', semver, next });
        },
        error: (error: unknown) => {
          this.actingState.set(false);
          if (error instanceof RubricApiError && (error.conflict || error.preconditionFailed)) {
            // what stopped it (a status change, a save by someone else) is on the server: show the version as it is now
            this.load(rubricId, semver);
            resolve(error.preconditionFailed ? { kind: 'changed' } : { kind: 'refused', message: error.message });
          } else {
            resolve({ kind: 'failed', message: error instanceof Error ? error.message : String(error) });
          }
        }
      });
    });
  }

  /** The service's answer to a publish or retire, applied to what the page holds. */
  private applyLifecycle(summary: IRubricVersionSummary): void {
    this.state.update(s => ({
      ...s,
      version: s.version && withLifecycle(s.version, summary),
      rubric: s.rubric && rubricWithVersion(s.rubric, summary)
    }));
  }

  /** Loads the last requested version again, for Try again. */
  reload(): void {
    if (this.last) {
      this.load(this.last.rubricId, this.last.semver);
    }
  }
}

const NO_ISSUES: RubricIssue[] = [];

/**
 * The version after a save: what the service answered, and the definition that was sent. The service leaves out
 * empty fields, so a dry run it cleared (the definition changed) is absent from the answer and is cleared here too.
 */
function withSaved(version: IRubricVersionDetail, saved: IRubricVersionSummary, sent: IRubricDefinition): IRubricVersionDetail {
  return {
    ...version,
    checksum: saved.checksum,
    updatedAt: saved.updatedAt,
    updatedBy: saved.updatedBy,
    title: saved.title,
    owner: saved.owner,
    dryRunCompletedAt: saved.dryRunCompletedAt,
    dryRunStatus: saved.dryRunStatus,
    definition: sent
  };
}

/** The version after a publish or retire: its status and stamps as the service answered; the definition is unchanged. */
function withLifecycle(version: IRubricVersionDetail, answer: IRubricVersionSummary): IRubricVersionDetail {
  return {
    ...version,
    status: answer.status,
    checksum: answer.checksum ?? version.checksum,
    publishedAt: answer.publishedAt,
    publishedBy: answer.publishedBy,
    retiredAt: answer.retiredAt,
    retiredBy: answer.retiredBy,
    retiredFrom: answer.retiredFrom,
    updatedAt: answer.updatedAt ?? version.updatedAt,
    updatedBy: answer.updatedBy ?? version.updatedBy
  };
}

/**
 * The rubric after one of its versions changed status: that row updated, and the default version worked out again as
 * the service does it (the published version with the highest number), so it stays right without asking again.
 */
function rubricWithVersion(rubric: IRubricDetail, answer: IRubricVersionSummary): IRubricDetail {
  const versions = (rubric.versions ?? []).map(row => row.semver === answer.semver ? { ...row, ...answer } : row);
  const published = versions.filter(row => row.status === 'PUBLISHED').map(row => row.semver);
  const latestPublishedSemver = published.length ? published.reduce((a, b) => compareVersions(a, b) >= 0 ? a : b) : undefined;
  return { ...rubric, versions, latestPublishedSemver };
}

function saveFailure(error: unknown): SaveOutcome {
  if (!(error instanceof RubricApiError)) {
    return { kind: 'failed', message: error instanceof Error ? error.message : String(error) };
  }
  if (error.preconditionFailed) {
    return { kind: 'conflict' };
  }
  if (error.conflict) {
    return { kind: 'locked' };
  }
  if (error.status === 400) {
    return { kind: 'invalid', message: error.message, errors: error.errors };
  }
  return { kind: 'failed', message: error.message };
}
