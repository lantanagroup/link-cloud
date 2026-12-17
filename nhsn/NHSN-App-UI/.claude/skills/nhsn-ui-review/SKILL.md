---
name: nhsn-ui-review
description: Review React and TypeScript changes in nhsn/NHSN-App-UI-New for correctness, security, architecture, design-system conformance, accessibility, embed safety, error handling, performance and tests, and report evidence-backed findings with severity. Use when asked to review a diff, PR, branch or set of files in the NHSN UI, or to check UI code against the project's standards and the NHSN design before merging.
---

# NHSN UI Review Skill

## Scope

Review changes to `nhsn/NHSN-App-UI-New` against:

* the `nhsn-ui-codegen` skill (the standards; read its Non-negotiables N1 to N13 first, and the reference files for the areas the change touches. It wins over this file where they differ),
* the design handoff in `nhsn/Design/claude-design-export/` (component contracts, screens, acceptance criteria),
* the code already in the repository.

Review from the perspective of correctness, security and sensitive data, architecture and boundaries, design-system conformance, accessibility, embed safety, maintainability, testability, performance and long-term technical debt.

The goal is to catch problems before they merge, and to avoid noise that wastes the author's time.

Paths are relative to `nhsn/NHSN-App-UI-New/` unless stated otherwise. `Design/` sits beside the app at `nhsn/Design/` (`../Design/` from the app folder).

---

# Execution Model

When this skill is invoked:

1. Determine the scope: the current diff, a PR number, a branch, or named files.
2. Read the Non-negotiables (N1 to N13) in the `nhsn-ui-codegen` skill, and its reference files for the areas the change touches.
3. Check the design handoff is present (see "Design Reference").
4. Inspect the changed files first.
5. Trace dependencies into related files where necessary: callers of a changed shared component, the screen's `Step` and `Page`, `flow.ts`, the API layer, the draft types.
6. Run the automated checks (including `check:skill`) and read their output. Their table goes at the top of the review.
7. Identify violations and defects.
8. Verify each finding against the code before reporting it.
9. Provide actionable review comments, preferring minimal, targeted corrections over rewrites.

Do not assume that every difference from your preference is a problem.

---

# Getting the Scope

```bash
git status --short -- nhsn/NHSN-App-UI-New
git diff --stat
git diff <base>...HEAD -- nhsn/NHSN-App-UI-New
```

For staged-but-uncommitted work use `git diff --cached`. For a PR, use `gh pr diff <number>` and `gh pr view <number>`. The base branch is `dev`.

Ignore `nhsn/NHSN-App-UI - Copy/` and the superseded `nhsn/NHSN-App-UI/`; they are not part of the app.

If the scope is not clear, ask once. If the change is very large, review by area and say which areas were covered.

---

# Existing Violations vs New Ones

Code that predates the codegen skill may break some of its rules (very long step files with many `useState` calls, `key={index}`, swallowing `catch {}` blocks, `document`-level access). Apply the same precedence the codegen skill does:

* A violation on lines the change did not touch is not a finding. Mention it under Recommended Follow-ups only if it affects the change.
* New code that copies a neighbour's violation is a finding.
* New logic added inside an already oversized file, instead of a new child component or hook next to it, is a finding (MEDIUM).
* A change that fixes an existing violation in passing is fine; note it under Positive Observations.

---

# Automated Checks

Run from `nhsn/NHSN-App-UI-New` when the environment allows, and report the result of each:

```bash
npm run verify          # typecheck + lint + vitest (includes src/core/styles.test.ts)
npm run test:boundary   # builds the embed bundle; run when imports, styles or the embed entry changed
npm run check:skill     # the N-rule checks; add `-- --base dev` to review a whole branch, leave it off for uncommitted work
```

* `npm install` needs `packages/nhsn-react-core-2.4.1.tgz` (gitignored). If it is missing, say the checks could not run.
* A failing check is a finding in itself. Report it with the output.
* Unless `eslint.config.js` has `react-hooks` and `jsx-a11y` rules, a clean lint run says nothing about effect dependencies or accessibility; check those by reading the code.
* Never claim a check passed if it was not run.

