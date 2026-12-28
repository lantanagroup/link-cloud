import {useId} from 'react';
import {useTranslation} from 'react-i18next';
import {Button, Chip, Link} from '../../../fields';
import {HelpButton, useHelp} from '../../../help';
import {ROUTE_ID} from '../../../routing/constants';
import {useRouter} from '../../../routing/RouterProvider';
import {CHIP_TONE, EXPERT_ICON, WELCOME_EXPECT_TOPICS, WELCOME_EXPERT_KINDS, WELCOME_TEAM_TOPICS} from '../../../shared/appConstants';
import type {HelpTab} from '../../../shared/types';
import './WelcomeStep.css';

const EXPERT_ICON_SIZE = 16;

type TeamTopic = (typeof WELCOME_TEAM_TOPICS)[number];

/** Each Learn more chip opens the help drawer on the tab that covers its topic. */
const TOPIC_TAB: Record<TeamTopic, HelpTab> = {
  worksheets: 'worksheets',
  experts: 'experts',
  faq: 'faqs'
};

/** The flow's landing screen, on `/onboarding/welcome`. */
export function WelcomeStep() {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const headingId = useId();
  const help = useHelp();

  return (
    <div className="nhsn-link__welcome">
      <main className="nhsn-link__welcome-main" aria-labelledby={headingId}>
        <div className="nhsn-link__welcome-title-row">
          <h1 id={headingId}>{t('welcome.title')}</h1>
          <HelpButton />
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
                    <Link
                      label={link}
                      ariaLabel={t('welcome.learnMoreAbout', {topic: link})}
                      onClick={() => help.open({view: TOPIC_TAB[topic]})}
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
            onClick={() => void navigate({to: {id: ROUTE_ID.DASHBOARD}})}
          />
        </div>
      </main>
    </div>
  );
}

export default WelcomeStep;
