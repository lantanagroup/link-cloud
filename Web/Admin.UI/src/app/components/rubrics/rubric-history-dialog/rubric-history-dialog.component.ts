import { DatePipe } from '@angular/common';
import { Component, Inject, OnDestroy, OnInit, ViewEncapsulation } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogClose, MatDialogRef } from '@angular/material/dialog';
import { Subscription } from 'rxjs';

import {
  IRubricLifecycleEvent,
  IRubricSummary,
  IRubricVersionSummary,
  RubricLifecycleAction,
  RubricVersionStatus
} from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { SelectComponent, SelectOption } from '../../core/select/select.component';
import { StatusBadgeComponent } from '../rubric-v2-shared/status-badge/status-badge.component';
import { actionLabel, statusLabel } from '../rubric-display';
import { TooltipDirective } from '../../core/tooltip/tooltip.directive';

export interface RubricHistoryDialogData {
  /** Only its id and its versions' statuses are used, so a search result row will do. */
  rubric: Pick<IRubricSummary, 'rubricId'> & { versions?: Pick<IRubricVersionSummary, 'semver' | 'status'>[] };
  /** The version to show first; all versions when absent. */
  semver?: string;
}

const ACTIONS: RubricLifecycleAction[] = ['REGISTERED', 'PUBLISHED', 'RETIRED'];

/** The status each change left its version in: a row says what was true then, not what the version is now. */
export const STATUS_AFTER: Partial<Record<RubricLifecycleAction, RubricVersionStatus>> = { REGISTERED: 'DRAFT', PUBLISHED: 'PUBLISHED', RETIRED: 'RETIRED' };

/**
 * The history shows only versions that still exist: deletions, and every event of a deleted version, are left out.
 * Without the rubric's versions only the deletions themselves can be told apart.
 */
export function withoutDeleted(events: IRubricLifecycleEvent[], versions?: Pick<IRubricVersionSummary, 'semver'>[]): IRubricLifecycleEvent[] {
  const live = versions ? new Set(versions.map(version => version.semver)) : null;
  return events.filter(event => event.action !== 'DELETED' && (!live || live.has(event.semver)));
}

/** The events of one version and of one kind; an empty choice keeps them all. */
export function filterEvents(events: IRubricLifecycleEvent[], semver: string, action: string): IRubricLifecycleEvent[] {
  return events.filter(event => (!semver || event.semver === semver) && (!action || event.action === action));
}

/** "Today" or "Yesterday" for a time on either day, in the viewer's time zone; otherwise null. */
export function dayLabel(iso: string, now = new Date()): string | null {
  const day = new Date(iso).toDateString(), yesterday = new Date(now);
  yesterday.setDate(now.getDate() - 1);
  return day === now.toDateString() ? 'Today' : day === yesterday.toDateString() ? 'Yesterday' : null;
}

/** The popup calls registering a version "Created", as the mockup does; elsewhere it is "Saved as draft". */
export function historyActionLabel(action: RubricLifecycleAction): string {
  return action === 'REGISTERED' ? 'Created' : actionLabel(action);
}

/** The "History of changes" popup: a rubric's lifecycle events, newest first, by version and kind of change. */
@Component({
  selector: 'app-rubric-history-dialog',
  imports: [DatePipe, MatDialogClose, SelectComponent, StatusBadgeComponent, TooltipDirective],
  templateUrl: './rubric-history-dialog.component.html',
  // Styled by styles/rubric-list.scss, loaded once for the application.
  encapsulation: ViewEncapsulation.None
})
export class RubricHistoryDialogComponent implements OnInit, OnDestroy {
  readonly statusAfter = STATUS_AFTER;
  readonly dayLabel = dayLabel;
  readonly historyActionLabel = historyActionLabel;

  events: IRubricLifecycleEvent[] = [];
  loading = true;
  error: string | null = null;
  semver: string;
  action = '';
  /** The filters' choices, set once the history has loaded. */
  versionOptions: SelectOption[] = [{ value: '', label: 'All versions' }];
  actionOptions: SelectOption[] = [{ value: '', label: 'All changes' }];
  /** The checksum just copied, to say so. */
  copied: string | null = null;

  private request?: Subscription;

  constructor(@Inject(MAT_DIALOG_DATA) readonly data: RubricHistoryDialogData, private rubricService: RubricService) {
    this.semver = data.semver ?? '';
  }

  ngOnInit(): void {
    this.request = this.rubricService.getEvents(this.data.rubric.rubricId).subscribe({
      next: events => {
        this.events = withoutDeleted(events, this.data.rubric.versions);
        this.versionOptions = [this.versionOptions[0], ...this.versions.map(semver => {
          const status = this.versionOf(semver)?.status;
          return { value: semver, label: status ? `v${semver} · ${statusLabel(status)}` : `v${semver}` };
        })];
        this.actionOptions = [this.actionOptions[0], ...this.actions.map(action => ({ value: action, label: historyActionLabel(action) }))];
        this.loading = false;
      },
      error: (error: RubricApiError) => {
        this.error = error.message;
        this.loading = false;
      }
    });
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
  }

  get shown(): IRubricLifecycleEvent[] {
    return filterEvents(this.events, this.semver, this.action);
  }

  /** Every version the history mentions, newest first. */
  get versions(): string[] {
    return [...new Set(this.events.map(event => event.semver))]
      .sort((a, b) => b.localeCompare(a, undefined, { numeric: true }));
  }

  get actions(): RubricLifecycleAction[] {
    return ACTIONS.filter(action => this.events.some(event => event.action === action));
  }

  /** The version as the rubric lists it now; undefined when the caller did not pass the rubric's versions. */
  versionOf(semver: string) {
    return this.data.rubric.versions?.find(version => version.semver === semver);
  }

  clearFilters(): void {
    this.semver = '';
    this.action = '';
  }

  copy(checksum: string): void {
    void navigator.clipboard?.writeText(checksum).then(() => this.copied = checksum);
  }
}

/** Opens the "History of changes" popup, as the list and the editor both do, starting on `semver` when given. */
export function openRubricHistory(dialog: MatDialog, rubric: RubricHistoryDialogData['rubric'], semver?: string): MatDialogRef<RubricHistoryDialogComponent> {
  return dialog.open<RubricHistoryDialogComponent, RubricHistoryDialogData>(RubricHistoryDialogComponent, {
    data: { rubric, semver }, width: 'min(1080px, 96vw)', maxWidth: '96vw', autoFocus: 'dialog', ariaLabel: 'History of changes',
    panelClass: 'rubric-history-panel', backdropClass: 'rubric-history-backdrop'
  });
}