---

# Mechanical findings (N-rules)

`check:skill` checks the codegen skill's Non-negotiables on the lines the change added. Put its table at the top of the review. Each finding it prints is a review finding, unless the author listed it in Open Items with a reason you accept. Verify it in the code first (see Important Review Behavior).

| Rule | Finding | Severity |
|---|---|---|
| N11 | Made-up results or sample data in `core/`, or a control that pretends to work | HIGH |
| N8 | New or changed logic without its test, and no reason in Open Items | HIGH |
| N4 | Design-system package imported outside `core/fields` | HIGH |
| N2 | A copied block of about 10 lines or more | MEDIUM |
| N3 | A raw `<button>`, `<input>`, `<select>`, `<textarea>` or `<table>` outside `core/fields` | MEDIUM |
| N6 | Commented-out code added | MEDIUM |
| N10 | A file over about 350 lines that grew, or a new one over it | MEDIUM |
| N5 | A query key or rule written again instead of imported | MEDIUM |
| N9 | `!important` or a raw colour in CSS | MEDIUM |

Rules no command can fully check, so read for them:

* N1: read the author's Reuse check. If the change creates a component, hook, query, validator or style that already exists, name the existing one with its path.
* N12: look for a comment that restates the code, narrates a step, or sits between statements inside a function or JSX, and for a comment added only to explain what a named constant or type already says. LOW, or MEDIUM when the pattern repeats through the change.
* N13: look for a literal used in logic (field name, form path, storage or query key part, row-key prefix, file name, separator, delay, threshold) written at more than one site or not in the feature's `constants.ts`, and for a type or props interface declared above the component instead of in the feature's `types.ts`. Translation keys and CSS class names are exempt. MEDIUM.
* N7: read the author's removal list. If the change deletes or replaces something, search for what only it used (CSS classes, constants, types, i18n keys, tests) and report each leftover.

Reuse findings carry counts, for example: "3 copies of the task chrome (`FacilityStep.tsx:48`, `FhirStep.tsx:176`, `DashboardStep.tsx:38`) and no shared one". Quote the existing thing that should have been used, with its path. Refer to a rule by its number (N3) instead of restating it.

---

# Review Priority

Review in this order:

1. Security and sensitive data
2. Correctness (including hooks and async)
3. Architecture and boundaries
4. Embed safety
5. Design-system conformance
6. Error handling
7. Accessibility
8. State and data flow
9. Maintainability
10. Performance
11. Testing
12. Internationalisation
13. Style, consistency and comments

---

# Security and Sensitive Data

Check for:

* Secrets, tokens, credentials or keys in code, `process.env` reads, the bundle, the draft, `localStorage`, URLs or logs. User-typed credentials go to the BFF through a dedicated API call and are never stored in the draft (it is persisted, versioned and exported), logged or read back.
* Identifiers or patient data in logs, error messages, URLs or analytics.
* `dangerouslySetInnerHTML` (a new one needs a sanitisation reason) or other unsafe HTML rendering.
* Unsafe URL handling, and external links without `rel="noopener noreferrer"`.
* Untrusted file content (spreadsheet or CSV uploads) used without validation.
* Exports that write untrusted text into spreadsheet cells without neutralising leading `=`, `+`, `-`, `@`.
* The UI treating client-side checks as authorization. The BFF is the authority.
* Imports of `jose` or token handling outside `shell/auth`.

---

# Correctness

Check for:

* Logic errors, off-by-one, wrong comparisons, inverted conditions.
* State that can become inconsistent (for example a `connectionTested` flag that is not reset when its inputs change).
* Task availability decided anywhere but `steps/dashboard/tasks.ts`: the Dashboard, the router's availability guard (G3) and task screens all read it through `taskStatusFor` in `onboarding/taskProgress.ts`.
* An onboarding task screen that bypasses the task foundation (`onboarding/tasks/README.md`): not wrapped in `TaskPage`, holding field values in its own state, validating in JSX, or mapping errors itself instead of `form.error()`. A task `validate.ts` that drifts from its BFF handler (different field path, error code, or missing-vs-error decision), returns an error for empty values, or lacks a test per rule. A task key handled by a `switch` in shared code instead of `registry.ts`. New copy missing from the BFF's `en-US` / `es` files.
* Unhandled `null` / `undefined`, or a 404 treated as an error where `null` is expected.
* Whitespace and case handling in duplicate detection.
* List `key`s taken from the array index where the list can be reordered or edited.

## Hooks and Async

Unless `eslint.config.js` has a hooks rule, nothing lints hooks, so check every new or changed `useEffect`, `useMemo`, `useCallback` and `useStableCallback`:

* Every reactive value read inside is in the dependency array, or is read through a ref or `useStableCallback` on purpose. An effect that uses a value but lists `[]` is a finding.
* Anything the effect starts (listener, timer, observer, request) is cleaned up in its return.
* The effect is safe under `React.StrictMode` (mount, cleanup, mount in development). An effect that saves, posts or advances the flow must not double-fire; "initial" values belong in a `useRef` captured at mount, not a boolean flag.
* No hook is called conditionally, in a loop or after an early `return`.
* A result arriving after unmount or after the input changed is ignored (an `ignore` flag set in cleanup, or a request counter). `ApiClient` takes no `AbortSignal`, so this is the expected protection; adding an optional `signal` across `ApiClient`, `BffApiClient` and `MockApiClient` is acceptable when cancellation is genuinely needed.
* Server reads use `useQuery`, not `useEffect` plus `useState`. Query keys are short stable arrays (`['vendorProfiles']`, `['report', reportId]`), not objects rebuilt each render; a mutation that changes cached data calls `invalidateQueries`. The `QueryClient` sets `retry: false`, so a query error needs a visible retry (`refetch`).
* Mutations follow the existing pattern (in-flight flag, `try`/`catch`/`finally`, report failure, re-enable). Do not ask for `useMutation` where the codebase uses the in-flight-flag pattern. Double submits while in flight are a finding.

---

# Architecture and Boundaries

Enforced by ESLint (`eslint.config.js`) and `tests/bundle-boundary.test.ts`:

* `core/` must not import `shell/`.
* Nothing in `core/` outside `core/fields/` may import `@nhsn/nhsn-react-core` or `@progress/*`. Inside `core/fields/` those imports are expected (the shared components wrap the package).
* Only `shell/auth` may import `jose`.
* Inline lint-rule disables used to get past a boundary are a BLOCKER.

Folder layout:

```text
core/onboarding/steps/<screen>/ one folder per screen (steps/welcome/ is the reference):
  <Screen>Step.tsx              the screen
  <Screen>Step.css              its own styles
  <Screen>Step.test.tsx         renders the step
  validate.ts                   pure rules, only if the step has any
  validate.test.ts              tests for validate.ts
  <Child>.tsx                   optional, only when large or reused
core/onboarding/*               flow.ts, OnboardingProvider, StepChrome, types, tasks/
core/routing/*                  routes, guards, RouterProvider, host bridge; the only code that touches the URL
core/fields/*                   design-system components wrapping nhsn-react-core
core/api/*                      ApiClient port, BffApiClient, contracts
shell/*                         dev harness only (auth, mocks); never shipped
```

Check for:

