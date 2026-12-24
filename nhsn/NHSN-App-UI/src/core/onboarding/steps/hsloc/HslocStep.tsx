import {useCallback, useMemo, useRef, useState} from 'react';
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
  LINK_VARIANT
} from '../../../shared/appConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {useTaskFooter} from '../../TaskFooterHost';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {TaskWorksheetActions} from '../../tasks/TaskWorksheetActions';
import {rowField} from '../../tasks/taskCheck';
import {useTaskForm} from '../../tasks/useTaskForm';
import {firstIssueRow, useMappingTable} from '../../tasks/useMappingTable';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {HSLOC_COLUMN, HSLOC_MAPPINGS, HSLOC_ROW_FIELD, HSLOC_STEP} from './constants';
import {hslocErrorKey} from './errorMessage';
import {HslocCodePicker} from './HslocCodePicker';
import {HslocReferenceDialog} from './HslocReferenceDialog';
import './HslocStep.css';

type RowField = (typeof HSLOC_ROW_FIELD)[keyof typeof HSLOC_ROW_FIELD];

/** The text cells of a row, in column order; the HSLOC code has its own picker. */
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

/** A row nothing has been typed or chosen in yet. */
function isBlank(row: HslocTaskRow): boolean {
  return Object.values(HSLOC_ROW_FIELD).every(field => !row[field]?.trim());
}

/** Keys the DataTable row by; not sent to the BFF. */
const ROW_KEY = 'rowKey';

export interface HslocStepProps {
  facilityId: string;
  onDownloadWorksheet?: () => void;
  onUploadWorksheet?: () => void;
  task: OnboardingTaskDetail<typeof HSLOC_TASK>;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  onMoreInHelp?: () => void;
}

export function HslocStep({facilityId, task, onSaved, onMoreInHelp, onDownloadWorksheet, onUploadWorksheet}: HslocStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const [referenceOpen, setReferenceOpen] = useState(false);
  const [expertsOpen, setExpertsOpen] = useState(false);
  const {notifySuccess} = useNotifications();
  const tableRef = useRef<HTMLDivElement>(null);
  // A blank row says what it needs only after Next; adding, removing or undoing quiets it again.
  const [blankRowsChecked, setBlankRowsChecked] = useState(false);
  const form = useTaskForm({
    facilityId,
    task: HSLOC_TASK,
    initialValues: task.values,
    rowVersion: task.rowVersion,
    onSaved,
    errorMessage: (path, code) => {
      const key = hslocErrorKey(path, code);
      return key && t(key);
    }
  });
  const status = form.autosave.status.kind;
  useLeaveGuard(form.leave, isUnsaved(status));

  // The table starts empty; Add Mapping adds the first row, and any row can be removed.
  const mappings = useMemo(() => form.values.mappings ?? [], [form.values.mappings]);
  // Shown after Next with no mappings: step 3 needs at least one, the earlier steps don't.
  const mappingsError = form.error(HSLOC_MAPPINGS);
  // Rows carry no id of their own, so each gets a key for as long as the screen is open.
  const nextRowId = useRef(0);
  const newRowId = () => `row-${nextRowId.current++}`;
  const [rowIds, setRowIds] = useState<string[]>(() => mappings.map(newRowId));

  const table = useMappingTable({rows: mappings, tableRef});
  const usedCodes = useMemo(() => new Set(mappings.map(row => row.hslocCode).filter((code): code is string => Boolean(code))), [mappings]);
  const issues = new Set([...Object.keys(form.check.errors), ...form.check.missing]).size;
  const pagerLabels = usePagerLabels(t('mapLocationCodes.mappings.pagesLabel'));
  const getRowKey = useCallback((row: DataTableRow) => String(row[ROW_KEY]), []);

  const replaceRows = (path: string, change: (rows: HslocTaskRow[]) => HslocTaskRow[]) =>
    form.update(path, current => ({
      ...current,
      mappings: change(current.mappings ?? [])
    }));

  // Errors are kept by row index, so a blank row would otherwise show what a removed row was missing.
  const rowError = (index: number, field: RowField) =>
    isBlank(mappings[index]) && !blankRowsChecked ? undefined : form.error(rowField(HSLOC_MAPPINGS, index, field));

  const setCell = (index: number, field: RowField, value: string) =>
    replaceRows(`${HSLOC_MAPPINGS}[${index}]`, rows => rows.map((row, at) => (at === index ? {...row, [field]: value} : row)));

  // Added at the end, never re-sorted; the new row's page is shown and its first field focused.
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
      [ROW_KEY]: rowIds[index],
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
          id={`hsloc-${rowIds[index]}`}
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
        const issueRow = firstIssueRow(HSLOC_MAPPINGS, form.check);
        if (issueRow === undefined) {
          void goTo(ROUTE_ID.ENCOUNTER);
          return;
        }
        // Errors show on every row, and the first one is brought into view and focused.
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
          worksheetActions={<TaskWorksheetActions onDownload={onDownloadWorksheet} onUpload={onUploadWorksheet} />}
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
                    width: '18%'
                  },
                  {
                    key: HSLOC_COLUMN.SYSTEM,
                    label: t('mapLocationCodes.fields.identifierSystem')
                  },
                  {
                    key: HSLOC_COLUMN.VALUE,
                    label: t('mapLocationCodes.fields.identifierValue'),
                    width: '20%'
                  },
                  {
                    key: HSLOC_COLUMN.HSLOC,
                    label: t('mapLocationCodes.fields.hsloc'),
                    width: '26%'
                  },
                  {
                    key: HSLOC_COLUMN.REMOVE,
                    label: t('mapLocationCodes.remove'),
                    width: '72px'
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

      <HslocReferenceDialog open={referenceOpen} usedCodes={usedCodes} onClose={() => setReferenceOpen(false)} />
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
