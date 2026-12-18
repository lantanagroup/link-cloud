import {useId, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {LuCircleHelp} from 'react-icons/lu';
import {Button, Dialog, Drawer, Link, SupportTag} from '../../../fields';
import {DrawerLinkIcon} from '../../../shared/icons';
import {ROUTE_ID} from '../../../routing/constants';
import {useRouter} from '../../../routing/RouterProvider';
import {
  DIALOG_PLACEMENT,
  WELCOME_EXPECT_TOPICS,
  WELCOME_EXPERT_KINDS,
  WELCOME_TEAM_TOPICS
} from '../../../shared/appConstants';
import './WelcomeStep.css';

const HELP_FAQ_COUNT = 5;
const LEARN_MORE_ICON_SIZE = 24;
const EXPERT_ICON_SIZE = 16;
const FAQS_TAB = 'faqs';
const HSLOC_TAB = 'hsloc';
const WORKSHEETS_TAB = 'worksheets';

type TeamTopic = (typeof WELCOME_TEAM_TOPICS)[number];

/** Each Learn more chip opens the help drawer on the tab that covers its topic. */
const TOPIC_TAB: Record<TeamTopic, typeof FAQS_TAB | typeof WORKSHEETS_TAB> = {
  worksheets: WORKSHEETS_TAB,
  experts: FAQS_TAB,
  faq: FAQS_TAB
};

/** The flow's landing screen, on `/welcome`. */
export function WelcomeStep() {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const headingId = useId();
  const [helpOpen, setHelpOpen] = useState(false);
  const [helpTab, setHelpTab] = useState<string>(FAQS_TAB);

  const openHelp = (tab: string) => {
    setHelpTab(tab);
    setHelpOpen(true);
  };

  const tabs = [t('help.tabs.faqs'), t('help.tabs.hsloc'), t('help.tabs.worksheets')];
  const tabKeys = [FAQS_TAB, HSLOC_TAB, WORKSHEETS_TAB];
  const faqs = Array.from({length: HELP_FAQ_COUNT}, (_, index) => ({
    q: t(`help.faqs.${index + 1}.q`),
    a: t(`help.faqs.${index + 1}.a`)
  }));

  return (
    <div className="nhsn-link__welcome">
      <main className="nhsn-link__welcome-main" aria-labelledby={headingId}>
        <div className="nhsn-link__welcome-title-row">
          <h1 id={headingId}>{t('welcome.title')}</h1>
          <Button
            kind="text"
            variant="tertiary"
            size="sm"
            iconLeft={LuCircleHelp}
            iconRight={null}
            label={t('help.label')}
            onClick={() => openHelp(FAQS_TAB)}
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
                          <SupportTag kind={kind} iconSize={EXPERT_ICON_SIZE} label={t(`welcome.experts.${kind}`)} />
                        </li>
                      ))}
                    </ul>
                  )}
                  <div className="nhsn-link__welcome-more">
                    <Link
                      icon={DrawerLinkIcon}
                      iconSize={LEARN_MORE_ICON_SIZE}
                      prefix={t('welcome.learnMore')}
                      label={link}
                      ariaLabel={t('welcome.learnMoreAbout', {topic: link})}
                      onClick={() => openHelp(TOPIC_TAB[topic])}
                    />
                  </div>
                </section>
              );
            })}
          </div>
        </section>

        <div className="nhsn-link__welcome-cta">
          <Button
            label={t('welcome.getStarted')}
            minWidth={305}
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
        <Drawer
          inline
          height="100%"
          ariaLabel={t('help.region')}
          tabs={tabs}
          activeTab={tabs[tabKeys.indexOf(helpTab)] ?? tabs[0]}
          onTabChange={tab => setHelpTab(tabKeys[tabs.indexOf(tab)] ?? FAQS_TAB)}
          faqs={faqs}>
          {helpTab !== FAQS_TAB && <p>{t('help.comingSoon')}</p>}
        </Drawer>
      </Dialog>
    </div>
  );
}

export default WelcomeStep;