* **Screen folder shape:** same files as the old steps in `nhsn/NHSN-App-UI/src/core/onboarding/steps/`: `<Screen>Step.tsx` renders the screen and reads the context hooks itself, `<Screen>Step.css` holds its own rules, `validate.ts` holds its pure rules. Extra `Page`/wrapper files that only pass props through are a finding; a child component in the folder is fine when it is large or reused, and it must not read the draft or `ApiClient`. The `Step` has a default export for `lazyStep`; `flow.ts` points at it. See `onboarding/steps/welcome/` for the reference shape.
* A step or screen importing another step or screen. Shared code goes through `fields/`, `api/` or `onboarding/`.
* A value import cycle between a screen folder and `onboarding/` (type-only imports, such as `type {StepProps}` from `flow.ts`, are fine).
* Components that call `fetch`, `axios` or build URLs instead of using `ApiClient`.
* Code outside `core/routing/` reading or writing `window.location` / `window.history` or listening for `popstate`, instead of `goTo`, `useRouter().navigate` or `RouteLink`; a task screen leave check not registered through `useLeaveGuard`.
* A query for a vendor-reset task, a census result or a census/report sign-off whose key is not covered by `VENDOR_CHANGE_QUERY_KEYS`: it keeps showing a sign-off the BFF cleared after "Change EHR". A change to the BFF's `VendorDependents` without the same change to `VENDOR_RESET_TASKS`.
* A new API call not added in all four places: `api/ApiClient.ts`, `api/contracts.ts`, `api/BffApiClient.ts`, `shell/mocks/MockApiClient.ts`.
* A BFF endpoint assumed or invented rather than confirmed in `nhsn/NHSN-App-BFF`.
* Business rules or data transformation inside JSX instead of a pure function.
* Components that do more than one thing, or props, variants and options no current screen uses.
* Types redeclared instead of imported from `contracts.ts` or `onboarding/types.ts`.
* Abstractions, wrappers or helpers with a single use; a helper used by one screen placed in a shared folder.
* New global state, a second `QueryClient`, or a new Context without justification.
* A new dependency added without discussion (including pinning `@tanstack/react-query`, which arrives through the design-system package).

---

# Design-System Conformance

Read the component's source and its `Nhsn<Name>.dc.html` before judging; do not rely on remembered props.

## Shared components

* Ad-hoc buttons, inputs, modals, drawers, tables, alerts, toasts, badges, pills or links inside a screen where a `fields` component exists.
* A near-duplicate of a shared component forked into a screen, instead of extending the shared one for all callers.
* A new `fields` component that the design system does not define and that is not used on three or more screens, or that is not exported from `fields/index.ts`.
* A `fields` component that breaks the project's contract (these differences from `COMPONENTS.md` are deliberate; do not flag them as deviations from the design):
  * text props take already-translated strings with no English defaults, including accessible names the design hard-codes (`closeLabel`, `dismissLabel`, `removeLabel`, `ariaLabel`, `decreaseLabel` / `increaseLabel`, ...);
  * controlled only (value plus `onChange`); the parent owns validation timing and passes the error string;
  * icon props take a `react-icons` component (or `null`), not a Lucide name;
  * labels that would otherwise be glued from fragments are functions or objects (`StepCard.stepLabel`, `UploadCard.result`);
  * `Select`, `YesNo` and `Segmented` are Kendo controls through `nhsn-react-core`; `Modal` and `Drawer` render inline, not in a portal;
  * variants and sizes as lookup tables;
  * presentational: no `useOnboarding()`, `ApiClient` or `t` calls for errors.

## Wrapping nhsn-react-core

Shared components wrap the `nhsn-react-core` package; the old UI's `nhsn/NHSN-App-UI/src/core/fields/` is the reference. Check for:

* A new or changed `fields` component built from plain HTML for a control the package covers (`FormInput`, `FormTextArea`, `FormDropDownList`, `FormCheckbox`, `FormRadioGroup`, `FormNumericTextBox`, `Badge`, `MessageContainer`, `DataGrid2`; check `dist/index.d.ts` for others). Where the package has none, the Kendo control it is built on is expected (as `Button` wraps the Kendo `Button`). Custom is acceptable only where nothing fits or the package breaks an embed rule (its dialogs portal to `document.body`, so `Modal` and `Drawer` stay custom); the PR should say which.
* Package `Form*` renderers driven any way other than through `fieldProps.ts` (`toRenderProps`, `valueOf`), or called as functions instead of rendered as JSX.
* Kendo props, events or names leaking into a wrapper's public props; `onChange` should receive the plain value.
* A Kendo popup without `popupSettings.appendTo` inside the component root.
* Gaps the package leaves unfilled: the package `Badge` is `aria-hidden` (label must be repeated for assistive technology); `MessageContainer` has no live-region role and uses a Kendo font icon; `DataGrid2` shows an English empty state; Kendo `Button` theme modes not cleared with `NO_KENDO_THEME`.
* Wrapper styles that rely on beating Kendo with `!important` or style `.k-*` classes outside an `nhsn-link__*` parent. `styles.scss` must keep importing the package CSS with `layer(nhsn-core)` so our unlayered rules win over it.

## Tokens and styles

* Hard-coded colors, font sizes, radii, spacing or shadows where a token (`--nhsn-*`, `--fs-*`, `--r-*`, `--s-*`, `--shadow-*`) covers it. `grep` `src/core/nhsn-tokens.css` before flagging.
* Tokens declared anywhere but `.nhsn-link` in `nhsn-tokens.css`: on `:root`, in `NHSNLink.css`, or in a component.
* A token copied from the handoff's `tokens.css` with a different name or value, or a global `@keyframes` (animation names must be prefixed, as `nhsn-link-spin` is).
* Design-system classes not prefixed `nhsn-link__ds-`, or screen classes not prefixed `nhsn-link__`. Every `nhsn-link__*` class used in a `.tsx` under `core/` needs a rule in `NHSNLink.css` or a step's `<Screen>Step.css` (`styles.test.ts` fails otherwise). Rules for one screen belong in that screen's `<Screen>Step.css`, not in `NHSNLink.css`.
* A rule on a heading or paragraph that loses to existing element rules such as `.nhsn-link h2` because it lacks specificity.
* The design's lavender `--nhsn-focus` / `--ring-focus` used instead of the project's `--nhsn-focus-ring-*` (accessibility wins over the design here).
* Icons not from `react-icons/lu`, an icon that does not exist in that set, or a Lucide font or CDN link.
* A font link or `@font-face`; design-system rules use `var(--nhsn-font)`.

## Behavior and screens

* Toasts not shown through `useNotifications()`, or a second toast stack or timer. `Toast` from `fields` is only for a toast that is part of a component's own layout. Moving `NotificationProvider` onto `Toast` is out of scope unless asked.
* Animation without a reduced-motion path (`usePresence` and `prefersReducedMotion` already handle it for overlays).
* Screen wording, field order, validation rules or states that contradict the README acceptance criteria for that screen or `CORRECTIONS.md` (save on exit, errors on blur and on row blur for mapping rows, dependent-task re-check).
* Prototype behavior reproduced with local state instead of the task foundation, the routing guards and `validate.ts`; prototype sample data, outcome switches or timers copied into the app; prototype markup or inline styles copied rather than rebuilt from shared components.
* A change to the step model (13 linear steps vs the prototype's 3 grouped steps) made as part of a screen change.
* Visual drift from the design on a screen built to it: sizes, spacing, type, colours, borders, radii, alignment or element states that differ from the README's Global layout and per-screen values or from the rendered v4 prototype, without an Open Items reason (accessibility rule, embed rule, step model, open question).
* A design fixed width used as a hard `width` that breaks reflow in a narrow host, instead of `max-width` or `min(<px>, 100%)`; or a responsive rule that no longer reaches the design's value at 1440px.
* A screen built to the design whose author reports no design comparison, or only a static one without saying so.
* A guess where the README or `CORRECTIONS.md` marks an item "to be confirmed". The author should have asked; a stub with a clear note (as `WelcomeStep` does for the help drawer) is acceptable.

---

# Embed Safety

The component ships as a web component (`dist/embed/nhsn-link.js`) inside the CDC NHSN App. Check for:

* Portals, or elements appended to `document.body`. Overlays render inline. Kendo popups default to `document.body` and need an `appendTo` inside the component root.
* Queries, listeners or observers on `document` / `document.body` / `window` where the component root would do. Scope to the root element (held in state or a ref, as `NHSNLink.tsx` now does for hint tooltips) and use `root.querySelector`, not `document.getElementById`.
* Writes to `window`, `document` or `globalThis`, module-level mutable state, global CSS, `body` classes, or injected `<link>`, `<style>` or `<script>` tags.
* Listeners, timers or observers not removed on unmount.
* Global selectors in CSS (`body`, `a`, `input`, `:root`, `html`) or rules on third-party classes (`.k-*`) not nested under an `nhsn-link__*` class.
* Fixed string IDs. Use `useId` (as `fields` does) or `useFieldId`.
* New reads of `window.location` or `window.history`; routing belongs to `NHSNLink.tsx` and the navigation helpers.
* `position: fixed` or viewport units for layout, and `@media (max-width: ...)` used for the component's own width (media queries see the host's viewport). Prefer self-adapting layouts or a container query on the root.
* Dependence on the host's CSS, fonts, `lang`, URL or scroll position.

