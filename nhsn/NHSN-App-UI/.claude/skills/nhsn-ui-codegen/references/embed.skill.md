# Embed constraints

Detail file of the `nhsn-ui-codegen` skill. Read it when your change touches styles, imports, DOM access, or anything that could leak into the host page. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Embed Constraints

The component is loaded by a host application (the CDC NHSN App) as a web component, `dist/embed/nhsn-link.js`. Code that works in the standalone shell can still break when embedded.

* **CSS:** every class starts with `nhsn-link__` (design-system components: `nhsn-link__ds-`). Do not write bare element selectors, `:root`, `html`, `body`, or rules on third-party classes (`.k-*`) unless nested under an `nhsn-link__*` class. The embed build prefixes every rule with `nhsn-link` (`postcss.embed.js`), and keyframe names must be prefixed by hand. No external fonts, icon fonts or CDN links.
* **DOM access:** never query, observe or listen on `document` or `document.body`, and never query the host page (`document.querySelector`, `document.getElementById`). Scope to the component root (`<div className="nhsn-link">`, held in state or a ref) and look elements up with `root.querySelector`.
* **No portals and no appending to `document.body`.** Anything rendered outside `<nhsn-link>` loses the embed CSS scope: the embed build rewrites selectors so styles reach only nodes inside the component's own subtree. A portalled dropdown, tooltip, popover or dialog renders unstyled. Render overlays inline, as the shared `Modal` does, or give a popup an `appendTo` container inside the component root. Check a component that portals by default before using it, and say so if it does.
* **No globals.** Keep state in React. Outside `src/shell/`:
  * Never: assign to `window`, `document` or `globalThis` (patching `fetch`, adding properties), add module-level mutable state shared between instances, set global CSS, add `body` classes, or inject `<link>`, `<style>` or `<script>` tags.
  * Allowed, because the shared components already do it: `document.activeElement` to save and restore focus, `.focus()` calls, and `window.setTimeout` / `requestAnimationFrame` with cleanup.
  * Avoid new code that reads `window.location` or `window.history`. Routing is owned by `NHSNLink.tsx`; navigate through the existing flow and navigation helpers.
  * Creating a temporary element for a file download (`document.createElement('a')`) is acceptable. Revoke the object URL and do not leave the node attached.
  * `NHSNLink.tsx` breaches the "never" list (hint handling reads `document`). Do not copy it; see Precedence.
* **Secrets:** no keys, tokens or credentials in source, in `process.env` reads, or in the bundle. Credentials typed by the user go to the BFF and are never stored, logged or read back.
* **Clean up everything on unmount.** Remove listeners, timers, observers and in-flight requests. Attach listeners to the component's own element where you can, not to `document` or `window`.
* **Do not rely on the host's page.** No assumptions about the host's CSS, fonts, `lang`, scroll position, `window.history` or URL beyond what the existing `apibaseurl` attribute and props provide.
* **Do not use `position: fixed` or viewport units for layout** without checking inside the host. The root already sets its own height and overflow.
* **Media queries see the host's viewport, not the component's width.** The component may be placed in a narrow column of a wide page. Prefer layouts that adapt by themselves (`flex-wrap`, `grid` with `auto-fit` / `minmax`, `min-width: 0`) or a container query on the component root over `@media (max-width: ...)`.
* **IDs must be unique across the host page.** Generate them with `useId`, as the shared fields do, never fixed strings.
* **Do not break the bundle boundary.** Nothing under `core/` may reach `shell/` code. Run `npm run test:boundary` after changing imports, styles or the embed entry.
* **Test the embed, not only the shell.** After a UI change that involves overlays, positioning or styles, run `npm run build` and load `dist/embed` (`src/embed/index.html`) to confirm it still looks right. If you did not, say so.
