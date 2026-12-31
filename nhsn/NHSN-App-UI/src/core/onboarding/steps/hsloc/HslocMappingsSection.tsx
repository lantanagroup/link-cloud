import {useCallback} from 'react';
import {useTranslation} from 'react-i18next';
import {Alert, Button, DataTable, Section, TextField, Tooltip, type DataTableRow} from '../../../fields';
import {ALERT_TONE, BUTTON_KIND, BUTTON_SIZE, BUTTON_VARIANT, ICON_NAME} from '../../../shared/appConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {
  HSLOC_COLUMN,
  HSLOC_COLUMN_WIDTH,
  HSLOC_PICKER_ID_PREFIX,
  HSLOC_ROW_FIELD,
  HSLOC_ROW_INVALID,
  HSLOC_ROW_KEY
} from './constants';
import {HslocCodePicker} from './HslocCodePicker';
import type {HslocMappingsSectionProps, HslocRowField} from './types';

const TEXT_CELLS: ReadonlyArray<{field: HslocRowField; labelKey: string; placeholderKey: string}> = [
  {field: HSLOC_ROW_FIELD.CODE, labelKey: 'mapLocationCodes.fields.code', placeholderKey: 'mapLocationCodes.fields.code'},
  {
    field: HSLOC_ROW_FIELD.SYSTEM,
    labelKey: 'mapLocationCodes.fields.identifierSystem',
    placeholderKey: 'hslocStep.systemPlaceholder'
  },
  {
    field: HSLOC_ROW_FIELD.VALUE,
    labelKey: 'mapLocationCodes.fields.identifierValue',
    placeholderKey: 'mapLocationCodes.fields.identifierValue'
  }
];

export function HslocMappingsSection({rows, tableRef, actionsRef, table, mappingsError, onOpenReference}: HslocMappingsSectionProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const pagerLabels = usePagerLabels(t('mapLocationCodes.mappings.pagesLabel'));
  const getRowKey = useCallback((row: DataTableRow) => String(row[HSLOC_ROW_KEY]), []);
  const isRowInvalid = useCallback((row: DataTableRow) => row[HSLOC_ROW_INVALID] === true, []);

  const tableRows: DataTableRow[] = table.pageIndices.map(index => {
    const row = rows.mappings[index];
    const n = index + 1;
    const cellLabel = (labelKey: string) => t('mapLocationCodes.mappings.cellLabel', {field: t(labelKey), n});
    const errors = Object.fromEntries(Object.values(HSLOC_ROW_FIELD).map(field => [field, rows.rowError(index, field)]));
    return {
      [HSLOC_ROW_KEY]: rows.rowKey(index),
      [HSLOC_ROW_INVALID]: Object.values(errors).some(Boolean),
      ...Object.fromEntries(
        TEXT_CELLS.map(({field, labelKey, placeholderKey}) => [
          field,
          <TextField
            key={field}
            label={cellLabel(labelKey)}
            hideLabel
            value={row[field] ?? ''}
            placeholder={t(placeholderKey)}
            error={errors[field]}
            onChange={value => rows.setCell(index, field, value)}
            onBlur={() => rows.leaveCell(index, field)}
          />
        ])
      ),
      [HSLOC_COLUMN.HSLOC]: (
        <HslocCodePicker
          id={`${HSLOC_PICKER_ID_PREFIX}${rows.rowKey(index)}`}
          label={cellLabel('mapLocationCodes.fields.hsloc')}
          value={row.hslocCode ?? ''}
          error={errors[HSLOC_ROW_FIELD.HSLOC]}
          onChange={code => rows.setCell(index, HSLOC_ROW_FIELD.HSLOC, code)}
          onBlur={() => rows.leaveCell(index, HSLOC_ROW_FIELD.HSLOC)}
        />
      ),
      [HSLOC_COLUMN.REMOVE]:
        rows.mappings.length > 1 ? (
          <span className="nhsn-link__mapping-remove">
            <Button
              kind={BUTTON_KIND.ICON}
              icon={ICON_NAME.TRASH}
              label={t('mapLocationCodes.mappings.removeRow', {n, code: row.sourceCode ?? ''})}
              onClick={() => rows.removeRow(index)}
            />
          </span>
        ) : null
    };
  });

  return (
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
          onClick={onOpenReference}
        />
      }>
      <div ref={tableRef} className="nhsn-link__mapping-table">
        <DataTable
          columns={[
            {key: HSLOC_COLUMN.CODE, label: t('mapLocationCodes.fields.code'), width: HSLOC_COLUMN_WIDTH.CODE},
            {key: HSLOC_COLUMN.SYSTEM, label: t('mapLocationCodes.fields.identifierSystem'), width: HSLOC_COLUMN_WIDTH.SYSTEM},
            {key: HSLOC_COLUMN.VALUE, label: t('mapLocationCodes.fields.identifierValue'), width: HSLOC_COLUMN_WIDTH.VALUE},
            {key: HSLOC_COLUMN.HSLOC, label: t('mapLocationCodes.fields.hsloc')},
            {key: HSLOC_COLUMN.REMOVE, label: t('mapLocationCodes.remove'), width: HSLOC_COLUMN_WIDTH.REMOVE}
          ]}
          rows={tableRows}
          getRowKey={getRowKey}
          isRowInvalid={isRowInvalid}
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
      <div ref={actionsRef} className="nhsn-link__mapping-actions">
        <Button
          label={t('mapLocationCodes.add')}
          variant={BUTTON_VARIANT.SECONDARY}
          size={BUTTON_SIZE.SM}
          iconLeft={ICON_NAME.PLUS}
          iconRight={null}
          onClick={rows.addRow}
        />
      </div>
    </Section>
  );
}
