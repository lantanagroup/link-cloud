import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectorRef, Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { RubricService } from '../../../services/gateway/validation/rubric.service';
import { RubricChange } from '../rubric-compare';
import { IRubricVersionSummary } from '../../../interfaces/validation/rubric.interface';
import { RubricCompareComponent } from '../rubric-compare/rubric-compare.component';
import { dimensionLabel, severityLabel, statusLabel } from '../rubric-display';
import { loadFonts } from '../rubric-list-v2/rubric-list-v2.component';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { TooltipDirective } from '../../core/tooltip/tooltip.directive';

const TEXT = RUBRIC_V2_TEXT.compare;
const LABEL = TEXT.fieldLabels;

/** Settings whose value is a comma-separated list: shown as tokens, the added and removed ones marked. */
const FIELD = RUBRIC_V2_TEXT.labels.compareFields;
const LIST_SETTINGS = [FIELD.dimensions, FIELD.resourceTypes, FIELD.workflowTags].map(key => LABEL[key]);

/** The order of the rubric's settings, and of what changed in a check; anything else follows. */
const SETTING_ORDER = [FIELD.description, FIELD.owner, FIELD.dimensions, FIELD.resourceTypes, FIELD.workflowTags, FIELD.scoring,
  FIELD.acceptable, FIELD.withWarnings, FIELD.warningCredit].map(key => LABEL[key]);
const CHECK_ORDER = [FIELD.type, FIELD.dimension, FIELD.severity, FIELD.weight, FIELD.enabled].map(key => LABEL[key]);

/** The changes as this page shows them: relabelled, then in the given order (the rest keep theirs, after). */
export function displayChanges(changes: RubricChange[], order: string[]): RubricChange[] {
  const rank = (label: string) => order.includes(label) ? order.indexOf(label) : order.length;
  return changes.map(c => ({ ...c, label: LABEL[c.label] ?? c.label }))
    .map((c, i) => ({ c, i })).sort((a, b) => rank(a.c.label) - rank(b.c.label) || a.i - b.i).map(x => x.c);
}

/** One token of a list setting, and whether only this side has it. */
export interface ListToken {
  value: string;
  only: boolean;
}

/** The tokens of one side of a list setting: `mine` is the side shown, `other` the side compared with. */
export function listTokens(mine: string, other: string): ListToken[] {
  const split = (text: string) => text ? text.split(', ') : [];
  const theirs = split(other);
  return split(mine).map(value => ({ value, only: !theirs.includes(value) }));
}

/**
 * The V2 compare page (V8 mockup): pick two versions, see a summary of what differs as pills that jump to
 * each part, then the settings, the checks added, removed and changed, and the unchanged ones on request.
 * Loading, the choice of versions and the comparison are the V1 page's; only the look is new.
 */
@Component({
  selector: 'app-rubric-compare-v2',
  imports: [FormsModule, NgTemplateOutlet, RouterLink, TooltipDirective],
  templateUrl: './rubric-compare-v2.component.html',
  styleUrl: './rubric-compare-v2.component.scss'
})
export class RubricCompareV2Component extends RubricCompareComponent {
  private readonly doc = inject(DOCUMENT);

  readonly dimensionLabel = dimensionLabel;
  readonly severityLabel = severityLabel;
  readonly listTokens = listTokens;
  protected readonly text = TEXT;
  protected readonly dash = RUBRIC_V2_TEXT.none;

  showUnchanged = false;
  readonly settingOrder = SETTING_ORDER;
  readonly checkOrder = CHECK_ORDER;
  readonly displayChanges = displayChanges;

  /** "v1.0.2 · Draft", as the mockup's version pickers say it. */
  optionLabel(version: IRubricVersionSummary): string {
    return TEXT.option(version.semver, statusLabel(version.status));
  }

  constructor() {
    super(inject(ActivatedRoute), inject(Router), inject(RubricService), inject(ChangeDetectorRef));
    loadFonts(this.doc);
  }

  get title(): string {
    return this.rubric?.description || this.rubricId;
  }

  isList(change: RubricChange): boolean {
    return LIST_SETTINGS.includes(change.label);
  }


  /** A summary pill was clicked: open the unchanged checks if that is where it goes, then bring the part into view. */
  jump(id: string): void {
    if (id === 'cmp-same') {
      this.showUnchanged = true;
    }
    setTimeout(() => this.doc.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

}
