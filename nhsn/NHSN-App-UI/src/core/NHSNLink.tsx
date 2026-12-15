import React, { useEffect, useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useApiClient } from './api/ApiClientContext';
import {
  NavigationItem,
  NavigationRail,
  NavigationSection,
} from './NavigationRail';
import { ConfigurationScreen } from './ConfigurationScreen';
import { Home } from './Home';
import { OnboardingProvider } from './onboarding/OnboardingProvider';
import { OnboardingStepsNav, StepHost } from './onboarding/StepHost';
import {
  normalizeBaseUrl,
  readRoutePath,
  writeRoutePath,
  type RoutingMode,
} from './onboarding/navigation';
import './NHSNLink.css';
import { setAppLocale } from './localization/i18n';

export interface NHSNLinkProps {
  baseUrl?: string;
  locale?: string;
  /**
   * Which part of the URL carries the route. 'path' (the default) for a page
   * we own; 'hash' when embedded in a host page whose pathname is not ours to
   * change. See navigation.ts.
   */
  routing?: RoutingMode;
}

type RouteName = 'home' | 'onboarding' | 'configuration';

const routePathMap: Record<RouteName, string> = {
  home: '/',
  onboarding: '/onboarding',
  configuration: '/configuration',
};

/**
 * The component both builds render.
 *
 * Takes no API client and no user: the client is injected at each entry
 * point's composition root, and the user context is server-observed. There is
 * deliberately no prop by which a caller can assert a facility or a role.
 */
