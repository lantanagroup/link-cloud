import { DecimalPipe, DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, signal, TemplateRef, viewChild } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, of, Subscription, switchMap, tap } from 'rxjs';

import {
  IRubricDefinition,
  IRubricFinding,
  IRubricRunResult,
  IRubricScoreBreakdown,
  IRubricVersionDetail,
  RubricDimension,
  RubricResultStatus
} from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { dimensionLabel, isCheckEnabled, orderedChecks, resultLabel, rollupLabel } from '../rubric-display';
import { readSample } from '../rubric-dry-run/rubric-dry-run.component';
import { isNumericScoring, withNumericDefaults } from '../rubric-edit-v2/state/scoring';
import { SCORING_TYPES, scoresByDimension } from '../scoring-types';
import { loadFonts } from '../rubric-list-v2/rubric-list-v2.component';
import { StatusBadgeComponent } from '../rubric-v2-shared/status-badge/status-badge.component';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { BAD_SAMPLE, GOOD_SAMPLE } from './dry-run-samples';
import { TooltipDirective } from '../../core/tooltip/tooltip.directive';

const DIMENSION_ORDER: RubricDimension[] = ['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY'];
const RANK: Record<RubricResultStatus, number> = { INCONCLUSIVE: -1, ACCEPTABLE: 0, ACCEPTABLE_WITH_INFORMATION: 1, ACCEPTABLE_WITH_WARNINGS: 2, UNACCEPTABLE: 3 };

/** One check of the run, for the Checks table and the score rows. */
export interface CheckRow {
  id: string;
  type: string;
  dimension?: RubricDimension;
  weight: number;
  /** False for a check the version has turned off: it was not run. */
  ran: boolean;
  findings: number;
  status: RubricResultStatus;
  durationMs?: number;
}

/** A row of the score: a dimension (its key) or a check (its id), with its status and, for numeric scoring, its points. */
export interface ScoreRow {
  label: string;
  checks: CheckRow[];
  status: RubricResultStatus;
  counted: boolean;
  weight: number;
  earned: number;
}

/** A dimension of the result table: how many checks it has and its score (numeric) or verdict (status). */
export interface DimensionRow {
  dimension: RubricDimension;
  checks: number;
  /** Numeric: points earned ÷ possible × 100; undefined when none of its checks gave an answer. */
  percent?: number;
  status?: RubricResultStatus;
}

/** How a check came out, which groups it in the Findings table. */
export type CheckOutcome = 'error' | 'warning' | 'success' | 'skipped';

export function checkOutcome(check: CheckRow): CheckOutcome {
  return !check.ran || check.status === 'INCONCLUSIVE' ? 'skipped'
    : check.status === 'UNACCEPTABLE' ? 'error' : check.status === 'ACCEPTABLE_WITH_WARNINGS' ? 'warning' : 'success';
}

/**
 * A check's status. The check scorecard says it; otherwise the worst severity it found decides, as the
 * service scores it: an error is unacceptable, a warning acceptable with warnings, information acceptable with
 * information, nothing found acceptable.
 */
export function checkStatus(id: string, findings: IRubricFinding[], byCheck?: Record<string, RubricResultStatus>): RubricResultStatus {
  if (byCheck?.[id]) {
    return byCheck[id];
  }
  const mine = findings.filter(finding => finding.checkId === id).map(finding => finding.severity);
  return mine.includes('ERROR') ? 'UNACCEPTABLE' : mine.includes('WARNING') ? 'ACCEPTABLE_WITH_WARNINGS'
    : mine.includes('INFORMATION') ? 'ACCEPTABLE_WITH_INFORMATION' : 'ACCEPTABLE';
}

