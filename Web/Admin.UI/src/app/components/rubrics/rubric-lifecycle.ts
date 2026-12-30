import {
  IRubricSettings,
  IRubricVersionKey,
  IRubricVersionSummary,
  RubricVersionStatus
} from '../../interfaces/validation/rubric.interface';
import { pipelineUse } from './rubric-display';
import { compareVersions } from './rubric-draft';
import { RUBRIC_V2_TEXT } from './rubric-v2-shared/rubric-v2-text.constants';

// What publishing, retiring and deleting a version do, worked out before the person confirms, so the
// confirmation can say it. The service decides in the end; this is what it will decide, as far as the
// page knows.

export type RubricAction = 'publish' | 'retire' | 'delete';

/** What a version in the status can have done to it: a draft is published or deleted, a published version retired. */
export function actionsFor(status: RubricVersionStatus | null | undefined): RubricAction[] {
  switch (status) {
    case 'DRAFT':
      return ['publish', 'delete'];
    case 'PUBLISHED':
      return ['retire'];
    default:
      return [];
  }
}

const PLAN = RUBRIC_V2_TEXT.plan;

export const ACTION_NAMES: Record<RubricAction, string> = {
  publish: PLAN.publish,
  retire: PLAN.retire,
  delete: PLAN.delete
};

/** The version as the plan needs it: either a row of the rubric's versions or the version page's own. */
export type PlannedVersion =
  Pick<IRubricVersionSummary, 'semver' | 'status' | 'dryRunCompletedAt' | 'dryRunStatus'>;

export interface RubricActionPlan {
  action: RubricAction;
  /** "Publish version 1.1.0?" */
  heading: string;
  /** The word on the button that does it. */
  confirmLabel: string;
  /** What will happen, one statement each. */
  consequences: string[];
  /** What the person should know before going ahead. None of these stops it. */
  warnings: string[];
  /** Why it cannot be done; null when it can. */
  blocked: string | null;
  /** True when what blocks it is a missing dry run, so the page can offer one. */
  needsDryRun: boolean;
  /** What must be typed to go ahead; null when choosing the button is enough. */
  typeToConfirm: string | null;
}

/**
 * What the rules need to know about the rubric: its versions' numbers and statuses, and its active version. A rubric
 * as read has these; so has what the editor builds from the read of one version.
 */
export interface RubricVersionList {
  versions?: IRubricVersionKey[];
  /** The active version: the published one with the highest number. */
  latestPublishedSemver?: string;
}

/** The published version with the highest number, the one the service makes active; undefined when none is published. */
export function latestPublished(versions: readonly IRubricVersionKey[]): string | undefined {
  return versions.filter(version => version.status === 'PUBLISHED').map(version => version.semver)
    .reduce<string | undefined>((best, semver) => best === undefined || compareVersions(semver, best) > 0 ? semver : best, undefined);
}

/**
 * The version that would be active once `semver` is retired: the published one with the highest number among the
 * others, as the service chooses it. Undefined when none would be left.
 */
export function activeAfterRetiring(rubric: RubricVersionList | null | undefined, semver: string): string | undefined {
  return latestPublished((rubric?.versions ?? []).filter(version => version.semver !== semver));
}

/**
 * What doing `action` to `version` would do. `rubric` and `settings` are what the page managed to load;
 * with either missing the plan says less, and never claims what it cannot know.
 */
export function planAction(
  action: RubricAction,
  rubricId: string,
  version: PlannedVersion,
  rubric: RubricVersionList | null,
  settings: IRubricSettings | null,
  enabledCheckCount?: number): RubricActionPlan {

  const plan: RubricActionPlan = {
    action,
    heading: PLAN.heading(ACTION_NAMES[action], version.semver),
    confirmLabel: ACTION_NAMES[action],
    consequences: [],
    warnings: [],
    blocked: null,
    needsDryRun: false,
    typeToConfirm: null
  };
  const use = pipelineUse(settings, rubricId);
  const active = rubric?.latestPublishedSemver;

  switch (action) {
    case 'publish': {
      if (version.status !== 'DRAFT') {
        plan.blocked = PLAN.onlyDraftPublish;
        return plan;
      }
      plan.consequences.push(PLAN.becomesActive(version.semver));
      if (active) {
        plan.consequences.push(PLAN.staysPublished(active));
      }
      plan.consequences.push(PLAN.neverEdited);
      if (use === 'decides') {
        plan.warnings.push(PLAN.publishDecides);
      } else if (use === 'compared') {
        plan.warnings.push(PLAN.publishCompared);
      }
      if (enabledCheckCount === 0) {
        plan.warnings.push(PLAN.noneEnabled);
      }
      if (!version.dryRunCompletedAt) {
        if (settings?.dryRunRequiredForPublish) {
          plan.blocked = PLAN.dryRunRequired;
          plan.needsDryRun = true;
        } else if (settings) {
          plan.warnings.push(PLAN.notDryRun);
        } else {
          plan.warnings.push(PLAN.notDryRunMaybe);
        }
      }
      return plan;
    }

    case 'retire': {
      if (version.status !== 'PUBLISHED') {
        plan.blocked = version.status === 'DRAFT' ? PLAN.draftNotRetired : PLAN.alreadyRetired;
        return plan;
      }
      const next = activeAfterRetiring(rubric, version.semver);
      const noneLeft = !!rubric && !next;
      // The service refuses this one: the pipeline would have no version to validate against.
      if (use === 'decides' && noneLeft) {
        plan.blocked = PLAN.lastForPipeline;
        return plan;
      }
      if (!rubric) {
        plan.consequences.push(PLAN.stopsUsing);
      } else if (version.semver !== active) {
        plan.consequences.push(active
          ? PLAN.staysActive(active)
          : PLAN.stopsUsing);
      } else if (next) {
        plan.consequences.push(PLAN.activeAgain(next));
      } else {
        plan.consequences.push(PLAN.noneLeft);
      }
      plan.consequences.push(PLAN.retiredFinal);
      if (use === 'decides' && !rubric) {
        // With the rubric unread the page cannot tell whether a version would remain; the service can.
        plan.warnings.push(PLAN.retireDecides);
      } else if (use === 'compared' && (noneLeft || !rubric)) {
        // Nothing stops this one: the comparison stops, but the validator that decides carries on.
        plan.warnings.push(noneLeft
          ? PLAN.retireComparedNone
          : PLAN.retireComparedMaybe);
        plan.typeToConfirm = rubricId;
      }
      return plan;
    }

    case 'delete': {
      plan.heading = PLAN.deleteHeading(version.semver);
      if (version.status !== 'DRAFT') {
        plan.blocked = PLAN.onlyDraftDelete;
        return plan;
      }
      plan.consequences.push(PLAN.deleteFinal);
      if (rubric && (rubric.versions ?? []).length <= 1) {
        plan.consequences.push(PLAN.deleteLast);
      } else {
        plan.consequences.push(PLAN.deleteReuse);
      }
      return plan;
    }
  }
}

/** True when deleting the draft would remove the rubric with it. */
export function deletingRemovesRubric(rubric: RubricVersionList | null): boolean {
  return !!rubric && (rubric.versions ?? []).length <= 1;
}
