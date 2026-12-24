import { DecimalPipe, DOCUMENT, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, of, Subscription, switchMap, tap } from 'rxjs';

import {
  IRubricDefinition,
  IRubricFinding,
  IRubricRunResult,
  IRubricScoreBreakdown,
  IRubricVersionDetail,
  RubricDimension,
  RubricResultStatus,
  RubricSeverity
} from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { checkTypeLabel, dimensionLabel, isCheckEnabled, orderedChecks, resultLabel, rollupLabel, severityLabel } from '../rubric-display';
import { readSample } from '../rubric-dry-run/rubric-dry-run.component';
import { isNumericScoring, NUMERIC_DEFAULTS } from '../rubric-edit-v2/state/scoring';
import { SCORING_TYPES, scoresByDimension } from '../scoring-types';
import { loadFonts } from '../rubric-list-v2/rubric-list-v2.component';
import { StatusBadgeComponent } from '../rubric-v2-shared/status-badge/status-badge.component';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { BAD_SAMPLE, GOOD_SAMPLE } from './dry-run-samples';

const DIMENSION_ORDER: RubricDimension[] = ['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY'];
const RANK: Record<RubricResultStatus, number> = { INCONCLUSIVE: -1, ACCEPTABLE: 0, ACCEPTABLE_WITH_WARNINGS: 1, UNACCEPTABLE: 2 };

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

/** A row of the score: a dimension or a check, with its status, and for numeric scoring its points. */
export interface ScoreRow {
  label: string;
  checks: CheckRow[];
  status: RubricResultStatus;
  counted: boolean;
  weight: number;
  earned: number;
  /** Numeric only: "a (3 × 1) + b (2 × 0.5) = 4 points". */
  formula?: string;
}

/**
 * A check's status. The check scorecard says it; otherwise the worst severity it found decides, as the
 * service scores it: an error is unacceptable, a warning acceptable with warnings, nothing found acceptable.
 */
export function checkStatus(id: string, findings: IRubricFinding[], byCheck?: Record<string, RubricResultStatus>): RubricResultStatus {
  if (byCheck?.[id]) {
    return byCheck[id];
  }
  const mine = findings.filter(finding => finding.checkId === id).map(finding => finding.severity);
  return mine.includes('ERROR') ? 'UNACCEPTABLE' : mine.includes('WARNING') ? 'ACCEPTABLE_WITH_WARNINGS' : 'ACCEPTABLE';
}

