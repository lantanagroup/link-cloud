import {useCallback, useEffect, useMemo, useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {HslocTaskRow, OnboardingTaskDetail, OnboardingTaskState} from '../../../api/contracts';
import {Alert, Button, Chip, DataTable, Link, PageHeader, Section, TextField, Tooltip, type DataTableRow} from '../../../fields';
import {ROUTE_ID, type RouteId} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {
  ALERT_TONE,
  BUTTON_KIND,
  BUTTON_SIZE,
  BUTTON_VARIANT,
  CHIP_TONE,
  HSLOC_TASK,
  ICON_NAME,
  LINK_VARIANT,
  WORKSHEET_DOWNLOAD
} from '../../../shared/appConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {useTaskFooter} from '../../TaskFooterHost';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved, TASK_STATUS_CHIP} from '../../tasks/constants';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {TaskWorksheetActions} from '../../tasks/TaskWorksheetActions';
import {isCheckComplete, rowField} from '../../tasks/taskCheck';
import {useTaskForm} from '../../tasks/useTaskForm';
import {firstIssueRow, useMappingTable} from '../../tasks/useMappingTable';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {
  HSLOC_COLUMN,
  HSLOC_COLUMN_WIDTH,
  HSLOC_MAPPINGS,
  HSLOC_PICKER_ID_PREFIX,
  HSLOC_ROW_FIELD,
  HSLOC_ROW_ID_PREFIX,
  HSLOC_ROW_KEY,
  HSLOC_STEP
} from './constants';
import {hslocErrorKey} from './errorMessage';
import {HslocCodePicker} from './HslocCodePicker';
import {HslocReferenceDialog} from './HslocReferenceDialog';
import './HslocStep.css';

type RowField = (typeof HSLOC_ROW_FIELD)[keyof typeof HSLOC_ROW_FIELD];

const TEXT_CELLS: ReadonlyArray<{field: RowField; labelKey: string}> = [
  {field: HSLOC_ROW_FIELD.CODE, labelKey: 'mapLocationCodes.fields.code'},
  {
    field: HSLOC_ROW_FIELD.SYSTEM,
    labelKey: 'mapLocationCodes.fields.identifierSystem'
  },
  {
    field: HSLOC_ROW_FIELD.VALUE,
    labelKey: 'mapLocationCodes.fields.identifierValue'
  }
];

function isBlank(row: HslocTaskRow): boolean {
  return Object.values(HSLOC_ROW_FIELD).every(field => !row[field]?.trim());
}

export interface HslocStepProps {
  facilityId: string;
  onUploadWorksheet?: () => void;
  task: OnboardingTaskDetail<typeof HSLOC_TASK>;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  onMoreInHelp?: () => void;
}

export function HslocStep({facilityId, task, onSaved, onMoreInHelp, onUploadWorksheet}: HslocStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const [referenceOpen, setReferenceOpen] = useState(false);
  const [expertsOpen, setExpertsOpen] = useState(false);
  const {notifySuccess} = useNotifications();
  const tableRef = useRef<HTMLDivElement>(null);
  const [taskStatus, setTaskStatus] = useState(task.status);
  const {labelKey: statusLabelKey, ...statusChip} = TASK_STATUS_CHIP[taskStatus];
  const [blankRowsChecked, setBlankRowsChecked] = useState(false);
  const form = useTaskForm({
    facilityId,
    task: HSLOC_TASK,
    initialValues: task.values,
    rowVersion: task.rowVersion,
    onSaved: tasks => {
      const saved = tasks.find(state => state.key === HSLOC_TASK);
      if (saved) {
        setTaskStatus(saved.status);
      }
      onSaved(tasks);
    },
    errorMessage: (path, code) => {
      const key = hslocErrorKey(path, code);
      return key && t(key);
    }
  });
  const status = form.autosave.status.kind;
  useLeaveGuard(form.leave, isUnsaved(status));

  const recordedLinkValues = useRef(false);
  const linkValuesComplete = task.rowVersion === null && isCheckComplete(form.check);
  useEffect(() => {
    if (recordedLinkValues.current || !linkValuesComplete) {
      return;
    }
    recordedLinkValues.current = true;
    void form.autosave.saveNow({force: true});
  }, [linkValuesComplete, form.autosave.saveNow]);

  const mappings = useMemo(() => form.values.mappings ?? [], [form.values.mappings]);
  const mappingsError = form.error(HSLOC_MAPPINGS);
  const nextRowId = useRef(0);
  const newRowId = () => `${HSLOC_ROW_ID_PREFIX}${nextRowId.current++}`;
  const [rowIds, setRowIds] = useState<string[]>(() => mappings.map(newRowId));

  const table = useMappingTable({rows: mappings, tableRef});
  const mappedFrom = useMemo(() => {
    const sources = new Map<string, string[]>();
    mappings.forEach(row => {
      const code = row.hslocCode?.trim();
      const source = row.sourceCode?.trim();
      if (code && source) {
        sources.set(code, [...(sources.get(code) ?? []), source]);
      }
    });
    return sources;
  }, [mappings]);
  const issues = new Set([...Object.keys(form.check.errors), ...form.check.missing]).size;
  const pagerLabels = usePagerLabels(t('mapLocationCodes.mappings.pagesLabel'));
  const getRowKey = useCallback((row: DataTableRow) => String(row[HSLOC_ROW_KEY]), []);

  const replaceRows = (path: string, change: (rows: HslocTaskRow[]) => HslocTaskRow[]) =>
    form.update(path, current => ({
      ...current,
      mappings: change(current.mappings ?? [])
    }));

  const rowError = (index: number, field: RowField) =>
    isBlank(mappings[index]) && !blankRowsChecked ? undefined : form.error(rowField(HSLOC_MAPPINGS, index, field));

  const setCell = (index: number, field: RowField, value: string) =>
    replaceRows(`${HSLOC_MAPPINGS}[${index}]`, rows => rows.map((row, at) => (at === index ? {...row, [field]: value} : row)));

  const addRow = () => {
    form.keepShownErrors();
    setBlankRowsChecked(false);
    replaceRows(HSLOC_MAPPINGS, rows => [...rows, {}]);
    setRowIds(ids => [...ids, newRowId()]);
    table.revealRow(mappings.length);
  };

  const removeRow = (index: number) => {
    const removed = mappings[index];
    const removedId = rowIds[index];
    setBlankRowsChecked(false);
    replaceRows(HSLOC_MAPPINGS, rows => rows.filter((_, at) => at !== index));
    setRowIds(ids => ids.filter((_, at) => at !== index));
    notifySuccess(t('common:mappingTable.removed'), {
      label: t('common:mappingTable.undo'),
      onAction: () => {
        setBlankRowsChecked(false);
        replaceRows(HSLOC_MAPPINGS, rows => [...rows.slice(0, index), removed, ...rows.slice(index)]);
        setRowIds(ids => [...ids.slice(0, index), removedId, ...ids.slice(index)]);
        table.revealRow(index);
      }
    });
  };

  const rows: DataTableRow[] = table.pageIndices.map(index => {
    const row = mappings[index];
    const n = index + 1;
    const cellLabel = (labelKey: string) => t('mapLocationCodes.mappings.cellLabel', {field: t(labelKey), n});
    const path = (field: RowField) => rowField(HSLOC_MAPPINGS, index, field);
    return {
      [HSLOC_ROW_KEY]: rowIds[index],
      ...Object.fromEntries(
        TEXT_CELLS.map(({field, labelKey}) => [
          field,
          <TextField
            key={field}
            label={cellLabel(labelKey)}
            hideLabel
            value={row[field] ?? ''}
            placeholder={t(labelKey)}
            error={rowError(index, field)}
            onChange={value => setCell(index, field, value)}
            onBlur={() => form.touch(path(field))}
          />
        ])
      ),
      [HSLOC_COLUMN.HSLOC]: (
        <HslocCodePicker
          id={`${HSLOC_PICKER_ID_PREFIX}${rowIds[index]}`}
          label={cellLabel('mapLocationCodes.fields.hsloc')}
          value={row.hslocCode ?? ''}
          error={rowError(index, HSLOC_ROW_FIELD.HSLOC)}
          onChange={code => setCell(index, HSLOC_ROW_FIELD.HSLOC, code)}
          onBlur={() => form.touch(path(HSLOC_ROW_FIELD.HSLOC))}
        />
      ),
      [HSLOC_COLUMN.REMOVE]: (
        <span className="nhsn-link__hsloc-remove">
          <Button
            kind={BUTTON_KIND.ICON}
            icon={ICON_NAME.TRASH}
            label={t('mapLocationCodes.mappings.removeRow', {
              n,
              code: row.sourceCode ?? ''
            })}
            onClick={() => removeRow(index)}
          />
        </span>
      )
    };
  });

  const goTo = async (id: RouteId) => {
    if (await form.leave()) {
      void navigate({to: {id}});
    }
  };

  useTaskFooter(
    {
      previousLabel: t('mapLocationCodes.previous'),
      nextLabel: t('mapLocationCodes.next'),
      nextDisabled: false,
      remaining: issues,
      pendingLabel: null,
      edited: false,
      doneLabel: null
    },
    {
      onPrevious: () => void goTo(ROUTE_ID.SERVER),
      onNext: () => {
        const issueRow = mappings.length > 0 ? firstIssueRow(HSLOC_MAPPINGS, form.check) : undefined;
        if (issueRow === undefined) {
          void goTo(ROUTE_ID.ENCOUNTER);
          return;
        }
        setBlankRowsChecked(true);
        form.showIssues();
        if (mappings.length > 0) {
          table.revealRow(issueRow);
        }
      },
      onShowIssues: form.showIssues
    }
  );

  return (
    <div className="nhsn-link__hsloc">
      <div className="nhsn-link__hsloc-page">
        <PageHeader
          title={t('dashboard.tasks.hsloc')}
          overline={t('tasks.page.overline', {
            step: HSLOC_STEP,
            title: t(`dashboard.steps.${HSLOC_STEP}.title`)
          })}
          description={t('mapLocationCodes.lead')}
          status={{...statusChip, label: t(statusLabelKey)}}
          worksheetActions={<TaskWorksheetActions worksheet={WORKSHEET_DOWNLOAD.HSLOC} onUpload={onUploadWorksheet} />}
          experts={<Chip tone={CHIP_TONE.EXPERT} icon={ICON_NAME.EXPERT_MAPPING} label={t('help.expertsView.mapping.name')} />}
          finish={{
            label: t('tasks.finish.label'),
            content: (
              <>
                <p>
                  <strong>{t('tasks.finish.doneWhen')}</strong> {t('help.tasks.hsloc.done')}
                </p>
                <p>
                  <strong>{t('tasks.finish.whoCanHelp')}</strong> {t('help.tasks.hsloc.who')}
                </p>
                <p>
                  <Link variant={LINK_VARIANT.INLINE} label={t('tasks.finish.learnMore')} onClick={() => setExpertsOpen(true)} />
                </p>
              </>
            )
          }}
        />

        <main className="nhsn-link__hsloc-main" ref={form.rootRef}>
          <p role="status" className="nhsn-link__visually-hidden">
            {t(AUTOSAVE_STATUS_LABEL_KEYS[status])}
          </p>
          {(status === AUTOSAVE_STATUS.conflict || status === AUTOSAVE_STATUS.blocked) && (
            <Alert tone={ALERT_TONE.DANGER} title={t(AUTOSAVE_STATUS_LABEL_KEYS[status])} />
          )}

          <Section
            title={t('mapLocationCodes.mappings.title')}
            description={t('mapLocationCodes.mappings.description')}
            info={<Tooltip label={t('mapLocationCodes.mappings.info')} text={t('mapLocationCodes.mappings.infoText')} />}
            action={
              <Button
                label={t('mapLocationCodes.viewReference')}
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.LIST}
                iconRight={null}
                onClick={() => setReferenceOpen(true)}
              />
            }>
            <div ref={tableRef}>
              <DataTable
                columns={[
                  {
                    key: HSLOC_COLUMN.CODE,
                    label: t('mapLocationCodes.fields.code'),
                    width: HSLOC_COLUMN_WIDTH.CODE
                  },
                  {
                    key: HSLOC_COLUMN.SYSTEM,
                    label: t('mapLocationCodes.fields.identifierSystem')
                  },
                  {
                    key: HSLOC_COLUMN.VALUE,
                    label: t('mapLocationCodes.fields.identifierValue'),
                    width: HSLOC_COLUMN_WIDTH.VALUE
                  },
                  {
                    key: HSLOC_COLUMN.HSLOC,
                    label: t('mapLocationCodes.fields.hsloc'),
                    width: HSLOC_COLUMN_WIDTH.HSLOC
                  },
                  {
                    key: HSLOC_COLUMN.REMOVE,
                    label: t('mapLocationCodes.remove'),
                    width: HSLOC_COLUMN_WIDTH.REMOVE
                  }
                ]}
                rows={rows}
                getRowKey={getRowKey}
                emptyLabel={t('mapLocationCodes.mappings.empty')}
                paging={{
                  page: table.page,
                  pageSize: table.pageSize,
                  totalCount: table.totalCount,
                  onPageChange: table.setPage,
                  labels: pagerLabels
                }}
              />
            </div>
            {mappingsError && <Alert tone={ALERT_TONE.DANGER} title={mappingsError} />}
            <div className="nhsn-link__hsloc-add">
              <Button
                label={t('mapLocationCodes.add')}
                variant={BUTTON_VARIANT.SECONDARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.PLUS}
                iconRight={null}
                onClick={addRow}
              />
            </div>
          </Section>
        </main>
      </div>

      <HslocReferenceDialog open={referenceOpen} mappedFrom={mappedFrom} onClose={() => setReferenceOpen(false)} />
      <ExpertsDialog
        open={expertsOpen}
        onClose={() => setExpertsOpen(false)}
        onMoreInHelp={() => {
          setExpertsOpen(false);
          onMoreInHelp?.();
        }}
      />
    </div>
  );
}
