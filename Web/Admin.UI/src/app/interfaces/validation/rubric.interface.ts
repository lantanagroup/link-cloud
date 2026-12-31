// The Validation service's rubric registry (api/validation/rubrics), as it serializes it.

export type RubricVersionStatus = 'DRAFT' | 'PUBLISHED' | 'RETIRED';
export type RubricResultStatus = 'ACCEPTABLE' | 'ACCEPTABLE_WITH_INFORMATION' | 'ACCEPTABLE_WITH_WARNINGS' | 'UNACCEPTABLE' | 'INCONCLUSIVE';
export type RubricDimension = 'CONFORMANCE' | 'TERMINOLOGY' | 'COMPLETENESS' | 'PLAUSIBILITY' | 'CURRENCY';
export type RubricCheckType =
  'FHIR_CONFORMANCE' | 'TERMINOLOGY' | 'FHIRPATH' | 'VALUESET' | 'PLAUSIBILITY' | 'COMPLETENESS' | 'CURRENCY' | 'CUSTOM';
export type RubricSeverity = 'ERROR' | 'WARNING' | 'INFORMATION';
export type RubricLifecycleAction = 'REGISTERED' | 'PUBLISHED' | 'RETIRED' | 'DELETED';

/** The envelope every rubric endpoint answers with. `data` is absent on an error, `errors` on a success. */
export interface IRubricApiResponse<T> {
  status: number;
  message: string;
  timestamp: string;
  data?: T;
  errors?: string[];
}

/** One page of a list. `page` is zero-based. */
export interface IRubricPage<T> {
  content: T[];
  page: number;
  size: number;
  totalElements: number;
  totalPages: number;
}

export interface IRubricScoringPolicy {
  /** A slug such as `piqi-dimension-status`; the known ones are in components/rubrics/scoring-types.ts. */
  type: string;
  /** A slug such as `worst-of`. Absent for `piqi-pass-fail`. */
  rollup?: string;
  /**
   * Numeric scoring only (`piqi-dimension-score`, `piqi-check-score`): the lowest 0-100 score for each outcome. Absent means the service's
   * defaults, 90 and 70.
   */
  thresholds?: { acceptable: number; acceptableWithWarnings: number };
  /** Numeric scoring only: the share of a check's weight earned with warnings, 0 to 1, at most 2 decimals. Absent means 0.5. */
  warningCredit?: number | null;
}

export interface IRubricApplicableContext {
  fhirResources?: string[];
  workflowTags?: string[];
}

export interface IRubricVersionSummary {
  rubricVersionId: number;
  rubricId: string;
  semver: string;
  status: RubricVersionStatus;
  checksum: string;
  dimensions?: RubricDimension[];
  applicableContext?: IRubricApplicableContext;
  scoringPolicy?: IRubricScoringPolicy;
  createdAt?: string;
  createdBy?: string;
  publishedAt?: string;
  publishedBy?: string;
  retiredAt?: string;
  retiredBy?: string;
  /** When and by whom the definition last changed; a save that changes nothing leaves them. */
  updatedAt?: string;
  updatedBy?: string;
  /** The version's own description and owner, from its definition; rubricDescription and rubricOwner are the rubric's. */
  description?: string;
  owner?: string;
  rubricDescription?: string;
  rubricOwner?: string;
  /** For a retired version: whether it was a draft or published when it was retired. */
  retiredFrom?: RubricVersionStatus;
  dryRunCompletedAt?: string;
  dryRunStatus?: RubricResultStatus;
  /** How many checks the version has. Present where versions are listed. */
  checkCount?: number;
}

/** A rubric in the list. Its versions are newest first. */
export interface IRubricSummary {
  rubricId: string;
  description?: string;
  owner?: string;
  versions?: IRubricVersionSummary[];
  createdAt?: string;
  updatedAt?: string;
}

/** The body of POST /rubrics/$search. Every field is optional; status and dimension match any of their values. */
export interface IRubricSearchRequest {
  status?: RubricVersionStatus[];
  dimension?: RubricDimension[];
  /** Versions whose own owner is any of these, case ignored, as $rubric-owners lists them. */
  owner?: string[];
  /** True to also keep the versions without an owner. */
  noOwner?: boolean;
  /** Text in the rubric's id or owner, or a version's own owner. Descriptions are not searched. */
  search?: string;
  /** Zero-based. */
  page?: number;
  size?: number;
  /** `field,dir`, the field a sortable list column's name (rubricId, updatedAt); default updatedAt,desc. */
  sort?: string;
}