export function NHSNLink({ baseUrl = '/', locale, routing = 'path' }: NHSNLinkProps) {
  const { t } = useTranslation('common');
  const api = useApiClient();
  const queryClient = useQueryClient();
  const {
    data: userInfo,
    isLoading: loading,
    error: userInfoError,
  } = useQuery({
    queryKey: ['userInfo'],
    queryFn: () => api.getUserInfo(),
    staleTime: Infinity,
  });

  const previousApiRef = useRef(api);
  useEffect(() => {
    if (previousApiRef.current === api) {
      return;
    }
    previousApiRef.current = api;
    void queryClient.invalidateQueries({ queryKey: ['userInfo'] });
  }, [api, queryClient]);

  const error = userInfoError
    ? userInfoError instanceof Error
      ? userInfoError.message
      : t('errors.unexpected')
    : null;
  const [route, setRoute] = useState<RouteName>('home');
  const normalizedBaseUrl = useMemo(() => normalizeBaseUrl(baseUrl), [baseUrl]);

  useHintTooltips();

  useEffect(() => {
    const syncRoute = () => {
      const routePath = readRoutePath(routing);
      // Not ours (a host anchor in hash mode) - stay where we are.
      if (routePath !== undefined) {
        setRoute(resolveRoute(routePath, normalizedBaseUrl));
      }
    };
    syncRoute();
    window.addEventListener('popstate', syncRoute);
    return () => window.removeEventListener('popstate', syncRoute);
  }, [normalizedBaseUrl, routing]);

  useEffect(() => {
    void setAppLocale(locale);
  }, [locale]);

  const onboardingRevisitEnabled = Boolean(userInfo?.capabilities?.onboardingRevisit);

  const navigationSections = useMemo<NavigationSection[]>(() => {
    if (!userInfo || userInfo.accessState !== 'Allowed') {
      return [];
    }

    const facilityItems: NavigationItem[] = userInfo.isOnboarded
      ? [
          { key: 'home', label: t('navigation.home') },
          // Only present once onboarding already completed, and only behind the
          // OnboardingRevisit capability -- with it off, onboarding stays a one-way door.
          ...(onboardingRevisitEnabled
            ? [{ key: 'onboarding' as const, label: t('navigation.onboarding') }]
            : []),
          { key: 'configuration', label: t('navigation.configuration') },
        ]
      : [{ key: 'onboarding', label: t('navigation.onboarding') }];

    return [{ heading: t('navigation.facility'), items: facilityItems }];
  }, [t, userInfo, onboardingRevisitEnabled]);

  if (loading) {
    return (
      <div className="nhsn-link__state">{t('state.loadingUserContext')}</div>
    );
  }

  if (error) {
    return <div className="nhsn-link__state">{error}</div>;
  }

  if (!userInfo) {
    return <div className="nhsn-link__state">{t('state.noUserContext')}</div>;
  }

  if (userInfo.accessState === 'MissingRequiredRole') {
    return (
      <div className="nhsn-link__state">
        <div className="nhsn-link__state-card">
          <h2>{t('auth.missingAccessTitle')}</h2>
          <p>{t('auth.missingAccessDescription')}</p>
          {userInfo.accessRequestUrl && (
            <p>
              <a
                href={userInfo.accessRequestUrl}
                target="_blank"
                rel="noreferrer">
                {t('actions.submitRequest')}
              </a>
            </p>
          )}
        </div>
      </div>
    );
  }

  if (userInfo.accessState === 'MissingFacility' || !userInfo.hasFacility) {
    return (
      <div className="nhsn-link__state">
        <div className="nhsn-link__state-card">
          <h2>{t('auth.missingFacilityTitle')}</h2>
          <p>{t('auth.missingFacilityDescription')}</p>
        </div>
      </div>
    );
  }

  function navigateTo(nextRoute: RouteName) {
    writeRoutePath(buildPath(nextRoute, normalizedBaseUrl), routing);
    setRoute(nextRoute);
  }

  // Onboarding stays mounted past completion only when the facility is revisiting it
  // deliberately (routed to /onboarding) under the OnboardingRevisit capability -- otherwise,
  // once isOnboarded flips true, onboarding is a one-way door straight to the main shell.
  const showOnboarding = !userInfo.isOnboarded || (onboardingRevisitEnabled && route === 'onboarding');

  return (
    <div className="nhsn-link">
      {showOnboarding ? (
        <OnboardingProvider
          user={userInfo}
          baseUrl={normalizedBaseUrl}
          routing={routing}
          onGoHome={async () => {
            // isOnboarded flipping true happens server-side; the staleTime: Infinity
            // userInfo query above never learns that on its own. Re-checking it here
            // is the gate: only navigate once it actually reports onboarded, otherwise
            // stay on the current step.
            try {
              const refreshed = await api.getUserInfo();
              queryClient.setQueryData(['userInfo'], refreshed);
              if (refreshed.isOnboarded) {
                navigateTo('home');
              }
            } catch {
              // Could not confirm onboarding status -- stay put rather than navigate.
            }
          }}>
          <div className="nhsn-link__layout">
            <NavigationRail
              title={t('app.linkTitle')}
              sections={[]}
              activeRoute={route}
              onNavigate={navigateTo}
              userName={userInfo.name}
              userEmail={userInfo.email}
              facilityName={userInfo.facilityName}
              facilityId={userInfo.facilityId}
              stepsSection={<OnboardingStepsNav />}
            />

            <main className="nhsn-link__grid">
              <StepHost />
            </main>
          </div>
        </OnboardingProvider>
      ) : (
        <div className="nhsn-link__layout">
          <NavigationRail
            title={t('app.linkTitle')}
            sections={navigationSections}
            activeRoute={route}
            onNavigate={navigateTo}
            userName={userInfo.name}
            userEmail={userInfo.email}
            facilityName={userInfo.facilityName}
            facilityId={userInfo.facilityId}
          />

          <main className="nhsn-link__grid">
            {/* Reaching this branch with route === 'onboarding' only happens with the
                OnboardingRevisit capability off (or a stale link) after completion --
                falls back to Home rather than rendering nothing. */}
            {(route === 'home' || route === 'onboarding') && <Home userInfo={userInfo} />}
            {route === 'configuration' && userInfo.isOnboarded && (
              <ConfigurationScreen />
            )}
          </main>
        </div>
      )}
    </div>
  );
}

export default NHSNLink;

function resolveRoute(pathname: string, baseUrl: string): RouteName {
  const withoutBase =
    baseUrl !== '/' && pathname.startsWith(baseUrl)
      ? pathname.slice(baseUrl.length) || '/'
      : pathname;

  if (
    withoutBase === routePathMap.onboarding ||
    withoutBase.startsWith(`${routePathMap.onboarding}/`)
  ) {
    return 'onboarding';
  }
  if (withoutBase === routePathMap.configuration) {
    return 'configuration';
  }
  return 'home';
}