Allowed, because the shared components already do it: `document.activeElement` to save and restore focus, `.focus()`, `window.setTimeout` / `requestAnimationFrame` with cleanup, `window.matchMedia` for reduced motion, and a temporary detached `<a>` for a file download with the object URL revoked.

If the change touches overlays, positioning or styles and nobody loaded `dist/embed` (`npm run build`, `src/embed/index.html`), list that under Not Reviewed.

---

# Error Handling

Check for:

* Swallowed errors (empty `catch`, bare `console.log`).
* Raw server messages or stack traces shown to users.
* Failures with no user-visible feedback, or feedback that cannot be acted on.
* A failure that blocks the step or needs a decision reported only by toast (`notifyError` auto-dismisses). It also needs a persistent message: the field error, or `<Alert tone="danger" ... />` from `fields`. The package's `Alerts` needs a router and must not be used.
* Partial failure collapsed into a generic error where the design shows partial states.
* No loading, empty or error state for a data view.
* Handling of 409 (save in flight), 502 (upstream), and the paging and problem-details shapes from the BFF.

Do not require an Error Boundary around every component. A missing one is a follow-up, not a finding against an unrelated change.

---

# Accessibility

Treat accessibility defects as real findings, not style. Target WCAG 2.1 AA.

Check for:

* Controls without an accessible name, and repeated controls (per-row "Remove", per-card "Learn more") without a distinguishing name.
* `div` / `span` with click handlers instead of `button` or `a`.
* Inputs without a real label; errors not linked with `aria-describedby`; missing `aria-invalid`.
* Required state shown only by an asterisk (`RequiredAsterisk` is `aria-hidden`).
* Links that open a new tab without `NewTabAnnouncement`.
* Meaning conveyed by color alone; decorative icons not `aria-hidden`.
* Keyboard: unreachable or inoperable controls, positive `tabindex`, `outline: none` without replacement, custom widgets without the WAI-ARIA keyboard model.
* Focus: lost on navigation or when content appears or disappears; a dialog that is not the shared `Modal` (which traps focus, closes on Escape and restores focus).
* Async results not announced, or a live region created at the same time as its content.
* Headings: more than one `h1` per view, skipped levels. A screen that calls `useStepChrome(null)` owns its `h1`; otherwise the title comes from `useStepChrome` and the screen must not add one.
* Acronyms HSLOC, POI, EHR not wrapped in `AcronymText` / `acronymLabel`.
* Tables without `th` with `scope` or without an accessible name; hover-only information.
* Contrast of new colors (4.5:1 text, 3:1 large text and UI parts), reflow at 320 px and 200% zoom, touch targets under 24 by 24 px, animation that ignores reduced motion.

---

# State and Data Flow