export function checkRows(result: IRubricRunResult, definition?: IRubricDefinition | null): CheckRow[] {
  const findings = result.findings ?? [];
  const durations = result.trace?.checkDurationsMs ?? {};
  const rows = orderedChecks(definition).map(check => ({
    id: check.id,
    type: check.type,
    dimension: check.dimension,
    // the definition carries the service's default weight (withNumericDefaults); without its settings the service's
    // own breakdown gives the weight (withService)
    weight: check.weight ?? 0,
    ran: isCheckEnabled(check),
    findings: findings.filter(finding => finding.checkId === check.id).length,
    status: isCheckEnabled(check) ? checkStatus(check.id, findings, result.score?.byCheck) : 'INCONCLUSIVE' as RubricResultStatus,
    durationMs: durations[check.id]
  }));
  // in the order they ran, then the ones turned off
  const order = Object.keys(durations);
  return [...rows.filter(row => row.ran).sort((a, b) => order.indexOf(a.id) - order.indexOf(b.id)), ...rows.filter(row => !row.ran)];
}

const round = (value: number): number => Math.round(value * 100) / 100;

/**
 * The credit a status earns under numeric scoring; null when it is not counted, or for "with warnings" when the
 * credit is unknown (the service's settings, which give the default, could not be read).
 */
export function creditOf(status: RubricResultStatus, warningCredit?: number | null): number | null {
  return status === 'ACCEPTABLE' || status === 'ACCEPTABLE_WITH_INFORMATION' ? 1 : status === 'ACCEPTABLE_WITH_WARNINGS' ? warningCredit ?? null
    : status === 'UNACCEPTABLE' ? 0 : null;
}

/** The service's own numbers for a row win over the ones worked out here, which only explain them. */
const withService = (row: ScoreRow, entry?: IRubricScoreBreakdown): ScoreRow => !entry ? row : {
  ...row, status: entry.status, counted: entry.earnedWeight != null, earned: entry.earnedWeight ?? 0, weight: entry.weight ?? row.weight
};

/** The rows of the score: a dimension or a check each, with its status and, for numeric scoring, its points. */
export function scoreRows(result: IRubricRunResult, definition: IRubricDefinition | null | undefined, checks: CheckRow[]): ScoreRow[] {
  const policy = definition?.scoringPolicy;
  const type = policy?.type ?? '';
  if (type === SCORING_TYPES.passFail) {
    return [];
  }
  const row = (label: string, members: CheckRow[], status: RubricResultStatus): ScoreRow => {
    const counted = members.filter(check => creditOf(check.status, policy?.warningCredit) !== null);
    return {
      label, checks: members, status, counted: counted.length > 0,
      earned: round(counted.reduce((sum, check) => sum + check.weight * (creditOf(check.status, policy?.warningCredit) ?? 0), 0)),
      weight: counted.reduce((sum, check) => sum + check.weight, 0)
    };
  };
  const ran = checks.filter(check => check.ran);
  return scoresByDimension(type)
    ? DIMENSION_ORDER.filter(dimension => ran.some(check => check.dimension === dimension)).map(dimension => {
      const members = ran.filter(check => check.dimension === dimension);
      const worst = members.map(check => check.status).reduce((a, b) => RANK[b] > RANK[a] ? b : a, 'INCONCLUSIVE' as RubricResultStatus);
      return withService(row(dimension, members, result.score?.byDimension?.[dimension] ?? worst),
        result.score?.breakdown?.find(entry => entry.dimension === dimension));
    })
    : ran.map(check => withService(row(check.id, [check], check.status), result.score?.breakdown?.find(entry => entry.checkId === check.id)));
}

/** All five dimensions, in order, for the result table of the dimension scorecards. */
export function dimensionRows(rows: ScoreRow[], checks: CheckRow[]): DimensionRow[] {
  return DIMENSION_ORDER.map(dimension => {
    const row = rows.find(r => r.label === dimension);
    return {
      dimension, checks: checks.filter(check => check.ran && check.dimension === dimension).length, status: row?.status,
      percent: row?.counted && row.weight ? round(row.earned / row.weight * 100) : undefined
    };
  });
}

const OUTCOMES: CheckOutcome[] = ['error', 'warning', 'success', 'skipped'];

/** Opens the page in a popup that tests these checks, which need not be saved, with the draft's scoring policy. */
export interface CheckTestData {
  /** The draft, holding only the checks to test. */
  definition: IRubricDefinition;
}