/** A version in a search result: only the versions matching every filter are listed. */
export interface IRubricSearchVersion {
  rubricVersionId: number;
  semver: string;
  status: RubricVersionStatus;
  description?: string;
  owner?: string;
  dimensions?: RubricDimension[];
  updatedAt?: string;
  /** For a retired version, the status it was retired from. */
  retiredFrom?: RubricVersionStatus;
}

export interface IRubricSearchResult {
  rubricId: string;
  rubricDescription?: string;
  rubricOwner?: string;
  versions: IRubricSearchVersion[];
  createdAt?: string;
  /** The newest update among the versions listed. */
  updatedAt?: string;
}

export interface IRubricSearchPage extends IRubricPage<IRubricSearchResult> {
  /** Versions in each status across every rubric, whatever the filters. */
  statusCounts: Partial<Record<RubricVersionStatus, number>>;
}

/** A rubric that can be copied, with the versions to copy from. */
export interface IRubricCopySource {
  rubricId: string;
  versions: { semver: string; description?: string }[];
}

export interface IRubricDetail extends IRubricSummary {
  /**
   * The default version: the published one with the highest version number, used by runs that don't name a version.
   * Runs that name another published version still use that one. Absent when none is published.
   */
  latestPublishedSemver?: string;
}

export interface IRubricCheck {
  id: string;
  type: RubricCheckType;
  /** Absent on the child of a combined value-set check, which takes its parent's. */
  dimension?: RubricDimension;
  severityOverride?: RubricSeverity;
  ordinal?: number;
  /** Absent means enabled. */
  enabled?: boolean;
  /** Numeric scoring only, top-level checks: the check's share of the score, a whole number 1 to 100. Absent means 1. */
  weight?: number;
  parameters?: IRubricCheckParameters;
}

/** The settings of a check. Which keys are present depends on the check's type. */
export interface IRubricCheckParameters {
  // FHIR_CONFORMANCE
  profiles?: string[];
  // FHIRPATH, COMPLETENESS, PLAUSIBILITY, CURRENCY
  expression?: string;
  // TERMINOLOGY
  validateCodings?: boolean;
  valueSetWhitelistRegex?: string;
  // VALUESET, single
  path?: string;
  valueSet?: string;
  system?: string;
  // VALUESET, combined
  matchMode?: 'ANY' | 'ALL';
  checks?: IRubricCheck[];
  // CUSTOM: the plug-in to run, by id; path, min and max are read by plug-ins that need them
  customCheckId?: string;
  className?: string;
  min?: number;
  max?: number;
  // shared
  failureMessage?: string;
  code?: string;
  [key: string]: unknown;
}

/** What a version was registered with, and what registering a version accepts. */
export interface IRubricDefinition {
  id: string;
  semver: string;
  description?: string;
  owner?: string;
  dimensions: RubricDimension[];
  applicableContext?: IRubricApplicableContext;
  scoringPolicy: IRubricScoringPolicy;
  checks: IRubricCheck[];
}

export interface IRubricVersionDetail {
  rubricVersionId: number;
  rubricId: string;
  semver: string;
  status: RubricVersionStatus;
  checksum: string;
  definition?: IRubricDefinition;
  createdAt?: string;
  createdBy?: string;
  publishedAt?: string;
  publishedBy?: string;
  retiredAt?: string;
  retiredBy?: string;
  /** When and by whom the definition last changed; a save that changes nothing leaves them. */
  updatedAt?: string;
  updatedBy?: string;
  /** The version's own description and owner, from its definition; rubricDescription and rubricOwner are the rubric's. */
  description?: string;
  owner?: string;
  rubricDescription?: string;
  rubricOwner?: string;
  /** For a retired version: whether it was a draft or published when it was retired. */
  retiredFrom?: RubricVersionStatus;
  dryRunCompletedAt?: string;
  dryRunStatus?: RubricResultStatus;
  /** Every version of the rubric, this one included, newest first. Only on the read of one version. */
  rubricVersions?: IRubricVersionKey[];
}

/** A version's number and status, as the read of one version lists its rubric's versions. */
export interface IRubricVersionKey {
  semver: string;
  status: RubricVersionStatus;
}

export interface IRubricLifecycleEvent {
  eventId: string;
  semver: string;
  action: RubricLifecycleAction;
  actor?: string;
  checksum?: string;
  occurredAt: string;
}

