import type {
  CensusPullSummary,
  EncounterTaskValues,
  ReportDetail,
  FacilityTaskValues,
  HslocTaskValues,
  IdentityTaskValues,
  MrnTaskValues,
  PoiTaskValues,
  ServerTaskValues,
  TaskEvidence
} from '../../../api/contracts';
import {TASK_KEY} from '../../../shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {CENSUS_REVIEW_VALID, IDENTITY_METHOD, timeZoneName} from '../../../shared/taskValues';
import type {Translate} from '../../../shared/types';
import {isoDurationParts} from '../../tasks/rules';
import type {TaskId} from '../../taskSteps';
import {MRN_SOURCE_KEY, NO_CODE_SYSTEM, SUMMARY_COLUMN, SUMMARY_LIST_SEPARATOR, SUMMARY_TASKS} from './constants';
import type {SummaryInput, SummaryRow, SummarySection, SummaryTable, SummaryTask} from './types';

function filled(value: string | undefined): string | undefined {
  return value?.trim() ? value : undefined;
}

function count(value: number | undefined): string | undefined {
  return value === undefined ? undefined : String(value);
}

function yesNo(value: boolean | undefined, t: Translate): string | undefined {
  if (value === undefined) {
    return undefined;
  }
  return t(value ? 'configSummary.yes' : 'configSummary.no');
}

function table(title: string, columns: Array<[string, string]>, rows: Array<Array<string | undefined>>): SummaryTable {
  return {
    title,
    columns: columns.map(([key, label]) => ({key, label})),
    rows: rows.map(cells => Object.fromEntries(columns.map(([key], index) => [key, filled(cells[index])])))
  };
}

function valuesOf<T>(input: SummaryInput, task: TaskId): T | undefined {
  return (input.details.get(task)?.values ?? undefined) as T | undefined;
}

function facility(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<FacilityTaskValues>(input, TASK_KEY.FACILITY);
  return {
    rows: [
      {label: t('configSummary.fields.facilityName'), value: filled(input.user.facilityName)},
      {label: t('configSummary.fields.ehr'), value: input.user.vendor ?? values?.vendor},
      {label: t('configSummary.fields.timeZone'), value: input.timeZones?.find(zone => zone.id === values?.timeZone)?.displayName ?? values?.timeZone}
    ],
    tables: []
  };
}

function identityTables(values: IdentityTaskValues, t: Translate): SummaryTable[] {
  switch (values.method) {
    case IDENTITY_METHOD.MANAGING_ORG:
      return [
        table(
          t('configSummary.fields.managingOrgIds'),
          [[SUMMARY_COLUMN.ID, t('configSummary.fields.orgId')]],
          (values.managingOrganizationIds ?? []).filter(id => filled(id)).map(id => [id])
        )
      ];
    case IDENTITY_METHOD.LOCATION_TYPE:
      return [
        table(
          t('configSummary.fields.locationTypes'),
          [[SUMMARY_COLUMN.CODE, t('configSummary.fields.code')], [SUMMARY_COLUMN.ALIAS, t('configSummary.fields.alias')]],
          (values.locationTypes ?? []).map(type => [type.code, type.alias])
        )
      ];
    case IDENTITY_METHOD.LOCATION_IDENTIFIER:
      return [
        table(
          t('configSummary.fields.orgIds'),
          [[SUMMARY_COLUMN.SYSTEM, t('configSummary.fields.system')], [SUMMARY_COLUMN.CODE, t('configSummary.fields.code')]],
          (values.locationIdentifiers ?? []).map(id => [id.system, id.code])
        )
      ];
    default:
      return [];
  }
}

function identity(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<IdentityTaskValues>(input, TASK_KEY.IDENTITY);
  const multiple = values?.hasMultipleFacilities;
  const custom = values?.method === undefined ? undefined : values.method === IDENTITY_METHOD.CUSTOM_FHIR_PATH;
  const rows: SummaryRow[] = [{label: t('configSummary.fields.multipleFacilities'), value: yesNo(multiple, t)}];
  if (multiple) {
    rows.push({label: t('configSummary.fields.customPath'), value: yesNo(custom, t)});
    if (custom) {
      rows.push({label: t('configSummary.fields.fhirPath'), value: filled(values?.customFhirPath), wide: true});
    }
  }
  return {rows, tables: multiple && values ? identityTables(values, t) : []};
}