/**
 * The V2 dry run page: runs a saved version against a sample, a FHIR resource or Bundle, and shows the result
 * and one table of every check; what a check found opens in a popup. Nothing but the outcome and its time is kept.
 * Opened as a popup with {@link CheckTestData}, it tests checks of the editor instead ($test-checks), and keeps nothing.
 */
@Component({
  selector: 'app-rubric-dry-run-v2',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DecimalPipe, RouterLink, StatusBadgeComponent, TooltipDirective],
  templateUrl: './rubric-dry-run-v2.component.html',
  styleUrl: './rubric-dry-run-v2.component.scss'
})
export class RubricDryRunV2Component {
  private readonly rubrics = inject(RubricService);
  private readonly dialog = inject(MatDialog);
  private readonly document = inject(DOCUMENT);
  private readonly findingsPopup = viewChild.required<TemplateRef<{ check: CheckRow; findings: IRubricFinding[] }>>('findingsPopup');
  private findingsRef?: MatDialogRef<unknown>;
  protected readonly test = inject<CheckTestData | null>(MAT_DIALOG_DATA, { optional: true });
  protected readonly testRef = inject(MatDialogRef, { optional: true });

  protected readonly text = RUBRIC_V2_TEXT.dryRun;
  protected readonly pageSizes = [10, 20, 50];
  protected readonly dimensionLabel = dimensionLabel;
  protected readonly resultLabel = resultLabel;

  protected readonly rubricId = signal('');
  protected readonly semver = signal('');
  protected readonly version = signal<IRubricVersionDetail | null>(null);
  protected readonly loadError = signal<RubricApiError | null>(null);

  protected readonly input = signal(GOOD_SAMPLE);
  protected readonly sampleError = signal<string | null>(null);
  protected readonly running = signal(false);
  protected readonly failure = signal<string | null>(null);
  protected readonly result = signal<IRubricRunResult | null>(null);

  protected readonly query = signal('');
  protected readonly dimensionFilter = signal('');
  protected readonly tab = signal<CheckOutcome | 'all'>('all');
  protected readonly page = signal({ index: 0, size: 20 });

  /** The service's settings (RubricService caches them): the numeric defaults a definition may leave out. */
  private readonly settings = toSignal(this.rubrics.getSettings().pipe(catchError(() => of(null))), { initialValue: null });
  /** The saved version's definition, or under a check test the draft holding the checks to test: what is sent. */
  private readonly given = computed(() => this.test?.definition ?? this.version()?.definition);
  /** The definition as the service scores it: its numeric defaults where it leaves them out. What is shown. */
  protected readonly definition = computed(() => {
    const definition = this.given();
    return definition ? withNumericDefaults(definition, this.settings()) : definition;
  });
  /** The rubric's name on screen: its id. A description runs up to 600 characters over several lines. */
  protected readonly title = computed(() => this.rubricId());
  protected readonly policy = computed(() => this.definition()?.scoringPolicy);
  protected readonly numeric = computed(() => isNumericScoring(this.policy()?.type));
  protected readonly byDimension = computed(() => scoresByDimension(this.policy()?.type));
  protected readonly passFail = computed(() => this.policy()?.type === SCORING_TYPES.passFail);
  protected readonly sampleInfo = computed(() => readSample(this.input()).description ?? '');
  protected readonly sampleSize = computed(() => (this.input().length / 1024).toFixed(1));

