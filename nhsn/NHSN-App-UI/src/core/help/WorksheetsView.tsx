import {useId} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../api/ApiClientContext';
import {Button} from '../fields';
import {useRouter} from '../routing/RouterProvider';
import {
  I18N_NS_ONBOARDING,
  BUTTON_SIZE,
  BUTTON_VARIANT,
  ICON_NAME,
  VENDOR_WORKSHEETS,
  WORKSHEET_DOWNLOAD,
  WORKSHEET_DOWNLOAD_FAILED_KEY
} from '../shared/appConstants';
import {useFileDownload} from '../shared/useFileDownload';
import {HELP_TEXT, ROUTE_WORKSHEET, WORKBOOK_DOWNLOADS, WORKBOOK_STEPS, WORKBOOK_TABS} from './constants';
import {useUserInfo} from './useUserInfo';

export function WorksheetsView() {
  const {t, i18n} = useTranslation(I18N_NS_ONBOARDING);
  const api = useApiClient();
  const {route} = useRouter();
  const {downloading, download} = useFileDownload();
  const user = useUserInfo();
  const lockedId = useId();
  const worksheets = {
    downloadWorkbook: ROUTE_WORKSHEET[route.id] ?? WORKSHEET_DOWNLOAD.FULL,
    downloadFullWorkbook: WORKSHEET_DOWNLOAD.FULL
  };
  const isLocked = (key: (typeof WORKBOOK_DOWNLOADS)[number]) => !user.data?.vendor && VENDOR_WORKSHEETS.includes(worksheets[key].id);
  const anyLocked = WORKBOOK_DOWNLOADS.some(isLocked);

  return (
    <div className="nhsn-link__help-view">
      <p className="nhsn-link__help-text">{t(HELP_TEXT.worksheetsIntro)}</p>
      <ol className="nhsn-link__help-numbered">
        {WORKBOOK_STEPS.map(id => (
          <li key={id}>
            <strong>{t(HELP_TEXT.worksheetsStepVerb(id))}</strong> {t(HELP_TEXT.worksheetsStepText(id))}
          </li>
        ))}
      </ol>

      <div className="nhsn-link__help-tabs-list">
        <div className="nhsn-link__help-tabs-row nhsn-link__help-tabs-row--head" aria-hidden="true">
          <span>{t(HELP_TEXT.worksheetsTabColumn)}</span>
          <span>{t(HELP_TEXT.worksheetsWhoColumn)}</span>
        </div>
        <dl aria-label={t(HELP_TEXT.worksheetsTableLabel)}>
          {WORKBOOK_TABS.map(id => (
            <div key={id} className="nhsn-link__help-tabs-row">
              <dt>{t(HELP_TEXT.workbookTabName(id))}</dt>
              <dd>{t(HELP_TEXT.workbookTabWho(id))}</dd>
            </div>
          ))}
        </dl>
      </div>

      <div className="nhsn-link__help-downloads">
        {WORKBOOK_DOWNLOADS.map(key => (
          <div key={key}>
            <Button
              label={t(HELP_TEXT.worksheetsDownload(key))}
              variant={BUTTON_VARIANT.SECONDARY}
              size={BUTTON_SIZE.SM}
              iconLeft={ICON_NAME.DOWNLOAD}
              iconRight={null}
              disabled={downloading || isLocked(key)}
              ariaDescribedBy={isLocked(key) ? lockedId : undefined}
              onClick={() =>
                void download(
                  () => api.getWorksheet(worksheets[key].id, i18n.language),
                  t(worksheets[key].fileNameKey),
                  t(WORKSHEET_DOWNLOAD_FAILED_KEY)
                )
              }
            />
          </div>
        ))}
        {anyLocked && (
          <p id={lockedId} className="nhsn-link__help-muted">
            {t(HELP_TEXT.worksheetsLocked)}
          </p>
        )}
      </div>
      <p className="nhsn-link__help-muted">{t(HELP_TEXT.worksheetsCsvNote)}</p>
    </div>
  );
}
