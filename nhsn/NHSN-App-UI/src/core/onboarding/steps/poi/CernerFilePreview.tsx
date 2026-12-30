import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {CernerCensusFile, CensusPatient} from '../../../api/contracts';
import {DataTable, Dialog, type DataTableRow} from '../../../fields';
import {CensusDownloadButton} from './CensusDownloadButton';
import {formatTimestamp} from '../../../shared/formatTimestamp';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {CERNER_PREVIEW_COLUMN, CERNER_PREVIEW_PAGE_SIZE} from './constants';

export interface CernerFilePreviewProps {
  file: CernerCensusFile | null;
  readOn?: string;
  onClose: () => void;
}

const getRowKey = (row: DataTableRow) => String(row[CERNER_PREVIEW_COLUMN.ID]);

export function CernerFilePreview({file, readOn, onClose}: CernerFilePreviewProps) {
  const {t, i18n} = useTranslation('onboarding');
  const pagerLabels = usePagerLabels(t('poi.cerner.preview.pagesLabel'));
  const [page, setPage] = useState(1);

  const toRow = ({id, lastName, firstName, admitDate}: CensusPatient): DataTableRow => ({
    [CERNER_PREVIEW_COLUMN.ID]: id,
    [CERNER_PREVIEW_COLUMN.LAST_NAME]: lastName ?? '',
    [CERNER_PREVIEW_COLUMN.FIRST_NAME]: firstName ?? '',
    [CERNER_PREVIEW_COLUMN.ADMIT_DATE]: admitDate ? formatTimestamp(admitDate, i18n.language) : ''
  });

  const close = () => {
    setPage(1);
    onClose();
  };

  const patients = file?.patients ?? [];
  const start = (page - 1) * CERNER_PREVIEW_PAGE_SIZE;

  return (
    <Dialog open={file !== null} title={t('poi.cerner.preview.title', {file: file?.fileName ?? ''})} closeLabel={t('poi.cerner.preview.close')}
      footer={file ? <CensusDownloadButton cerner fileName={file.fileName} /> : undefined}
      onClose={close}>
      {file && readOn && (
        <p className="nhsn-link__task-hint">
          {t('poi.cerner.preview.queriedAt', {time: formatTimestamp(readOn, i18n.language)})} · {t('poi.cerner.preview.patientCount', {total: file.patientCount})}
        </p>
      )}
      <DataTable
        columns={[
          {key: CERNER_PREVIEW_COLUMN.ID, label: t('poi.cerner.preview.columns.id')},
          {key: CERNER_PREVIEW_COLUMN.LAST_NAME, label: t('poi.cerner.preview.columns.lastName')},
          {key: CERNER_PREVIEW_COLUMN.FIRST_NAME, label: t('poi.cerner.preview.columns.firstName')},
          {key: CERNER_PREVIEW_COLUMN.ADMIT_DATE, label: t('poi.cerner.preview.columns.admitDate')}
        ]}
        rows={patients.slice(start, start + CERNER_PREVIEW_PAGE_SIZE).map(toRow)}
        getRowKey={getRowKey}
        emptyLabel={t('poi.cerner.preview.empty')}
        paging={{page, pageSize: CERNER_PREVIEW_PAGE_SIZE, totalCount: patients.length, onPageChange: setPage, labels: pagerLabels}}
      />
    </Dialog>
  );
}