  protected readonly checks = computed(() => {
    const result = this.result();
    return result ? checkRows(result, this.definition()) : [];
  });
  protected readonly scoreRows = computed(() => {
    const result = this.result();
    return result ? scoreRows(result, this.definition(), this.checks()) : [];
  });
  protected readonly dimensionRows = computed(() => this.byDimension() ? dimensionRows(this.scoreRows(), this.checks()) : []);
  protected readonly interpretation = computed(() => this.result()?.score?.interpretation ?? this.result()?.status ?? 'INCONCLUSIVE');
  protected readonly rollup = computed(() => rollupLabel(this.policy()?.rollup));
  protected readonly rollupInfo = computed(() => this.text.rollupInfo(this.passFail() ? 'pass-fail' : this.policy()?.rollup, this.byDimension()));
  protected readonly totals = computed(() => {
    const counted = this.scoreRows().filter(row => row.counted);
    // the service's own totals win; the rows' sums only stand in for them
    const score = this.result()?.score;
    return {
      earned: score?.totalEarnedWeight ?? round(counted.reduce((s, r) => s + r.earned, 0)),
      weight: score?.totalWeight ?? counted.reduce((s, r) => s + r.weight, 0)
    };
  });
  protected readonly gauge = computed(() => {
    const thresholds = this.policy()?.thresholds;
    const tick = (percent: number | undefined) => {
      if (percent === undefined) {
        // no threshold to mark: the definition gives none, and the service's settings could not be read
        return null;
      }
      const angle = percent / 100 * 2 * Math.PI - Math.PI / 2;
      return { x1: 80 + 51 * Math.cos(angle), y1: 80 + 51 * Math.sin(angle), x2: 80 + 73 * Math.cos(angle), y2: 80 + 73 * Math.sin(angle) };
    };
    const value = this.result()?.score?.valueInPercentage;
    return {
      value,
      dash: `${(2 * Math.PI * 62 * (value ?? 0) / 100).toFixed(2)} ${(2 * Math.PI * 62).toFixed(2)}`,
      acceptable: tick(thresholds?.acceptable),
      withWarnings: tick(thresholds?.acceptableWithWarnings)
    };
  });

