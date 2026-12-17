import React from "react";
import { createRoot, Root } from "react-dom/client";
import { AppRoot } from "../core/AppRoot";
import { BffApiClient } from "../core/api/BffApiClient";
import { ensureI18nInitialized } from "../core/localization/i18n";
import { isRoutingMode } from "../core/onboarding/navigation";
import "../styles.scss";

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

  static get observedAttributes() {
    return ["baseurl", "apibaseurl", "locale", "routing"];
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

    // Hash by default: the host page's pathname carries a per-module prefix
    // (`/ps1500/…`) and resolves the host's own relative links, so it is not
    // ours to change. `routing="path"` restores pathname routing for a host
    // that mounts us at a path it serves.
    const routingAttribute = this.getAttribute("routing");
    const routing = isRoutingMode(routingAttribute) ? routingAttribute : "hash";
    // In hash mode the base sits inside the fragment, where nothing else
    // lives, so it needs no prefix of its own.
    const baseUrl =
      this.getAttribute("baseurl") || (routing === "hash" ? "/" : "/nhsnlink");
    const apiBaseUrl = this.getAttribute("apibaseurl") || "/api";
    const locale = this.getAttribute("locale") || undefined;

    // The composition root: core never constructs a client.
    const client = new BffApiClient(apiBaseUrl);

    void ensureI18nInitialized({ apiBaseUrl, locale }).then(() => {
      this.root?.render(
        <AppRoot
          client={client}
          baseUrl={baseUrl}
          locale={locale}
          routing={routing}
        />,
      );
    });
  }
}

if (!customElements.get("nhsn-link")) {
  customElements.define("nhsn-link", NhsnLinkElement);
}

export { NHSNLink } from "../core/NHSNLink";
