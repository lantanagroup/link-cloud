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
import { cleanDefinition, findIssues, placeServerError, RubricIssue } from '../../rubric-draft';
import { editorMenuSections } from '../../rubric-v2-shared/rubric-v2-actions';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
import { definitionKey, isNumericScoring, numericProblems, toDraft } from './scoring';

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

/** How a check with the service ended. */
export type ValidateOutcome =
  | { kind: 'valid' }
  | { kind: 'invalid'; count: number }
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
  private readonly loads = signal(0);
  /** Goes up on every load, so the cards can drop what they hold open when a version is (re)loaded. */
  readonly loadId = this.loads.asReadonly();
  private saveRequest?: Subscription;
  private validateRequest?: Subscription;
  private readonly validatingState = signal(false);
  /** A check with the service ($validate) is in flight. */
  readonly validating = this.validatingState.asReadonly();
  /**
   * What the service last found wrong, with the key of the draft it looked at. Shown only while the draft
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
  /** The service's own findings for the draft as it is now; empty once the draft has changed since. */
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
  readonly heading = computed(() => this.draft()?.title?.trim() || this.version()?.rubricId || '');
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
    return status ? editorMenuSections({ status, versionCount: this.versionCount() }) : [];
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.request?.unsubscribe();
      this.saveRequest?.unsubscribe();
      this.validateRequest?.unsubscribe();
    });
  }

  /** Loads a version, its rubric and the service settings together. A newer call cancels an older one. */
  load(rubricId: string, semver: string): void {
    this.last = { rubricId, semver };
    this.request?.unsubscribe();
    this.saveRequest?.unsubscribe();
    this.validateRequest?.unsubscribe();
    this.savingState.set(false);
    this.validatingState.set(false);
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
    const sent = cleanDefinition(draft);
    const sentKey = definitionKey(draft);
    this.savingState.set(true);
    return new Promise(resolve => {
      this.saveRequest = this.api.saveDraft(sent, force ? null : version.checksum).subscribe({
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
   * Checks the working copy with the service's rules, without saving it. What it finds is shown on the fields
   * for as long as the draft stays as it was checked; an answer for a draft that has since changed is kept
   * against the draft it was about, so it is never shown on another.
   */
  validate(): Promise<ValidateOutcome> {
    const draft = this.draft();
    const key = this.draftKey();
    if (!draft || key === null || this.readOnly()) {
      return Promise.resolve({ kind: 'failed', message: 'There is nothing to check.' });
    }
    const sent = cleanDefinition(draft);
    this.validateRequest?.unsubscribe();
    this.validatingState.set(true);
    return new Promise(resolve => {
      this.validateRequest = this.api.validate(sent).subscribe({
        next: result => {
          this.validatingState.set(false);
          const issues = result.valid ? NO_ISSUES : result.errors.map(text => placeServerError(text, sent));
          this.serverCheck.set({ key, issues });
          resolve(issues.length ? { kind: 'invalid', count: issues.length } : { kind: 'valid' });
        },
        error: (error: unknown) => {
          this.validatingState.set(false);
          resolve({ kind: 'failed', message: error instanceof Error ? error.message : String(error) });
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