function connection(evidence: TaskEvidence | undefined, t: Translate): string | undefined {
  const test = evidence?.connectionTest;
  if (!test) {
    return undefined;
  }
  if (!test.success) {
    return t('configSummary.fields.connectionFailed');
  }
  return test.isCurrent ? t('configSummary.fields.connectionPassed', {date: new Date(test.testedOn)}) : t('configSummary.fields.connectionStale');
}

function server(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<ServerTaskValues>(input, TASK_KEY.SERVER);
  const lag = values?.lagDuration ? isoDurationParts(values.lagDuration) : null;
  return {
    rows: [
      {label: t('configSummary.fields.baseUrl'), value: filled(values?.fhirServerBaseUrl), wide: true},
      {label: t('configSummary.fields.maxConcurrent'), value: count(values?.maxConcurrentRequests)},
      {label: t('configSummary.fields.maxRetries'), value: count(values?.maxRetries)},
      {label: t('configSummary.fields.minPull'), value: filled(values?.minAcquisitionPullTime)},
      {label: t('configSummary.fields.maxPull'), value: filled(values?.maxAcquisitionPullTime)},
      {label: t('configSummary.fields.lag'), value: lag ? t('configSummary.fields.lagValue', lag) : undefined},
      {label: t('configSummary.fields.connection'), value: connection(input.details.get(TASK_KEY.SERVER)?.evidence, t)}
    ],
    tables: []
  };
}

function hsloc(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<HslocTaskValues>(input, TASK_KEY.HSLOC);
  const rows = (values?.mappings ?? []).filter(row => filled(row.sourceCode) || filled(row.hslocCode));
  return {
    rows: [],
    tables: [
      table(
        t('configSummary.fields.hslocTable'),
        [
          [SUMMARY_COLUMN.CODE, t('configSummary.fields.yourCode')],
          [SUMMARY_COLUMN.SYSTEM, t('configSummary.fields.identifierSystem')],
          [SUMMARY_COLUMN.VALUE, t('configSummary.fields.identifierValue')],
          [SUMMARY_COLUMN.HSLOC, t('configSummary.fields.hslocCode')]
        ],
        rows.map(row => [row.sourceCode, row.identifierSystem, row.identifierValue, row.hslocCode])
      )
    ]
  };
}

function encounter(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<EncounterTaskValues>(input, TASK_KEY.ENCOUNTER);
  const rows = (values?.mappings ?? []).filter(row => filled(row.code) || filled(row.encounterType));
  const systemOf = (row: (typeof rows)[number]) => row.system?.trim() ?? NO_CODE_SYSTEM;
  const found = [...new Set(rows.map(systemOf))];
  const systems = found.length ? found : [NO_CODE_SYSTEM];
  return {
    rows: [],
    tables: systems.map((system, index) => {
      const name = system || t('configSummary.notSet');
      const title =
        systems.length > 1
          ? t('configSummary.fields.encounterSystemNumbered', {n: index + 1, system: name, interpolation: {escapeValue: false}})
          : t('configSummary.fields.encounterSystem', {system: name, interpolation: {escapeValue: false}});
      return table(
        title,
        [[SUMMARY_COLUMN.CODE, t('configSummary.fields.encounterCode')], [SUMMARY_COLUMN.STANDARD, t('configSummary.fields.standardCode')]],
        rows.filter(row => systemOf(row) === system).map(row => [row.code, row.encounterType])
      );
    })
  };
}

function census(pull: CensusPullSummary, total: number, t: Translate): string {
  if (!pull.isCurrent) {
    return t('configSummary.fields.censusStale');
  }
  return t(pull.allListsFound ? 'configSummary.fields.censusAllFound' : 'configSummary.fields.censusNotAllFound', {total});
}