const FIELD_HINT_OPEN_CLASS = 'k-form-field--hint-open';
const INFO_ICON_OPEN_CLASS = 'info-icon--open';
const OPEN_SELECTOR = `.${FIELD_HINT_OPEN_CLASS}, .${INFO_ICON_OPEN_CLASS}`;
const HINT_LABEL_SELECTOR = '.k-form-field:has(.k-form-hint) .k-label';
const HOVER_SUPPRESSED_CLASS = 'nhsn-link__hint-hover-suppressed';

function closeAllHintsExcept(keep: Element | null) {
  document.querySelectorAll(OPEN_SELECTOR).forEach((el) => {
    if (el !== keep) {
      el.classList.remove(FIELD_HINT_OPEN_CLASS, INFO_ICON_OPEN_CLASS);
      el.classList.add(HOVER_SUPPRESSED_CLASS);
    }
  });
}

let suppressHintFocusHandling = false;

function reannounceOnReopen(trigger: HTMLElement) {
  if (document.activeElement !== trigger) {
    return;
  }
  suppressHintFocusHandling = true;
  trigger.blur();
  window.setTimeout(() => {
    trigger.focus();
    suppressHintFocusHandling = false;
  }, 50);
}

function stripHintDescribedBy(control: Element, hintId: string) {
  const describedBy = control.getAttribute('aria-describedby');
  if (!describedBy) {
    return;
  }
  const tokens = describedBy.split(/\s+/).filter(Boolean);
  if (!tokens.includes(hintId)) {
    return;
  }
  const withoutHint = tokens.filter((token) => token !== hintId).join(' ');
  if (withoutHint) {
    control.setAttribute('aria-describedby', withoutHint);
  } else {
    control.removeAttribute('aria-describedby');
  }
}

function toggleFieldHint(field: Element) {
  const isOpen = field.classList.contains(FIELD_HINT_OPEN_CLASS);
  closeAllHintsExcept(isOpen ? null : field);
  field.classList.toggle(FIELD_HINT_OPEN_CLASS, !isOpen);
  if (isOpen) {
    return;
  }
  field.classList.remove(HOVER_SUPPRESSED_CLASS);
  const trigger = field.querySelector<HTMLElement>('.nhsn-link__hint-trigger');
  if (trigger) {
    reannounceOnReopen(trigger);
  }
}

/**
 * The "?" badge is CSS-generated content (`.k-label::after`) and can never be
 * focusable, so this injects a real `<button>` into each hinted label instead.
 * Kept in sync via a MutationObserver since steps mount new fields on navigation.
 */
function useHintLabelFocusability() {
  useEffect(() => {
    function tagLabels(root: ParentNode) {
      root.querySelectorAll<HTMLLabelElement>(HINT_LABEL_SELECTOR).forEach((label) => {
        if (label.dataset.hintTrigger === 'true') {
          return;
        }
        label.dataset.hintTrigger = 'true';

        const fieldLabelText = label.textContent?.trim() ?? '';

        const hintId = label.htmlFor ? `${label.htmlFor}_hint` : undefined;
        const hintText = hintId ? document.getElementById(hintId)?.textContent ?? '' : '';
        const bubbleId = label.htmlFor ? `${label.htmlFor}_hint_bubble` : undefined;

        const control = label.htmlFor ? document.getElementById(label.htmlFor) : null;
        if (control && hintId) {
          control.dataset.stripHintId = hintId;
          stripHintDescribedBy(control, hintId);
        }

        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'nhsn-link__hint-trigger';
        button.setAttribute('aria-label', fieldLabelText);
        if (bubbleId) {
          button.setAttribute('aria-describedby', bubbleId);
        }
        button.appendChild(document.createTextNode('?'));

        const bubble = document.createElement('span');
        bubble.className = 'nhsn-link__hint-trigger-bubble';
        bubble.setAttribute('role', 'tooltip');
        bubble.setAttribute('aria-hidden', 'true');
        if (bubbleId) {
          bubble.id = bubbleId;
        }
        bubble.textContent = hintText;
        button.appendChild(bubble);

        label.insertAdjacentElement('afterend', button);
      });
    }

    tagLabels(document);
    const observer = new MutationObserver((mutations) => {
      let sawNewNodes = false;
      mutations.forEach((mutation) => {
        if (mutation.type === 'attributes') {
          const target = mutation.target as HTMLElement;
          const hintId = target.dataset.stripHintId;
          if (hintId) {
            stripHintDescribedBy(target, hintId);
          }
          return;
        }
        if (mutation.addedNodes.length > 0) {
          sawNewNodes = true;
        }
      });
      if (sawNewNodes) {
        tagLabels(document);
      }
    });
    observer.observe(document.body, {
      childList: true,
      subtree: true,
      attributes: true,
      attributeFilter: ['aria-describedby']
    });
    return () => observer.disconnect();
  }, []);
}

