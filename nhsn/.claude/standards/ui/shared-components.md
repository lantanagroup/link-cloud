# Shared components and the design system

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Shared Components and the Design System

The client-approved wireframe is the source of truth for what a component looks like and does. The shared components in `core/fields`, exported through its `index.ts` barrel, are the implementation of it. Read a component's source for its props before you use or change it; do not work from a remembered list.

## Where the Design System Lives

* The wireframe folder (`nhsn/NHSN-Onboarding-Wireframes/`) is the single source for how a component looks and behaves, for tokens and for copy. `design-reference.md` says how to open it, read computed styles and find an element; do not repeat that here.
* Read the wireframe; do not copy its markup, inline styles or scripts.
* If the folder or file is missing, stop and say so (it sits next to the app, so it is a wrong checkout or branch). Do not work from memory. Work that does not depend on the design (logic, API, validation, tests) can proceed; say which parts were skipped.

## The Rule: Use Shared Components, Do Not Reinvent

* Compose every screen from the shared components (N1, N3). Do not write an ad-hoc button, input, modal, table, alert, toast, badge or pill inside a step.
* Before writing UI, find the component that covers the wireframe element and read its source. If it exists, use it.
* If it exists but does not match the wireframe, extend or restyle it for every caller and say so in your report. Do not fork a near-duplicate.
* If it does not exist, create it in `core/fields` under the contract below and export it from the barrel. Create it only when the wireframe defines it as a component or three or more screens need it. Otherwise keep a small stopgap local to the step.
* Import only from the `core/fields` barrel (N4). Keep step code thin: it composes components and supplies values, translated text, errors and callbacks.
* Before you add an overlay (modal, dialog, drawer, popover), read the existing overlay components and reuse or extend one. Do not add another.

## Wrap nhsn-react-core

Design-system components are wrappers around the `nhsn-react-core` package, which the project declares in `package.json`. The wireframe decides how a component looks; the package supplies the behaviour and base markup. When you create or change a shared component in `core/fields`:

* **Check what the package exports before building anything.** Read its exported components and typings (the installed package, or the `package.json` dependency if it is not installed). Do not rely on a remembered component-to-package mapping.
* **Choose in this order, and stop at the first that fits:**
  1. The package component.
  2. The Kendo control the package component is built on, wrapped directly.
  3. Mirror the package component's markup: the package's label component, the Kendo control, and Kendo `Hint` / `Error`. Use this when the package component cannot hold what the wireframe needs. Never fall back to plain HTML for a control the package covers.
  4. Build it yourself only when nothing above fits, or when the package component breaks an embed rule (see `embed.md`; for example it portals to `document.body`).
