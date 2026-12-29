import { IRubricDefinition, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { findIssues, mergeIssues, placeServerError, RubricIssue, SERVICE_ERROR_CODE } from '../../rubric-draft';
import { issueOptions } from './checks';
import { isNumericScoring, toDraft } from './scoring';

// Import into draft (V8 mockup): a pasted or uploaded definition replaces what the open draft holds, but the draft
// keeps its own id and version, and nothing is saved until Save draft.

/** The draft after an import: everything from the imported definition except the id and version, which stay. */
export function intoDraft(current: Pick<IRubricDefinition, 'id' | 'semver'>, imported: IRubricDefinition): IRubricDefinition {
  return toDraft({ ...imported, id: current.id, semver: current.semver });
}

/** The imported definition named another rubric or version; the toast says those were not taken. */
export function keptOwnIds(current: Pick<IRubricDefinition, 'id' | 'semver'>, imported: IRubricDefinition): boolean {
  return imported.id !== current.id || imported.semver !== current.semver;
}

/**
 * What would need fixing after loading it: the service's findings (`serverErrors`, from reading it) and the editor's
 * own rules, merged as the issues card merges them, so the popup and the editor agree. The service's findings about
 * the id and version are left out, as those are not taken; a numeric scoring type has no roll-up to ask for.
 */
export function importProblems(draft: IRubricDefinition, settings: IRubricSettings | null | undefined, serverErrors: string[] = []): RubricIssue[] {
  const numeric = isNumericScoring(draft.scoringPolicy?.type, settings);
  const client = findIssues(draft, settings, issueOptions(settings)).filter(issue => !(numeric && issue.field === 'scoringPolicy.rollup'));
  const server = serverErrors.map(error => placeServerError(error, draft)).filter(issue => !NOT_TAKEN.includes(issue.path));
  return mergeIssues(server, client);
}

const NOT_TAKEN = ['id', 'semver'];

/** The service's errors in plain words, without the codes some start with: why text could not be read at all. */
export function readErrors(serverErrors: string[]): string {
  return serverErrors.map(error => error.replace(SERVICE_ERROR_CODE, '')).join('; ');
}