export function checkRows(result: IRubricRunResult, definition?: IRubricDefinition | null): CheckRow[] {
  const findings = result.findings ?? [];
  const durations = result.trace?.checkDurationsMs ?? {};
  const rows = orderedChecks(definition).map(check => ({
    id: check.id,
    type: check.type,
    dimension: check.dimension,
    weight: check.weight ?? 1,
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

/** The service's own numbers for a row win over the ones worked out here, which only explain them. */
const withService = (row: ScoreRow, entry?: IRubricScoreBreakdown): ScoreRow => !entry ? row : {
  ...row, status: entry.status, counted: entry.earned != null, earned: entry.earned ?? 0, weight: entry.weight ?? row.weight
};

/** The rows of the score. Numeric scoring gets points and a formula; the others a status per dimension or check. */
export function scoreRows(result: IRubricRunResult, definition: IRubricDefinition | null | undefined, checks: CheckRow[]): ScoreRow[] {
  const policy = definition?.scoringPolicy;
  const type = policy?.type ?? '';
  if (type === SCORING_TYPES.passFail) {
    return [];
  }
  const numeric = isNumericScoring(type);
  const credit = (status: RubricResultStatus): number | null => status === 'ACCEPTABLE' ? 1
    : status === 'ACCEPTABLE_WITH_WARNINGS' ? policy?.warningCredit ?? NUMERIC_DEFAULTS.warningCredit
      : status === 'UNACCEPTABLE' ? 0 : null;
  const row = (label: string, members: CheckRow[], status: RubricResultStatus): ScoreRow => {
    const counted = members.filter(check => credit(check.status) !== null);
    const earned = round(counted.reduce((sum, check) => sum + check.weight * (credit(check.status) ?? 0), 0));
    return {
      label, checks: members, status, counted: counted.length > 0, earned,
      weight: counted.reduce((sum, check) => sum + check.weight, 0),
      formula: !numeric ? undefined : !counted.length ? RUBRIC_V2_TEXT.dryRun.inconclusiveNote
        : counted.map(check => `${check.id} (${check.weight} × ${credit(check.status)})`).join(' + ') + ` = ${RUBRIC_V2_TEXT.dryRun.points(earned)}`
    };
  };
  const ran = checks.filter(check => check.ran);
  const byDimension = scoresByDimension(type);
  const rows = byDimension
    ? DIMENSION_ORDER.filter(dimension => ran.some(check => check.dimension === dimension)).map(dimension => {
      const members = ran.filter(check => check.dimension === dimension);
      const worst = members.map(check => check.status).reduce((a, b) => RANK[b] > RANK[a] ? b : a, 'INCONCLUSIVE' as RubricResultStatus);
      return withService(row(dimensionLabel(dimension), members, result.score?.byDimension?.[dimension] ?? worst),
        result.score?.breakdown?.find(entry => entry.dimension === dimension));
    })
    : ran.map(check => withService(row(check.id, [check], check.status), result.score?.breakdown?.find(entry => entry.checkId === check.id)));
  // biggest loss first, inconclusive last, as the service sorts its breakdown
  return rows.sort((a, b) => Number(b.counted) - Number(a.counted)
    || (numeric ? (b.weight - b.earned) - (a.weight - a.earned) : RANK[b.status] - RANK[a.status])
    || a.label.localeCompare(b.label));
}

type CheckTab = 'all' | 'fail' | 'pass' | 'skipped';

/**
 * The V2 dry run page (V8 mockup): runs a saved version against a sample, a FHIR resource or Bundle, and
 * shows the score, the findings and every check. Nothing but the outcome and its time is kept, on the version.
 */
@Component({
  selector: 'app-rubric-dry-run-v2',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DecimalPipe, NgTemplateOutlet, RouterLink, StatusBadgeComponent],
  templateUrl: './rubric-dry-run-v2.component.html',
  styleUrl: './rubric-dry-run-v2.component.scss'
})
export class RubricDryRunV2Component {
  private readonly rubrics = inject(RubricService);
  private readonly document = inject(DOCUMENT);

  protected readonly text = RUBRIC_V2_TEXT.dryRun;
  protected readonly severities: RubricSeverity[] = ['ERROR', 'WARNING', 'INFORMATION'];
  protected readonly pageSizes = [10, 20, 50];
  protected readonly dimensionLabel = dimensionLabel;
  protected readonly severityLabel = severityLabel;
  protected readonly resultLabel = resultLabel;
  protected readonly checkTypeLabel = checkTypeLabel;

  protected readonly rubricId = signal('');
  protected readonly semver = signal('');
  protected readonly version = signal<IRubricVersionDetail | null>(null);
  protected readonly loadError = signal<RubricApiError | null>(null);

  protected readonly input = signal(GOOD_SAMPLE);
  protected readonly sampleError = signal<string | null>(null);
  protected readonly running = signal(false);
  protected readonly failure = signal<string | null>(null);
  protected readonly result = signal<IRubricRunResult | null>(null);

  protected readonly checkFilter = signal('');
  protected readonly severityFilter = signal('');
  protected readonly dimensionFilter = signal('');
  protected readonly findingsPage = signal({ index: 0, size: 20 });
  protected readonly tab = signal<CheckTab>('all');
  protected readonly checksPage = signal({ index: 0, size: 20 });

  protected readonly title = computed(() => this.version()?.definition?.title || this.rubricId());
  protected readonly policy = computed(() => this.version()?.definition?.scoringPolicy);
  protected readonly numeric = computed(() => isNumericScoring(this.policy()?.type));
  protected readonly byDimension = computed(() => scoresByDimension(this.policy()?.type));
  protected readonly sampleInfo = computed(() => readSample(this.input()).description ?? '');
  protected readonly sampleSize = computed(() => (this.input().length / 1024).toFixed(1));

  protected readonly checks = computed(() => {
    const result = this.result();
    return result ? checkRows(result, this.version()?.definition) : [];
  });
  protected readonly scoreRows = computed(() => {
    const result = this.result();
    return result ? scoreRows(result, this.version()?.definition, this.checks()) : [];
  });
  protected readonly interpretation = computed(() => this.result()?.score?.interpretation ?? this.result()?.status ?? 'INCONCLUSIVE');
  protected readonly rollup = computed(() => rollupLabel(this.policy()?.rollup));
  protected readonly totals = computed(() => {
    const counted = this.scoreRows().filter(row => row.counted);
    return { earned: round(counted.reduce((s, r) => s + r.earned, 0)), weight: counted.reduce((s, r) => s + r.weight, 0) };
  });
  protected readonly gauge = computed(() => {
    const thresholds = this.policy()?.thresholds;
    const tick = (percent: number) => {
      const angle = percent / 100 * 2 * Math.PI - Math.PI / 2;
      return { x1: 80 + 51 * Math.cos(angle), y1: 80 + 51 * Math.sin(angle), x2: 80 + 73 * Math.cos(angle), y2: 80 + 73 * Math.sin(angle) };
    };
    const value = this.result()?.score?.value;
    return {
      value,
      dash: `${(2 * Math.PI * 62 * (value ?? 0) / 100).toFixed(2)} ${(2 * Math.PI * 62).toFixed(2)}`,
      acceptable: tick(thresholds?.acceptable ?? NUMERIC_DEFAULTS.acceptable),
      withWarnings: tick(thresholds?.acceptableWithWarnings ?? NUMERIC_DEFAULTS.acceptableWithWarnings)
    };
  });

  protected readonly findings = computed(() => this.result()?.findings ?? []);
  protected readonly findingChecks = computed(() => [...new Set(this.findings().map(finding => finding.checkId))]);
  protected readonly findingDimensions = computed(() => DIMENSION_ORDER.filter(d => this.findings().some(f => f.dimension === d)));
  protected readonly findingSeverities = computed(() => this.severities.filter(s => this.findings().some(f => f.severity === s)));
  protected readonly hasFilter = computed(() => !!(this.checkFilter() || this.severityFilter() || this.dimensionFilter()));
  protected readonly matching = computed(() => this.findings().filter(finding =>
    (!this.checkFilter() || finding.checkId === this.checkFilter())
    && (!this.severityFilter() || finding.severity === this.severityFilter())
    && (!this.dimensionFilter() || finding.dimension === this.dimensionFilter())));
  protected readonly shownFindings = computed(() => this.slice(this.matching(), this.findingsPage()));

  protected readonly tabs = computed(() => {
    const checks = this.checks();
    const count = (tab: CheckTab) => checks.filter(check => this.inTab(check, tab)).length;
    return ([['all', this.text.tabAll], ['fail', this.text.tabFail], ['pass', this.text.tabPass], ['skipped', this.text.tabSkipped]] as const)
      .map(([key, label]) => ({ key, label: label(count(key)) }));
  });
  protected readonly tabChecks = computed(() => this.checks().filter(check => this.inTab(check, this.tab())));
  protected readonly shownChecks = computed(() => this.slice(this.tabChecks(), this.checksPage()));

  private run?: Subscription;

  constructor() {
    loadFonts(this.document);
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
    inject(DestroyRef).onDestroy(() => this.run?.unsubscribe());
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
    const version = this.version();
    if (this.running() || !version) {
      return;
    }
    const reading = readSample(this.input());
    if (!reading.sample) {
      this.sampleError.set(reading.error ?? null);
      return;
    }
    this.running.set(true);
    this.failure.set(null);
    this.run = this.rubrics.dryRun(version.rubricId, version.semver, reading.sample).subscribe({
      next: result => {
        this.running.set(false);
        this.result.set(result);
        this.clearFilters();
        this.tab.set('all');
        this.checksPage.update(page => ({ ...page, index: 0 }));
        setTimeout(() => this.document.getElementById('rdr-result')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
      },
      error: (error: RubricApiError) => {
        this.running.set(false);
        this.failure.set(error.errors.length ? `${error.message}: ${error.errors.join('; ')}` : error.message);
      }
    });
  }

  protected setFilter(filter: 'check' | 'severity' | 'dimension', value: string): void {
    ({ check: this.checkFilter, severity: this.severityFilter, dimension: this.dimensionFilter })[filter].set(value);
    this.findingsPage.update(page => ({ ...page, index: 0 }));
  }

  protected clearFilters(): void {
    this.checkFilter.set('');
    this.severityFilter.set('');
    this.dimensionFilter.set('');
    this.findingsPage.update(page => ({ ...page, index: 0 }));
  }

  protected setTab(tab: CheckTab): void {
    this.tab.set(tab);
    this.checksPage.update(page => ({ ...page, index: 0 }));
  }

  /** From the Checks table to what one check found. */
  protected showFindingsOf(id: string): void {
    this.clearFilters();
    this.checkFilter.set(id);
    this.document.getElementById('rdr-findings')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected pager(total: number, page: { index: number; size: number }) {
    const pages = Math.max(1, Math.ceil(total / page.size));
    const from = total ? page.index * page.size + 1 : 0;
    return { pages, from, to: Math.min((page.index + 1) * page.size, total), page: page.index + 1 };
  }

  protected timeOf(ms?: number): string {
    return ms === undefined ? '—' : ms < 0.1 ? '<0.1 ms' : ms < 10 ? `${ms.toFixed(1)} ms` : `${Math.round(ms)} ms`;
  }

  private inTab(check: CheckRow, tab: CheckTab): boolean {
    return tab === 'all' || (tab === 'skipped' ? !check.ran : check.ran && (tab === 'fail') === check.findings > 0);
  }

  private slice<T>(list: T[], page: { index: number; size: number }): T[] {
    return list.slice(page.index * page.size, (page.index + 1) * page.size);
  }
}
