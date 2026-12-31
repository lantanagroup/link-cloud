import {useEffect, useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {Button, DataTable, Section, TextField} from '../../../fields';
import type {DataTableColumn, DataTableRow} from '../../../fields';
import {BUTTON_KIND, BUTTON_SIZE, BUTTON_VARIANT, ICON_NAME} from '../../../shared/appConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {useMappingTable} from '../../tasks/useMappingTable';
import {cellPath, ENCOUNTER_FIELD, FIRST_GROUP, rowPath, systemPath} from './encounter.constants';
import {EncounterTargetCell} from './EncounterTargetCell';
import {addRow, encounterTypeValue, patchRow, setSystem} from './mappings';
import type {GroupSectionProps} from './types';

const COLUMN = {CODE: 'code', TARGET: 'target', REMOVE: 'remove'} as const;
const CODE_COLUMN_WIDTH = '40%';
const REMOVE_COLUMN_WIDTH = '56px';

export function EncounterGroupSection({form, group, position, issueRow, onBrowse, onRemoveSystem, onRemoveRow}: GroupSectionProps) {
  const {t} = useTranslation('onboarding');
  const [popupRoot, setPopupRoot] = useState<HTMLDivElement | null>(null);
  const first = position === FIRST_GROUP;
  const rows = group.rows.length > 0 ? group.rows : [{row: {}, index: form.values.mappings?.length ?? 0}];
  const systemError = form.error(systemPath(position));
  const pagerLabels = usePagerLabels(t('mapEncounterCodes.mappings.pagesLabel'));
  const table = useMappingTable({rows, tableRef: {current: popupRoot}});
  const {revealRow} = table;

  useEffect(() => {
    const at = group.rows.findIndex(({index}) => index === issueRow?.index);
    if (at >= 0) {
      revealRow(at);
    }
  }, [issueRow]);

  const actionsRef = useRef<HTMLDivElement>(null);

  const removeRow = (at: number, index: number) => {
    onRemoveRow(index);
    if (at < rows.length - 1) {
      revealRow(at);
    } else {
      actionsRef.current?.querySelector('button')?.focus();
    }
  };

  const columns: DataTableColumn[] = [
    {key: COLUMN.CODE, label: t('mapEncounterCodes.fields.code'), width: CODE_COLUMN_WIDTH},
    {key: COLUMN.TARGET, label: t('mapEncounterCodes.fields.target')},
    {key: COLUMN.REMOVE, label: t('mapEncounterCodes.remove'), width: REMOVE_COLUMN_WIDTH}
  ];

  const tableRows: DataTableRow[] = table.pageIndices.map(at => {
    const {row, index} = rows[at];
    const n = at + 1;
    const title = t('mapEncounterCodes.mappings.rowTitle', {n});
    const codeError = form.error(cellPath(index, ENCOUNTER_FIELD.CODE));
    const targetError = form.error(cellPath(index, ENCOUNTER_FIELD.TARGET));
    return {
      key: String(index),
      invalid: Boolean(codeError || targetError),
      [COLUMN.CODE]: (
        <TextField
          hideLabel
          label={`${t('mapEncounterCodes.fields.code')}, ${title}`}
          placeholder={t('mapEncounterCodes.fields.code')}
          value={row.code ?? ''}
          onChange={code => form.update(rowPath(index), values => patchRow(values, position, index, {code}))}
          onBlur={() => form.touch(cellPath(index, ENCOUNTER_FIELD.CODE))}
          error={codeError}
        />
      ),
      [COLUMN.TARGET]: (
        <EncounterTargetCell
          label={`${t('mapEncounterCodes.fields.target')}, ${title}`}
          value={row.encounterType ?? ''}
          display={row.display}
          error={targetError}
          popupContainer={popupRoot}
          onSelect={code => {
            form.update(rowPath(index), values =>
              patchRow(values, position, index, {
                encounterType: encounterTypeValue(code),
                display: code.display
              })
            );
            form.touch(cellPath(index, ENCOUNTER_FIELD.TARGET));
          }}
          onClear={() => {
            form.update(rowPath(index), values => patchRow(values, position, index, {encounterType: '', display: ''}));
            form.touch(cellPath(index, ENCOUNTER_FIELD.TARGET));
          }}
          onBlur={() => form.touch(cellPath(index, ENCOUNTER_FIELD.TARGET))}
        />
      ),
      [COLUMN.REMOVE]:
        rows.length > 1 ? (
          <span className="nhsn-link__mapping-remove">
            <Button
              kind={BUTTON_KIND.ICON}
              icon={ICON_NAME.TRASH}
              label={t('mapEncounterCodes.removeRow', {n})}
              onClick={() => removeRow(at, index)}
            />
          </span>
        ) : null
    };
  });

  return (
    <Section
      overline={first ? undefined : t('mapEncounterCodes.group.overline')}
      title={first ? t('mapEncounterCodes.mappings.title') : t('mapEncounterCodes.group.label', {n: position + 1})}
      description={first ? t('mapEncounterCodes.mappings.body') : undefined}
      action={
        first ? (
          <Button
            variant={BUTTON_VARIANT.TERTIARY}
            size={BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.LIST}
            iconRight={null}
            label={t('mapEncounterCodes.viewReference')}
            onClick={onBrowse}
          />
        ) : (
          <Button
            variant={BUTTON_VARIANT.TERTIARY}
            size={BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.TRASH}
            iconRight={null}
            label={t('mapEncounterCodes.removeSystem')}
            onClick={() => onRemoveSystem(position)}
          />
        )
      }>
      <div data-code-system>
        <TextField
          label={t('mapEncounterCodes.fields.system')}
          value={group.system}
          onChange={system => form.update(systemPath(position), values => setSystem(values, position, system))}
          onBlur={() => form.touch(systemPath(position))}
          placeholder={t('mapEncounterCodes.fieldSystemPlaceholder')}
          error={systemError}
        />
      </div>
      <div
        ref={setPopupRoot}
        role="group"
        aria-label={t('mapEncounterCodes.mappings.groupTitle')}
        className="nhsn-link__encounter-mappings nhsn-link__mapping-table">
        <p className="nhsn-link__encounter-table-label">{t('mapEncounterCodes.mappings.groupTitle')}</p>
        <DataTable
          columns={columns}
          rows={tableRows}
          getRowKey={row => String(row.key)}
          isRowInvalid={row => row.invalid === true}
          emptyLabel={t('mapEncounterCodes.fields.code')}
          paging={{
            page: table.page,
            pageSize: table.pageSize,
            totalCount: table.totalCount,
            onPageChange: table.setPage,
            labels: pagerLabels
          }}
        />
      </div>
      <div ref={actionsRef} className="nhsn-link__mapping-actions">
        <Button
          variant={BUTTON_VARIANT.SECONDARY}
          size={BUTTON_SIZE.SM}
          iconLeft={ICON_NAME.PLUS}
          iconRight={null}
          label={t('mapEncounterCodes.add')}
          onClick={() => {
            form.update(ENCOUNTER_FIELD.MAPPINGS, values => addRow(values, position));
            revealRow(rows.length);
          }}
        />
      </div>
    </Section>
  );
}
