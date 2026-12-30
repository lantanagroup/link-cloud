import { Component, EventEmitter, Input, Output } from '@angular/core';
import { MatTooltipModule } from '@angular/material/tooltip';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faTriangleExclamation } from '@fortawesome/free-solid-svg-icons';

/**
 * The report-level critical reporting issues indicator (LEGLINK-1236): shown while one or more of a
 * report's patients have a Failed Reporting Status, and gone once none has.
 *
 * It says the report needs a look. It does not replace the report's own status, which stays beside it.
 * Styled from styles/patient-reporting-status.scss, so the grids that show it carry no copy.
 */
@Component({
  selector: 'app-critical-reporting-issues',
  imports: [FontAwesomeModule, MatTooltipModule],
  host: { style: 'display: block;' },
  template: `
    @if (hasIssues) {
      <button type="button" class="critical-reporting-issues" data-testid="critical-reporting-issues"
              [attr.aria-label]="description" [matTooltip]="description" (click)="viewDetails.emit()">
        <fa-icon [icon]="faTriangleExclamation"></fa-icon>
        {{ label }}
      </button>
    }
  `
})
export class CriticalReportingIssuesComponent {
  faTriangleExclamation = faTriangleExclamation;

  /** How many of the report's patients failed. Null or absent means it was not counted, and shows nothing. */
  @Input() failedPatientCount: number | null | undefined;
  /** What activating the indicator does, said after the count. */
  @Input() actionHint = 'View the errors.';
  @Output() viewDetails = new EventEmitter<void>();

  get hasIssues(): boolean {
    return (this.failedPatientCount ?? 0) > 0;
  }

  get label(): string {
    return this.failedPatientCount === 1 ? '1 failed patient' : `${this.failedPatientCount} failed patients`;
  }

  get description(): string {
    return `Critical reporting issues: ${this.label}. ${this.actionHint}`;
  }
}
