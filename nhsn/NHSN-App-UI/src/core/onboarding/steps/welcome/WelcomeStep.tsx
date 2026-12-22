import {useId, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {Accordion, Button, Chip, Dialog, Link} from '../../../fields';
import {ROUTE_ID} from '../../../routing/constants';
import {useRouter} from '../../../routing/RouterProvider';
import {
  CHIP_TONE,
  DIALOG_PLACEMENT,
  WELCOME_EXPECT_TOPICS,
  WELCOME_EXPERT_KINDS,
  WELCOME_TEAM_TOPICS
} from '../../../shared/appConstants';
import type {IconName} from '../../../fields';
import type {SupportKind} from '../../../shared/appConstants';
import './WelcomeStep.css';

const HELP_FAQ_COUNT = 5;
const EXPERT_ICON_SIZE = 16;

const EXPERT_ICON: Record<SupportKind, IconName> = {
  mapping: 'expertMapping',
  it: 'expertItEhr',
  clinical: 'expertQuality'
};

/** The flow's landing screen, on `/welcome`. */
export function WelcomeStep() {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const headingId = useId();
  const [helpOpen, setHelpOpen] = useState(false);

  const openHelp = () => setHelpOpen(true);

  const faqs = Array.from({length: HELP_FAQ_COUNT}, (_, index) => ({
    title: t(`help.faqs.${index + 1}.q`),
    content: <p>{t(`help.faqs.${index + 1}.a`)}</p>
  }));

  return (
    <div className="nhsn-link__welcome">
      <main className="nhsn-link__welcome-main" aria-labelledby={headingId}>
        <div className="nhsn-link__welcome-title-row">
          <h1 id={headingId}>{t('welcome.title')}</h1>
          <Button
            variant="tertiary"
            size="sm"
            iconLeft="help"
            iconRight={null}
            label={t('help.label')}
            onClick={openHelp}
          />
        </div>

        <section>
          <h2>{t('welcome.expect.title')}</h2>
          <div className="nhsn-link__welcome-expect">
            {WELCOME_EXPECT_TOPICS.map(topic => (
              <section key={topic}>
                <h3>{t(`welcome.expect.${topic}.title`)}</h3>
                <p>{t(`welcome.expect.${topic}.body`)}</p>
              </section>
            ))}
          </div>
        </section>

        <section>
          <h2>{t('welcome.team.title')}</h2>
          <p>{t('welcome.team.body')}</p>
          <div className="nhsn-link__welcome-team">
            {WELCOME_TEAM_TOPICS.map(topic => {
              const link = t(`welcome.team.${topic}.link`);
              return (
                <section key={topic}>
                  <h3>{t(`welcome.team.${topic}.title`)}</h3>
                  <p>{t(`welcome.team.${topic}.body`)}</p>
                  {topic === 'experts' && (
                    <ul className="nhsn-link__welcome-experts">
                      {WELCOME_EXPERT_KINDS.map(kind => (
                        <li key={kind}>
                          <Chip tone={CHIP_TONE.PLAIN} icon={EXPERT_ICON[kind]} iconSize={EXPERT_ICON_SIZE} label={t(`welcome.experts.${kind}`)} />
                        </li>
                      ))}
                    </ul>
                  )}
                  <div className="nhsn-link__welcome-more">
                    <span className="nhsn-link__welcome-more-label">{t('welcome.learnMore')}</span>
                    <Link label={link} onClick={openHelp} />
                  </div>
                </section>
              );
            })}
          </div>
        </section>

        <div className="nhsn-link__welcome-cta">
          <Button
            label={t('welcome.getStarted')}
            onClick={() => void navigate({to: {id: ROUTE_ID.DASHBOARD}})}
          />
        </div>
      </main>

      <Dialog
        open={helpOpen}
        title={t('help.region')}
        closeLabel={t('common:actions.close')}
        placement={DIALOG_PLACEMENT.SIDE}
        onClose={() => setHelpOpen(false)}>
        <Accordion items={faqs} />
      </Dialog>
    </div>
  );
}

export default WelcomeStep;