/** A check type as the service describes it. */
export interface IRubricCheckTypeSetting {
  type: RubricCheckType;
  /** The dimension a check of this type must use; absent when it may use any the rubric declares. */
  dimension?: RubricDimension | null;
  /** The parameter keys a check of this type accepts. */
  parameters: string[];
  /** False for a type the engine defines but cannot run yet. */
  supported: boolean;
  /** The name a person sees for the type, e.g. "Value set". */
  label?: string;
  /** One sentence on what a check of the type does. */
  description?: string;
}

/** A dimension as the settings describe it. */
export interface IRubricDimensionSetting {
  code: RubricDimension;
  label: string;
  description?: string;
}

/** A column of the rubric list, in display order. */
export interface IRubricListColumnSetting {
  /** The field the column shows, as the list response names it; for a sortable column also its sort field. */
  name: string;
  label: string;
  isFilterable: boolean;
  isSortable: boolean;
  /** True when the user may hide it. */
  isOptional: boolean;
  /** Whether the list starts with it shown; taken as true when the service does not say. */
  isDefaultSelected?: boolean;
}

export interface IRubricScoringPolicySetting {
  type: string;
  /** True when a roll-up must be given; false when it must be absent. */
  rollupRequired: boolean;
  /** True for a type scored 0-100: thresholds, warning credit and check weights apply only to it. */
  isNumeric?: boolean;
}

/** How the service treats rubrics: its limits, the values it accepts, and what changes what an action does. */
export interface IRubricSettings {
  dryRunRequiredForPublish: boolean;
  /** The rubric the reporting pipeline evaluates against. */
  pipelineRubricId?: string;
  pipelineEnabled: boolean;
  pipelineShadowEnabled: boolean;
  maxChecks: number;
  maxPayloadBytes: number;
  maxProfiles: number;
  maxCombinatorChecks: number;
  maxCombinatorDepth: number;
  maxApplicableContextEntries: number;
  checkTypes: IRubricCheckTypeSetting[];
  dimensions: RubricDimension[];
  /** The dimensions with their names and descriptions. */
  dimensionDetails?: IRubricDimensionSetting[];
  severities: RubricSeverity[];
  scoringPolicies: IRubricScoringPolicySetting[];
  rollups: string[];
  matchModes: string[];
  fhirResourceTypes: string[];
  /** The limits on a rubric's id, description and owner. */
  idMinLength?: number;
  idMaxLength?: number;
  descriptionMaxLength?: number;
  ownerMaxLength?: number;
  /** The limits on a version number, a check's code (and plug-in id), a terminology pattern and a workflow tag. */
  semverMaxLength?: number;
  codeMaxLength?: number;
  regexMaxLength?: number;
  workflowTagMaxLength?: number;
  /** The limit on every other text setting of a check (expression, failure message, path, value set, system, plug-in id). */
  checkTextMaxLength?: number;
  /** What a numeric rubric uses when it gives no thresholds, warning credit or check weight. */
  numericScoringDefaults?: IRubricNumericDefaults;
  /** The values a numeric rubric's thresholds, warning credit and check weights may take. */
  numericRanges?: IRubricNumericRanges;
  rubricListColumns?: IRubricListColumnSetting[];
}

export interface IRubricNumericDefaults {
  acceptable: number;
  acceptableWithWarnings: number;
  warningCredit: number;
  weight: number;
}

/** The values one numeric field may take; `maxDecimals` is left out for a whole number. */
export interface IRubricNumericRange {
  min: number;
  max: number;
  wholeNumber: boolean;
  maxDecimals?: number;
}

export interface IRubricNumericRanges {
  acceptable: IRubricNumericRange;
  /** Must also be below acceptable. */
  acceptableWithWarnings: IRubricNumericRange;
  warningCredit: IRubricNumericRange;
  weight: IRubricNumericRange;
}

export type RubricDefinitionFormat = 'json' | 'yaml';

/** What checking a definition found, without saving it. */
export interface IRubricValidationResult {
  /** Whether saving this definition would be accepted. */
  valid: boolean;
  /** Every problem, each as `<where>: <what>`. Empty when valid. */
  errors: string[];
  /** The definition as JSON. Present whenever the text could be read, valid or not. */
  definition?: IRubricDefinition;
  /** The checksum it would be stored with. Only when valid. */
  checksum?: string;
  rubricExists?: boolean;
  /** The status of the version already saved under this id and version number, when there is one. */
  existingStatus?: RubricVersionStatus;
  existingChecksum?: string;
}

/**
 * What the caller says a version's state is when saving it, so a save made on stale knowledge is refused
 * instead of replacing someone else's work. With neither, a draft is replaced whatever it holds.
 */