function resolveTrigger(target: Element): {fieldTrigger: Element | null; infoIconTrigger: Element | null} {
  const label = target.closest('.k-label, .nhsn-link__hint-trigger');
  const field = label?.closest('.k-form-field') ?? null;
  const fieldTrigger = field?.querySelector('.k-form-hint, .nhsn-link__hint-trigger') ? field : null;
  const infoIconTrigger = target.closest('.info-icon');
  return {fieldTrigger, infoIconTrigger};
}

function useHintTooltips() {
  useHintLabelFocusability();
  useEffect(() => {
    function handleClick(event: MouseEvent) {
      const target = event.target as Element | null;
      if (!target) {
        return;
      }

      const {fieldTrigger, infoIconTrigger} = resolveTrigger(target);
      const trigger = fieldTrigger ?? infoIconTrigger;
      if (!trigger) {
        if (!target.closest('.k-form-hint, .tooltip-bubble')) {
          closeAllHintsExcept(null);
        }
        return;
      }

      event.preventDefault();
      event.stopPropagation();

      if (fieldTrigger) {
        toggleFieldHint(fieldTrigger);
      } else {
        const isOpen = trigger.classList.contains(INFO_ICON_OPEN_CLASS);
        closeAllHintsExcept(isOpen ? null : trigger);
        trigger.classList.toggle(INFO_ICON_OPEN_CLASS, !isOpen);
        if (!isOpen) {
          trigger.classList.remove(HOVER_SUPPRESSED_CLASS);
          reannounceOnReopen(trigger as HTMLElement);
        }
      }
    }

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        closeAllHintsExcept(null);
      }
    }

    function handleMouseOut(event: MouseEvent) {
      const target = event.target as Element | null;
      const holder = target?.closest(`.${HOVER_SUPPRESSED_CLASS}`);
      if (!holder) {
        return;
      }
      const related = event.relatedTarget as Node | null;
      if (related && holder.contains(related)) {
        return;
      }
      holder.classList.remove(HOVER_SUPPRESSED_CLASS);
    }

    function handleFocusIn(event: FocusEvent) {
      if (suppressHintFocusHandling) {
        return;
      }
      const target = event.target as Element | null;
      if (!target) {
        return;
      }
      const {fieldTrigger, infoIconTrigger} = resolveTrigger(target);
      const trigger = fieldTrigger ?? infoIconTrigger;
      if (!trigger) {
        return;
      }
      if (!target.matches(':focus-visible')) {
        return;
      }
      const openClass = fieldTrigger ? FIELD_HINT_OPEN_CLASS : INFO_ICON_OPEN_CLASS;
      closeAllHintsExcept(trigger);
      trigger.classList.add(openClass);
      trigger.classList.remove(HOVER_SUPPRESSED_CLASS);
    }

    function handleFocusOut(event: FocusEvent) {
      if (suppressHintFocusHandling) {
        return;
      }
      const target = event.target as Element | null;
      if (!target) {
        return;
      }
      const {fieldTrigger, infoIconTrigger} = resolveTrigger(target);
      if (!fieldTrigger && !infoIconTrigger) {
        return;
      }
      closeAllHintsExcept(null);
    }

    document.addEventListener('click', handleClick, true);
    document.addEventListener('keydown', handleKeyDown);
    document.addEventListener('mouseout', handleMouseOut);
    document.addEventListener('focusin', handleFocusIn);
    document.addEventListener('focusout', handleFocusOut);
    return () => {
      document.removeEventListener('click', handleClick, true);
      document.removeEventListener('keydown', handleKeyDown);
      document.removeEventListener('mouseout', handleMouseOut);
      document.removeEventListener('focusin', handleFocusIn);
      document.removeEventListener('focusout', handleFocusOut);
    };
  }, []);
}

function buildPath(route: RouteName, baseUrl: string): string {
  const routePath = routePathMap[route];
  if (baseUrl === '/') {
    return routePath;
  }
  return routePath === '/' ? baseUrl : `${baseUrl}${routePath}`;
}