function poi(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<PoiTaskValues>(input, TASK_KEY.POI);
  const evidence = input.details.get(TASK_KEY.POI)?.evidence;
  const frequency = values?.acquisitionFrequency ? isoDurationParts(values.acquisitionFrequency) : null;
  const pull = evidence?.censusPull;
  const review = evidence?.censusReview;
  const total = CENSUS_LIST_KEYS.length;
  return {
    rows: [
      {label: t('configSummary.fields.frequency'), value: frequency ? t('configSummary.fields.frequencyValue', frequency) : undefined},
      {
        label: t('configSummary.fields.censusResults'),
        value: pull && census(pull, total, t)
      },
      {label: t('configSummary.fields.censusValid'), value: review?.answer === CENSUS_REVIEW_VALID && review.isCurrent ? t('configSummary.yes') : undefined}
    ],
    tables: [
      table(
        t('configSummary.fields.poiTable'),
        [[SUMMARY_COLUMN.LIST, t('configSummary.fields.list')], [SUMMARY_COLUMN.ID, t('configSummary.fields.listId')]],
        CENSUS_LIST_KEYS.map(key => [t(`configSummary.fields.lists.${key}`), values?.patientListIds?.[key]])
      )
    ]
  };
}

function mrn(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<MrnTaskValues>(input, TASK_KEY.MRN);
  const rows: SummaryRow[] = [
    {label: t('configSummary.fields.mrnMultiple'), value: yesNo(values?.hasMultipleMrn, t)},
    {label: t('configSummary.fields.mrnNames'), value: filled(values?.userFacingIdentifierNames?.join(SUMMARY_LIST_SEPARATOR))},
    {label: t('configSummary.fields.mrnIsCalled'), value: yesNo(values?.isCalledMrn, t)}
  ];
  if (values?.isCalledMrn === false) {
    rows.push({label: t('configSummary.fields.mrnTerm'), value: filled(values.otherTermUsed)});
  }
  rows.push(
    {label: t('configSummary.fields.mrnSearch'), value: yesNo(values?.canSearchByIdentifier, t)},
    {label: t('configSummary.fields.mrnSource'), value: values?.sampleSource && t(MRN_SOURCE_KEY[values.sampleSource])},
    {label: t('configSummary.fields.mrnVaries'), value: yesNo(values?.variesByFacility, t)},
    {label: t('configSummary.fields.mrnChanges'), value: yesNo(values?.changesOverTime, t)}
  );
  return {
    rows,
    tables: [
      table(
        t('configSummary.fields.mrnRules'),
        [
          [SUMMARY_COLUMN.ELEMENT, t('configSummary.fields.mrnElement')],
          [SUMMARY_COLUMN.RULE, t('configSummary.fields.mrnOperator')],
          [SUMMARY_COLUMN.VALUE, t('configSummary.fields.mrnValue')]
        ],
        (values?.rules ?? []).map(rule => [rule.element, rule.rule, rule.value])
      )
    ]
  };
}

const BUILDERS: Record<SummaryTask, (input: SummaryInput, t: Translate) => Omit<SummarySection, 'task'>> = {
  [TASK_KEY.FACILITY]: facility,
  [TASK_KEY.SERVER]: server,
  [TASK_KEY.HSLOC]: hsloc,
  [TASK_KEY.ENCOUNTER]: encounter,
  [TASK_KEY.POI]: poi,
  [TASK_KEY.IDENTITY]: identity,
  [TASK_KEY.MRN]: mrn,
  [TASK_KEY.TEST]: () => ({rows: [], tables: []})
};

export function summarySections(input: SummaryInput, t: Translate): SummarySection[] {
  return SUMMARY_TASKS.map(task => ({task, ...BUILDERS[task](input, t)}));
}

export function newestFirst(reports: readonly ReportDetail[]): ReportDetail[] {
  return [...reports].sort((a, b) => b.createDate.localeCompare(a.createDate));
}

export function summaryContext(input: SummaryInput): string {
  const zone = valuesOf<FacilityTaskValues>(input, TASK_KEY.FACILITY)?.timeZone;
  return [filled(input.user.facilityName), input.user.vendor, zone && timeZoneName(zone)].filter(Boolean).join(SUMMARY_LIST_SEPARATOR);
}