export interface IRubricSavePrecondition {
  /** The checksum of the draft that was opened. Refused when the draft has since changed or been deleted. */
  expectedChecksum?: string;
  /** The version is being created. Refused when it already exists. */
  mustNotExist?: boolean;
}

/** `$validate-id-semver`: an id and a version being typed for a new rubric or version, checked without creating anything. */
export interface IRubricIdSemverCheck {
  /** `valid`: the form a save accepts. `exists`: a rubric with this id is registered. */
  id: { value: string; valid: boolean; exists: boolean };
  /** `exists`: this rubric already has this version (false when the rubric does not exist), with its status. */
  semver: { value: string; valid: boolean; exists: boolean; existingStatus?: RubricVersionStatus };
  /** The next free version: 1.0.0 for a new rubric, a patch step above its newest version otherwise. */
  suggestedSemver: string;
}

/** One thing a run of a rubric found in the sample. */
export interface IRubricFinding {
  checkId: string;
  dimension?: RubricDimension;
  /** The severity that counts: a category's override when one applied, the check's own otherwise. */
  severity: RubricSeverity;
  code?: string;
  message?: string;
  /** Where in the sample, such as `Bundle.entry[3].resource`. */
  location?: string;
  expression?: string;
  /** The severity the check gave, before any override. */
  originalSeverity?: RubricSeverity;
  /** Present only when a category changed the severity. */
  overriddenSeverity?: RubricSeverity;
}

/** A row of a numeric score: `earnedWeight` is absent for an inconclusive row, which is not counted. */
export interface IRubricScoreBreakdown {
  checkId?: string;
  dimension?: RubricDimension;
  weight?: number;
  status: RubricResultStatus;
  earnedWeight?: number;
}

/** What running a version against a sample found. A dry run saves none of it but the outcome. */
export interface IRubricRunResult {
  rubricId: string;
  rubricVersion: string;
  status: RubricResultStatus;
  score?: {
    interpretation?: RubricResultStatus;
    /** The outcome of each dimension, under the dimension scorecard. */
    byDimension?: Partial<Record<RubricDimension, RubricResultStatus>>;
    /** The outcome of each check, under the check scorecard. */
    byCheck?: Record<string, RubricResultStatus>;
    /** Numeric scoring only: the weight of the checks that counted, absent when nothing could be scored. */
    totalWeight?: number;
    /** Numeric scoring only: the points those checks earned, absent when nothing could be scored. */
    totalEarnedWeight?: number;
    /** Numeric scoring only: totalEarnedWeight ÷ totalWeight × 100, absent when nothing could be scored. */
    valueInPercentage?: number;
    /** Numeric scoring only: one row per check or per dimension, the biggest loss first. */
    breakdown?: IRubricScoreBreakdown[];
  };
  summary?: {
    errorCount: number;
    warningCount: number;
    informationCount: number;
  };
  findings?: IRubricFinding[];
  trace?: {
    durationMs?: number;
    /** How long each enabled check took, by check id, in the order they ran. */
    checkDurationsMs?: Record<string, number>;
  };
}

/** One check's result from $test-checks; a VALUESET combinator also lists its child checks' results. */
export interface IRubricCheckTestResult {
  checkId: string;
  outcome: 'PASS' | 'FAIL' | 'SKIPPED' | 'ERROR';
  /** Why it could not be evaluated, or the error it failed with. */
  note?: string;
  durationMs: number;
  findings?: Omit<IRubricFinding, 'checkId'>[];
  children?: IRubricCheckTestResult[];
}

/** What $test-checks answers: the scoring of a dry run, and one result per check that ran. */
export interface IRubricCheckTestRun {
  status?: RubricResultStatus;
  score?: IRubricRunResult['score'];
  results?: IRubricCheckTestResult[];
}

/** What the rubric list can be asked for. */
export interface IRubricListQuery {
  /** Only rubrics with a version in this status. */
  status?: RubricVersionStatus;
  /** Text to find in the rubric's id, description or owner. */
  search?: string;
  /** Only rubrics with exactly this owner. */
  owner?: string;
  /** With a status: return every version of the rubrics it matched, not only the versions in that status. */
  allVersions?: boolean;
  /** Zero-based. */
  page?: number;
  size?: number;
  /** A field of the rubric: `rubricId`, `description`, `owner` or `updatedAt`. */
  sortBy?: string;
  sortDirection?: 'asc' | 'desc';
}