  protected readonly findings = computed(() => this.result()?.findings ?? []);
  protected readonly checkDimensions = computed(() => DIMENSION_ORDER.filter(d => this.checks().some(c => c.dimension === d)));
  protected readonly hasFilter = computed(() => !!(this.query().trim() || this.dimensionFilter()));
  /** The checks the search and the dimension leave, before the outcome tab. */
  private readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.checks().filter(check => (!this.dimensionFilter() || check.dimension === this.dimensionFilter())
      && (!q || [check.id, ...this.findingsOf(check.id).flatMap(f => [f.message, f.location, f.code])].some(s => s?.toLowerCase().includes(q))));
  });
  protected readonly tabs = computed(() => [...OUTCOMES, 'all' as const].map(key => ({
    key, label: this.text.tab[key](key === 'all' ? this.filtered().length : this.filtered().filter(c => checkOutcome(c) === key).length)
  })));
  protected readonly tabChecks = computed(() => this.filtered().filter(check => this.tab() === 'all' || checkOutcome(check) === this.tab()));
  protected readonly shownChecks = computed(() => {
    const page = this.page();
    return this.tabChecks().slice(page.index * page.size, (page.index + 1) * page.size);
  });
  protected readonly pager = computed(() => {
    const total = this.tabChecks().length, { index, size } = this.page();
    return { total, pages: Math.max(1, Math.ceil(total / size)), from: total ? index * size + 1 : 0, to: Math.min((index + 1) * size, total), page: index + 1 };
  });

  private run?: Subscription;

  constructor() {
    loadFonts(this.document);
    inject(DestroyRef).onDestroy(() => this.run?.unsubscribe());
    if (this.test) {
      // a draft may not be saved yet, so there is no version to load
      return;
    }
    inject(ActivatedRoute).paramMap.pipe(
      tap(params => {
        this.rubricId.set(params.get('rubricId') ?? '');
        this.semver.set(params.get('semver') ?? '');
        this.version.set(null);
        this.loadError.set(null);
        this.result.set(null);
        this.run?.unsubscribe();
        this.running.set(false);
      }),
      switchMap(() => this.rubrics.getVersion(this.rubricId(), this.semver()).pipe(
        catchError((error: RubricApiError) => {
          this.loadError.set(error);
          return of(null);
        }))),
      takeUntilDestroyed()
    ).subscribe(version => this.version.set(version));
  }

  protected setInput(value: string): void {
    this.input.set(value);
    this.sampleError.set(null);
  }

  protected tidy(): void {
    try {
      this.setInput(JSON.stringify(JSON.parse(this.input()), null, 2));
    } catch (error) {
      this.sampleError.set(readSample(this.input()).error ?? String(error));
    }
  }

  protected useSample(bad: boolean): void {
    this.setInput(bad ? BAD_SAMPLE : GOOD_SAMPLE);
  }

  protected async onFileChosen(event: Event): Promise<void> {
    const field = event.target as HTMLInputElement;
    const file = field.files?.[0];
    field.value = '';
    if (!file) {
      return;
    }
    if (!/\.json$/i.test(file.name)) {
      this.sampleError.set(this.text.notJson(file.name));
      return;
    }
    try {
      // shortcut: the whole file goes in the box; a many-megabyte Bundle makes it sluggish, hold it aside if that bites
      this.setInput(await file.text());
    } catch {
      this.sampleError.set(this.text.unreadable(file.name));
    }
  }

  protected runDryRun(): void {
    // the definition as written, not the one shown: the service fills in its own defaults
    const version = this.version(), definition = this.given();
    if (this.running() || !definition) {
      return;
    }
    const reading = readSample(this.input());
    if (!reading.sample) {
      this.sampleError.set(reading.error ?? null);
      return;
    }
    this.running.set(true);
    this.failure.set(null);
    const run = this.test || !version
      ? this.rubrics.testChecks(definition.checks ?? [], definition.scoringPolicy, this.input())
      : this.rubrics.dryRun(version.rubricId, version.semver, reading.sample);
    this.run = run.subscribe({
      next: result => {
        this.running.set(false);
        this.result.set(result);
        this.query.set('');
        this.dimensionFilter.set('');
        // open on the worst group that has something in it
        this.setTab(OUTCOMES.slice(0, 2).find(o => this.checks().some(c => checkOutcome(c) === o)) ?? 'all');
        setTimeout(() => this.document.getElementById('rdr-result')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
      },
      error: (error: RubricApiError) => {
        this.running.set(false);
        this.failure.set(error.errors.length ? `${error.message}: ${error.errors.join('; ')}` : error.message);
      }
    });
  }

  protected setQuery(value: string): void {
    this.query.set(value);
    this.firstPage();
  }

  protected setDimension(value: string): void {
    this.dimensionFilter.set(value);
    this.firstPage();
  }

  protected clearFilters(): void {
    this.query.set('');
    this.dimensionFilter.set('');
    this.firstPage();
  }

  protected setTab(tab: CheckOutcome | 'all'): void {
    this.tab.set(tab);
    this.firstPage();
  }

  protected findingsOf(id: string): IRubricFinding[] {
    return this.findings().filter(finding => finding.checkId === id);
  }

  /** What one check found: its messages and locations, in a popup. */
  protected openFindings(check: CheckRow): void {
    this.findingsRef = this.dialog.open(this.findingsPopup(), {
      data: { check, findings: this.findingsOf(check.id) }, width: '920px', maxWidth: '92vw', ariaLabel: this.text.findingsFor(check.id),
      panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
    });
  }

  protected closeFindings(): void {
    this.findingsRef?.close();
  }

  /** Numeric scoring: the share of its weight a check earned, and the hover text that works it out. */
  protected scoreOf(check: CheckRow): { value: string; tip: string } {
    const credit = check.ran ? creditOf(check.status, this.policy()?.warningCredit) : null;
    if (credit === null) {
      return { value: '—', tip: check.ran ? this.text.scoreInconclusive : this.text.notRun };
    }
    return { value: `${round(credit * 100)}%`, tip: this.text.scoreTip(resultLabel(check.status), check.weight, credit, round(check.weight * credit)) };
  }

  protected outcomeOf = checkOutcome;

  protected timeOf(ms?: number): string {
    return ms === undefined ? '—' : ms < 0.1 ? '<0.1 ms' : ms < 10 ? `${ms.toFixed(1)} ms` : `${Math.round(ms)} ms`;
  }

  private firstPage(): void {
    this.page.update(page => ({ ...page, index: 0 }));
  }
}
