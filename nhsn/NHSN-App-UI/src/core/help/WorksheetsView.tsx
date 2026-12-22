import {useId} from 'react';
import {useTranslation} from 'react-i18next';
import {Button} from '../fields';
import {I18N_NS_ONBOARDING, NEW_BUTTON_SIZE, NEW_BUTTON_VARIANT} from '../shared/appConstants';
import {HELP_TEXT, WORKBOOK_DOWNLOADS, WORKBOOK_STEPS, WORKBOOK_TABS} from './constants';

/**
 * How worksheets work: the three steps, which tab of the workbook each person fills in, and the workbook downloads.
 * The BFF serves no workbook yet, so the downloads are disabled and say so.
 */
export function WorksheetsView() {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  const unavailableId = useId();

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
              variant={NEW_BUTTON_VARIANT.SECONDARY}
              size={NEW_BUTTON_SIZE.SM}
              iconLeft="download"
              iconRight={null}
              disabled
              ariaDescribedBy={unavailableId}
              onClick={() => undefined}
            />
          </div>
        ))}
        <p id={unavailableId} className="nhsn-link__help-muted">
          {t(HELP_TEXT.worksheetsUnavailable)}
        </p>
      </div>
      <p className="nhsn-link__help-muted">{t(HELP_TEXT.worksheetsCsvNote)}</p>
    </div>
  );
}
