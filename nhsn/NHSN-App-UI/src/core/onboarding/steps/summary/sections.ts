import type {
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
import {CENSUS_LIST_KEYS, CENSUS_REVIEW_VALID, timeZoneName} from '../../../shared/taskValues';
import type {Translate} from '../../../shared/types';
import {isoDurationParts} from '../../tasks/rules';
import type {TaskId} from '../../taskSteps';
import {CUSTOM_FHIR_PATH_METHOD, MRN_SOURCE_KEY, SUMMARY_LIST_SEPARATOR, SUMMARY_TASKS} from './constants';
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

function identity(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<IdentityTaskValues>(input, TASK_KEY.IDENTITY);
  const multiple = values?.hasMultipleFacilities;
  const custom = values?.method === undefined ? undefined : values.method === CUSTOM_FHIR_PATH_METHOD;
  const rows: SummaryRow[] = [{label: t('configSummary.fields.multipleFacilities'), value: yesNo(multiple, t)}];
  if (multiple) {
    rows.push({label: t('configSummary.fields.customPath'), value: yesNo(custom, t)});
    if (custom) {
      rows.push({label: t('configSummary.fields.fhirPath'), value: filled(values?.customFhirPath), wide: true});
    }
  }
  const orgIds = multiple && !custom ? values?.locationIdentifiers ?? [] : undefined;
  return {
    rows,
    tables: orgIds
      ? [
          table(
            t('configSummary.fields.orgIds'),
            [['system', t('configSummary.fields.system')], ['code', t('configSummary.fields.code')]],
            orgIds.map(id => [id.system, id.code])
          )
        ]
      : []
  };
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
          ['code', t('configSummary.fields.yourCode')],
          ['system', t('configSummary.fields.identifierSystem')],
          ['value', t('configSummary.fields.identifierValue')],
          ['hsloc', t('configSummary.fields.hslocCode')]
        ],
        rows.map(row => [row.sourceCode, row.identifierSystem, row.identifierValue, row.hslocCode])
      )
    ]
  };
}

function encounter(input: SummaryInput, t: Translate): Omit<SummarySection, 'task'> {
  const values = valuesOf<EncounterTaskValues>(input, TASK_KEY.ENCOUNTER);
  const rows = (values?.mappings ?? []).filter(row => filled(row.code) || filled(row.encounterType));
  const systems = [...new Set(rows.map(row => row.system?.trim() ?? ''))];
  return {
    rows: [],
    tables: systems.map((system, index) => {
      const name = system || t('configSummary.notSet');
      const title =
        systems.length > 1
          ? t('configSummary.fields.encounterSystemNumbered', {n: index + 1, system: name})
          : t('configSummary.fields.encounterSystem', {system: name});
      return table(
        title,
        [['code', t('configSummary.fields.encounterCode')], ['standard', t('configSummary.fields.standardCode')]],
        rows.filter(row => (row.system?.trim() ?? '') === system).map(row => [row.code, row.encounterType])
      );
    })
  };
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
        value: pull ? t(pull.allListsFound ? 'configSummary.fields.censusAllFound' : 'configSummary.fields.censusNotAllFound', {total}) : undefined
      },
      {label: t('configSummary.fields.censusValid'), value: review?.answer === CENSUS_REVIEW_VALID && review.isCurrent ? t('configSummary.yes') : undefined}
    ],
    tables: [
      table(
        t('configSummary.fields.poiTable'),
        [['list', t('configSummary.fields.list')], ['id', t('configSummary.fields.listId')]],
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
          ['element', t('configSummary.fields.mrnElement')],
          ['rule', t('configSummary.fields.mrnOperator')],
          ['value', t('configSummary.fields.mrnValue')]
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