* **Keep the Kendo theme out of the look.** When you wrap a bare Kendo control, clear its theme props with the shared constant in `core/fields/fieldProps.ts` (`NO_KENDO_THEME`) so only the base class remains and the design classes set the look.
* **Drive the package's `Form*` renderers through the prop-mapping helper in `core/fields/fieldProps.ts`** (`toRenderProps`, `valueOf`). The renderers are typed for a Kendo `<Form>` but are plain components of their props. Render them as JSX, not as function calls, because some use hooks. Read the helper for how it maps the error and touched state, and pass errors through it.
* **Keep the wrapper's own props.** Callers never see Kendo props, events or names; `onChange` receives the plain value.
* **Anchor Kendo popups inside the component.** Kendo popups open in `document.body` by default, which breaks the embed. Give the control `popupSettings.appendTo` an element inside the field (a ref'd wrapper).
* **Fill what the package drops.** Check the package component for missing accessibility roles, live regions, hidden-from-assistive-technology markup, font-icon dependencies, default English text and fixed paging, and fix each in the wrapper. See `accessibility.md` and the i18n rules. Report anything you cannot fix under Open Items.
* **Styling:** the wrapper keeps its `nhsn-link__ds-` classes, passed through `className` where the package accepts one. The package CSS is imported unlayered, so on a shared element equal-specificity order decides. Verify the design class wins in the rendered page, and raise specificity under an `nhsn-link__` class when it does not. Style Kendo classes only when nested under an `nhsn-link__` class.

## The Components

The wireframe is the component vocabulary. Before you build or change a shared component:

* Find every place the wireframe uses that element. Note each variant, size and state it shows (default, hover, focus, active, disabled, error, loading, empty), reading computed styles rather than judging by eye.
* Compare that list with the existing component. Read its source; do not trust a remembered prop list.
* If the component is missing a variant, size or state the wireframe shows, extend it for all callers. Do not fork a near-duplicate or restyle it for one screen.
* Variants and sizes are lookup tables from a name to a class, not inline conditionals.

## Conventions the Design System Sets

* **Tokens:** they are declared on the component root class in `src/core/nhsn-tokens.css`, never on `:root`, and never in the global component stylesheet or a component, because the component is embedded. Use them by name, and `grep` the file before using one. Do not hard-code a value a token covers.
* **Adding a token:** take the final computed value of an element that uses it in the wireframe (the wireframe remaps its token names in a later `:root` block, so a declared value can be stale). Wireframe token names differ from ours; match by value and name the new token in our scheme. Add it to the tokens file only, and list it under Open Items.
* **Do not copy** the wireframe's `:root` block or its global `@keyframes`. Scope every animation name with the project prefix.
* **Focus:** use the project's focus-ring tokens. `--nhsn-focus-ring-color` is black (#000000), not the wireframe's lighter focus colour (`--nhsn-focus`, #8b8fd9), which is under 3:1 against white and the page background. Only the colour differs from the wireframe: take the ring's width, offset and the absence of any transition from the wireframe's computed styles for that element. The inverse and accent rings stay as they are.
* **Icons:** use the project's icon sources: `react-icons`, and the project's own glyph set in `core/fields` for glyphs the wireframe draws that no library has. Look at how the wireframe draws the icon, find the matching glyph in the project source, and confirm it exists before using it. Do not add an icon font, a CDN link or inline SVG copied from the wireframe; add the glyph to the project's glyph set instead.
* **Font:** use `var(--nhsn-font)` in rules. The font is delivered by one `@font-face` in the global stylesheet, and the host's content security policy must allow it. Do not add another font link or `@font-face`, and do not change how the font loads without asking.
* **Errors:** the component receives the error string; the screen decides when. Show an error when the field loses focus (a table row, when the row loses focus) and clear it when the value is fixed. Check the wireframe for any field that behaves differently.
* **Toasts:** show them through `useNotifications()`. The provider renders the shared `Toast` in its own stack, and `Toast` handles auto-dismiss and the hover and focus pause. Do not build another toast, stack or timer. Use `Toast` directly only for a toast that is part of a component's own layout.
* **Motion:** copy the wireframe's durations and easing, and turn them off under `prefers-reduced-motion: reduce`.

## Where the shared components differ from the design

Every shared component keeps this contract. Keep it when you create or extend one; verify it by reading the props, not by this list.

* **Text is passed in, already translated.** Every prop that holds visible or spoken text is a string the caller translates, with no English default. This includes accessible names the wireframe hard-codes (close, dismiss, increase, status and similar): they are required props.
* **No glued fragments.** Where a component must build a sentence from parts, take a function or an object from the caller instead of concatenating translated pieces.
* **Icons are typed, never free strings.** An icon prop takes the project's icon component type, or `null` for none or to suppress a default. Where the design system has its own icon set, a prop may also take the typed name from that set. Never accept an arbitrary string or a name from an icon font.
* **Value-bearing controls are controlled.** A value prop plus a change callback that receives the plain value, never a library event. Do not add an uncontrolled mode. A disclosure widget may keep its own open state when nothing outside needs it. The parent owns validation timing.
* **Presentational only.** A design-system component does not read onboarding context, call the API client, or call `t` for its own text or errors. The caller supplies values, errors and callbacks; the step decides when to validate.
* **Overlays render inline, not portalled.** The embed styles only nodes inside the component's own subtree, so do not portal to `document.body`. Popups from wrapped libraries are appended inside the component (see "Wrap nhsn-react-core").
* **Class names.** A shared component's classes use the `nhsn-link__ds-` prefix; screen-level classes use `nhsn-link__`. Keep the two apart so they cannot clash. A rule that styles a heading needs more specificity than the host-scoped element rules for headings.
* **Layout helpers are not design-system components.** The layout helpers module in `core/fields` holds screen-reader and layout helpers the wireframe does not define, plus re-exports from `nhsn-react-core`. Use one only where no design-system component covers the need. The contract above does not apply to them.

## Reconciling Design with the Existing App

* Where the wireframe and the existing code disagree, or the wireframe is ambiguous or does not show a state you need, report it and ask. Do not guess. A stub with a visible note is acceptable until the answer arrives; list it under Open Items.
* Do not copy the wireframe's sample data, timers, simulated progress or the controls that switch an outcome. Use `ApiClient` and the mock.
* Prototype-like behaviour (saving on exit, row-level error timing, re-checking dependent tasks) is implemented through the task foundation in `src/core/onboarding/tasks/`, the backend's task statuses and the screen's own validation rules, not through local component state.
