import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { catchError, forkJoin, of, Subscription } from 'rxjs';

import {
  IRubricDefinition,
  IRubricDetail,
  IRubricSettings,
  IRubricVersionDetail,
  IRubricVersionSummary
} from '../../../../interfaces/validation/rubric.interface';
import { RubricApiError } from '../../../../services/gateway/validation/rubric.service';
import { compareVersions, findIssues, placeServerError, RubricIssue } from '../../rubric-draft';
import { editorMenuSections } from '../../rubric-v2-shared/rubric-v2-actions';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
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
 * How a publish ended. After `published` the page shows the version as the service answered, without asking again;
 * after `refused` it is loaded again, since what stopped it is only known to the service.
 */
export type PublishOutcome =
  | { kind: 'published'; semver: string }
  /** HTTP 409: the service would not publish it (not a draft, no dry run, or saved again meanwhile). */
  | { kind: 'refused'; message: string }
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
  private publishRequest?: Subscription;
  private readonly publishingState = signal(false);
  /** A publish is in flight. */
  readonly publishing = this.publishingState.asReadonly();
  /** A save or a publish is in flight: the header's buttons wait for it. */
  readonly busy = computed(() => this.saving() || this.publishing());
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
    return findIssues(draft, this.settings()).filter(issue => !(numeric && issue.field === 'scoringPolicy.rollup'));
  });
  /** The service's findings from a refused save, while the draft is still as it was sent; empty after any edit. */
  readonly serverIssues = computed(() => {
    const check = this.serverCheck();
    return check && check.key === this.draftKey() ? check.issues : NO_ISSUES;
  });
  /**
   * Everything to fix: the service's findings, then the client's for any field the service did not already
   * report on (the two often word the same problem differently).
   */
  readonly issues = computed(() => {
    const server = this.serverIssues();
    const client = this.clientIssues();
    if (!server.length) {
      return client;
    }
    const covered = new Set(server.filter(issue => issue.field).map(issue => `${issue.checkIndex ?? ''}|${issue.field}`));
    return [...server, ...client.filter(issue => !covered.has(`${issue.checkIndex ?? ''}|${issue.field}`))];
  });
  readonly numericProblems = computed(() => {
    const draft = this.draft();
    return draft && !this.readOnly() ? numericProblems(draft.scoringPolicy) : [];
  });
  /** The heading follows the title as it is typed; with no title it is the rubric id, as in the mockup. */
  readonly heading = computed(() => this.draft()?.title?.trim() || this.draft()?.id || this.version()?.rubricId || '');
  /** In run order: the draft keeps its checks in the order they run, and saving numbers them by position. */
  readonly checks = computed(() => this.draft()?.checks ?? []);

  /** The checklist in the side rail. A published or retired version already went through every step. */
  readonly readiness = computed<ReadinessItem[]>(() => {
    const draft = this.draft();
    const locked = this.readOnly();
    const dryRunDone = !!this.version()?.dryRunCompletedAt && !this.dirty();
    return [
      { key: 'dimensions', ok: locked || (draft?.dimensions.length ?? 0) > 0, target: 'overview' },
      { key: 'checks', ok: locked || this.checks().some(check => check.enabled !== false), target: 'checks' },
      { key: 'dryRun', ok: locked || dryRunDone, target: 'dryRun' }
    ];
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
      this.publishRequest?.unsubscribe();
    });
  }

  /** Loads a version, its rubric and the service settings together. A newer call cancels an older one. */
  load(rubricId: string, semver: string): void {
    this.last = { rubricId, semver };
    this.isNewState.set(false);
    this.request?.unsubscribe();
    this.saveRequest?.unsubscribe();
    this.publishRequest?.unsubscribe();
    this.savingState.set(false);
    this.publishingState.set(false);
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
    this.publishRequest?.unsubscribe();
    this.savingState.set(false);
    this.publishingState.set(false);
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
   * with no unsaved changes. The service has the last word, so a refusal is expected and reported, not thrown.
   * Publishing changes no definition, so a success is shown from the service's answer alone; a refusal loads the
   * version again.
   */
  publish(): Promise<PublishOutcome> {
    const version = this.version();
    if (!version || this.isNew() || !this.canPublish() || this.busy()) {
      return Promise.resolve({ kind: 'failed', message: 'This version is not ready to publish.' });
    }
    const { rubricId, semver } = version;
    this.publishingState.set(true);
    return new Promise(resolve => {
      this.publishRequest = this.api.publish(rubricId, semver).subscribe({
        next: summary => {
          this.publishingState.set(false);
          this.state.update(s => ({ ...s, version: s.version && withPublished(s.version, summary), rubric: s.rubric && rubricWithPublished(s.rubric, summary) }));
          resolve({ kind: 'published', semver: summary.semver ?? semver });
        },
        error: (error: unknown) => {
          this.publishingState.set(false);
          if (error instanceof RubricApiError && error.conflict) {
            // what stopped it (published elsewhere, dry run cleared by a save) is on the server: show that
            this.load(rubricId, semver);
            resolve({ kind: 'refused', message: error.message });
          } else {
            resolve({ kind: 'failed', message: error instanceof Error ? error.message : String(error) });
          }
        }
      });
    });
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

/** The version once published: its status and stamps as the service answered; the definition is unchanged. */
function withPublished(version: IRubricVersionDetail, published: IRubricVersionSummary): IRubricVersionDetail {
  return {
    ...version,
    status: published.status,
    checksum: published.checksum ?? version.checksum,
    publishedAt: published.publishedAt,
    publishedBy: published.publishedBy,
    updatedAt: published.updatedAt ?? version.updatedAt,
    updatedBy: published.updatedBy ?? version.updatedBy
  };
}

/**
 * The rubric once a version is published: that version's row updated, and the default version worked out as the
 * service does it (the published version with the highest number), so it stays right without asking again.
 */
function rubricWithPublished(rubric: IRubricDetail, published: IRubricVersionSummary): IRubricDetail {
  const versions = (rubric.versions ?? []).map(row => row.semver === published.semver ? { ...row, ...published } : row);
  const current = rubric.latestPublishedSemver;
  const latestPublishedSemver = current && compareVersions(current, published.semver) > 0 ? current : published.semver;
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