Check for:

* Duplicate sources of truth, for example server data copied into context or local state.
* State that can be derived, and `useEffect` used to compute derived data or copy props into state.
* Task values written other than through the task form (`useTaskScreen` / `useTaskForm`), or the Phase 1 draft (`GET /onboarding`) loaded again in the UI.
* Server reference data fetched without `useQuery`, or static data without `staleTime: Infinity`.
* Prop drilling caused by poor component boundaries.

Do not flag every `useEffect`. Flag one that compensates for poor state design.

---

# TypeScript

Flag:

* `any` (the lint rule only warns), `as` casts that silence the compiler, and non-null assertions without a reason.
* Weak or missing types at the API boundary, or API shapes declared outside `contracts.ts`.
* Duplicated interfaces.
* Narrowing done by cast instead of a type guard.
* Exported functions and components without typed props or return values.

---

# Internationalisation

Flag:

* Literal user-visible text in TSX, including `aria-label`, `title`, placeholders and error messages.
* English defaults on `fields` text props.
* New keys missing from `src/core/localization/bundled/*.json`, or existing keys renamed or reused with a new meaning (other locales are served by the BFF). A rebuilt screen adds its own key group (as `welcome` does) rather than repurposing the old step's keys.
* Sentences built by concatenating translated fragments instead of interpolation or `Trans`.
* A field calling `t` for its own error instead of receiving the resolved message.

---

# Comments

Flag, at LOW severity unless the comment is misleading (N12):

* A comment between statements inside a function, component body or JSX; comments belong on declarations.
* Comments that restate the code, narrate steps, or describe the task or how the code was produced.
* Long comment blocks, banners or decorative separators where one or two lines would do.
* Commented-out code, and `TODO` / `FIXME` with no reason or ticket.
* A comment the change made wrong (stale after the code moved).

Do not flag a short comment that explains why (a workaround, a quirk, an invariant, a pointer to an acceptance criterion such as `AC-WEL-03`). Do not ask the author to rewrite existing comments on lines they did not change.

---

# Performance

Look for actual or likely issues:

* Large lists without pagination or virtualisation (the report patient list can be large).
* Request waterfalls and independent queries run in sequence.
* Heavy imports in the first load (whole `xlsx`, whole icon sets) that should be named imports or lazy; a step not loaded through `lazyStep` without a reason (Welcome is the first screen and is eager on purpose).
* Expensive work in render.
* Missing cleanup that causes leaks.

Do not recommend `useMemo`, `useCallback` or `React.memo` everywhere without evidence.

---

# Testing

Check whether the change adds or modifies, and has tests for:

* Validation rules (`validate.test.ts` with whitespace, case, duplicate and empty cases).
* Routing, guards or flow order (`routing/guards.test.ts`, `routing/RouterProvider.test.tsx`, `walking-skeleton.test.tsx`). A screen swapped in `flow.ts` must keep the walking skeleton passing; strings it asserts need to be in `src/test-setup.ts`.
* A rebuilt step: rendered directly with its context hooks stubbed by `vi.mock` and an `onNext` spy, queried by role and name, driven with `user-event`, as `onboarding/steps/welcome/WelcomeStep.test.tsx` does. Loading the real copy with `i18n.addResourceBundle(..., bundledOnboarding, ...)` in `beforeAll` is the accepted pattern there.
* A new or changed `fields` component: states and keyboard behavior. If the `fields` component has no test yet, the first one sets the style; expect it to follow the `WelcomeStep` test.
* Accessibility behavior: role and name queries, keyboard paths, `aria-invalid` and `aria-describedby` wiring.

Flag tests that:

* Query by class name or implementation detail without a one-line reason.
* Mock `fetch` instead of injecting `MockApiClient`.
* Hand-build providers where `<AppRoot client={new MockApiClient()} baseUrl="/" />` would do.
* Only restate the implementation.
* Depend on real timers or the network.

Recommend tests where they give meaningful protection. Do not demand tests for trivial details.

