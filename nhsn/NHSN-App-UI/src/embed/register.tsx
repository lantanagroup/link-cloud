import React from 'react';
import {createRoot, Root} from 'react-dom/client';
import {AppRoot} from '../core/AppRoot';
import {BffApiClient} from '../core/api/BffApiClient';
import {ensureI18nInitialized} from '../core/localization/i18n';
import {DEFAULT_API_BASE_URL, HOST_ATTRIBUTE} from '../core/routing/constants';
import {createHostBridge, defaultEmbedBaseUrl, routingMode, type HostBridge} from '../core/routing/hostBridge';
import '../styles.scss';

/**
 * The embed entry point.
 *
 * Imports from `core/` only. Anything reachable from this file ends up in
 * `dist/embed/nhsn-link.js` and therefore runs inside the CDC NHSN App with
 * their user's session — which is why `shell/` must never appear in this
 * import graph. The bundle-boundary test asserts it on the built artifact.
 */
class NhsnLinkElement extends HTMLElement {
  private root?: Root;
  private readonly bridge: HostBridge = createHostBridge(this);

  static get observedAttributes() {
    return Object.values(HOST_ATTRIBUTE);
  }

  /** Navigates to a path under baseurl; a path outside it is ignored. */
  navigate(path: string) {
    return this.bridge.navigate(path);
  }

  /** Saves the open task; resolves false if the user must stay. */
  canLeave() {
    return this.bridge.canLeave();
  }

  attributeChangedCallback() {
    this.renderComponent();
  }

  connectedCallback() {
    if (!this.root) {
      this.root = createRoot(this);
    }
    this.renderComponent();
  }

  disconnectedCallback() {
    this.root?.unmount();
    this.root = undefined;
  }

  private renderComponent() {
    if (!this.root) {
      return;
    }

    const routing = routingMode(this.getAttribute(HOST_ATTRIBUTE.ROUTING));
    const baseUrl = this.getAttribute(HOST_ATTRIBUTE.BASE_URL) || defaultEmbedBaseUrl(routing);
    const apiBaseUrl = this.getAttribute(HOST_ATTRIBUTE.API_BASE_URL) || DEFAULT_API_BASE_URL;
    const locale = this.getAttribute(HOST_ATTRIBUTE.LOCALE) || undefined;

    // The composition root: core never constructs a client.
    const client = new BffApiClient(apiBaseUrl);

    void ensureI18nInitialized({apiBaseUrl, locale}).then(() => {
      this.root?.render(
        <AppRoot
          client={client}
          baseUrl={baseUrl}
          locale={locale}
          routing={routing}
          onRouteChange={this.bridge.onRouteChange}
          onDirtyChange={this.bridge.onDirtyChange}
          handleRef={this.bridge.handle}
        />
      );
    });
  }
}

if (!customElements.get('nhsn-link')) {
  customElements.define('nhsn-link', NhsnLinkElement);
}

export {NHSNLink} from '../core/NHSNLink';