---

# Design Reference

Check with:

```bash
ls ../Design/claude-design-export/design_handoff_nhsn_onboarding   # COMPONENTS.md, CORRECTIONS.md, README.md, tokens.css, support.js
```

The folder is gitignored and shared separately. If it is missing, review everything else and list design conformance under Not Reviewed; do not review from memory.

* Component contracts: `COMPONENTS.md` and `../Design/claude-design-export/Nhsn<Name>.dc.html`.
* Screens: `../Design/claude-design-export/NHSN Onboarding Prototype v4.dc.html` (v3 and earlier are superseded). Find a screen with `grep -n 'data-screen-label="01' "<file>"`. The handoff folder's `NHSN Onboarding Prototype.dc.html` is v1, and `_ds/` is an unrelated Angular design system; use neither.
* Acceptance criteria per screen: the handoff `README.md`. Corrections to the prototype: `CORRECTIONS.md` (written against v3; v4 already includes them).
* Visual values: the README's Global layout section and the screen's entry under Screens give exact pixel values; the design is high-fidelity and drawn at 1440px.
* To check appearance, render the v4 prototype (with `support.js`) and the built screen at the same state, at 1440px and about 768px, and compare. A comparison done by reading markup rather than rendering the prototype is static; say so.

---

# Review Comment Format

For every finding, use:

```text
[SEVERITY] CATEGORY

File: path/to/file.tsx
Line: XX

Problem:
<specific problem>

Why:
<why this matters>

Recommendation:
<specific actionable recommendation>

Example:
<short example when useful>
```

Severity:

* `BLOCKER`: should not merge without correction (security, data loss, failing build or tests, boundary violation or a lint disable around one, a broken route guard, an embed leak into the host page).
* `HIGH`: a user-visible defect or accessibility failure, or a design-contract break that other screens will copy.
* `MEDIUM`: maintainability, missing tests for real behavior, design drift on one screen.
* `LOW`: minor clarity, comments, small consistency issues.

Category is one of: `SECURITY`, `CORRECTNESS`, `ARCHITECTURE`, `DESIGN`, `EMBED`, `ERROR-HANDLING`, `ACCESSIBILITY`, `STATE`, `TYPESCRIPT`, `I18N`, `PERFORMANCE`, `TESTING`, `STYLE`.

---

# Important Review Behavior

Do NOT:

* Report a finding you did not verify against the code.
* Flag a deliberate difference from the design listed above, or a pre-existing violation on unchanged lines.
* Comment on formatting that tooling or the file's own style already settles.
* Recommend patterns because they are popular.
* Suggest unnecessary abstractions or rewrites.
* Flag every small duplication, or theoretical performance problems without plausible impact.
* Report stylistic preference as an architectural violation.
* Review code outside the scope without saying so.
* Edit files during a review unless asked.

DO:

* Find real problems and give exact locations.
* Trace code before commenting.
* Explain the impact in terms of users, the host page or maintainers.
* Suggest the smallest appropriate correction.
* Say what you did not review or could not run.
* Acknowledge good practices the change introduces.

---

# Final Output

Return:

## 1. Summary

```text
Scope:
Files reviewed:
Issues found:
Blockers:
High:
Medium:
Low:
Checks run: verify / test:boundary / check:skill / embed build (passed, failed or not run)
Mechanical findings: <the check:skill table: rule and count>
Design handoff available: yes / no
```

## 2. Review Comments

List only actionable findings, most severe first.

## 3. Positive Observations

Mention important good practices introduced by the change.

## 4. Architecture Concerns

Only include concerns relevant to the reviewed code.

## 5. Not Reviewed

Areas, states or checks that were not covered, and why (design comparison, embed build, browser or screen-reader check).

## 6. Recommended Follow-ups

Improvements that are valuable but should not block the current change.

If there are no meaningful findings, explicitly say:

```text
No significant architectural or engineering violations found.
```

and state the limits of the review.
