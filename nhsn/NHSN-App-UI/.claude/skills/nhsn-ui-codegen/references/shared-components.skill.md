# Shared components and the design system

Detail file of the `nhsn-ui-codegen` skill. Read it when you build or change a screen, component, button, field, table or modal, or use the design system. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Shared Components and the Design System

The UI revamp has a design system with a theme file and 25 components. All 25 are built in `src/core/fields/` and exported from `fields/index.ts`. Their props follow `COMPONENTS.md` with deliberate differences, listed under "Where the shared components differ from the design" below. Always read the component's source for its props; do not rely on a remembered list.

## The Rule: Use Shared Components, Do Not Reinvent

* Every screen is composed from shared components in `core/fields/`: the design-system components, and from `layout.tsx` only the helpers the design does not cover (listed under "Not from the design"). Do not write ad-hoc buttons, inputs, modals, tables, alerts, toasts, badges or pills inside a step.
* Before writing UI, look for the design-system component that covers it, then check whether `core/fields/` already has it. Read the current source; do not trust a remembered list or this skill for props.
* If it exists, use it. If it exists but does not match the design, extend or restyle that component for all callers and say so. Do not fork a near-duplicate.
* If it does not exist, create it in `core/fields/` following the design system's contract, and export it from `fields/index.ts`. Create it only when the design system defines it or it will be used on three or more screens. Otherwise keep a small stopgap local to the step.
* Import components only from `core/fields`, never from `@nhsn/nhsn-react-core` or `@progress/*`, so a later swap stays in one folder. Inside `core/fields/`, components wrap those packages as described below.
* Keep step code thin: it composes components and supplies values, translated labels, errors and callbacks.

## Wrap nhsn-react-core

Shared components in `core/fields/` are wrappers around the `nhsn-react-core` package (`packages/nhsn-react-core-2.4.1.tgz`), following the old UI's fields (`nhsn/NHSN-App-UI/src/core/fields/`) as the reference. When you create or change a shared component:

* **Use the package's component when one matches.** Current mapping: `TextField` → `FormInput` / `FormTextArea`; `Select` → `FormDropDownList`; `Checkbox` → `FormCheckbox`; `YesNo` and `Segmented` → `FormRadioGroup`; `Badge` → `Badge`; `Alert` and `Banner` → `MessageContainer`; `DataTable` → `DataGrid2` (local mode, `orgId=""`). Check the package's exports (`node_modules/@nhsn/nhsn-react-core/dist/index.d.ts`) before building anything new.
* **Where the package has none, wrap the Kendo component it is built on**, as the old UI did: `Button` wraps the Kendo `Button` with `NO_KENDO_THEME` (`fields/kendoTheme.ts`) so only the base `k-button` class remains and the design classes set the look. `Button` covers three design components through `kind`: `'text'` (default, NhsnButton), `'icon'` (NhsnIconButton) and `'status'` (NhsnStatusIcon, a non-interactive `<span>` with no `onClick`).
* **Where the package's component cannot hold what the design needs, mirror its markup** with the package's `MistFormLabel` and the Kendo control it uses, plus Kendo `Hint` / `Error`, as `NumberStepper` does (and the old `PasswordField`). Do not fall back to plain HTML for a control the package covers.
* **Build it yourself only when nothing fits or the package breaks an embed rule.** `Drawer`, `HelpRail`, `Link`, `Modal`, `PieChart`, `Pill`, `Button kind="status"`, `StepCard`, `SubNav`, `SupportIcon`, `SupportTag`, `TimelineNode` and `Toast` have no equivalent. The package's `AlertDialog` / `ConfirmDialog` portal to `document.body`, so `Modal` and `Drawer` stay inline and custom.
* **Drive the package's `Form*` renderers through `fieldProps.ts`** (`toRenderProps`, `valueOf`): they are typed for a Kendo `<Form>` but are plain components of their props. Render them as JSX (`<FormInput {...toRenderProps(...)} />`), not by calling them as functions, because some use hooks. Pass the error as `error`; `toRenderProps` sets `touched` / `valid` / `validationMessage` so the package shows it.
* **Keep the wrapper's own props** (the contract under "Where the shared components differ from the design"): callers never see Kendo props, events or names, and `onChange` receives the plain value.
* **Kendo popups** (`FormDropDownList`, date pickers) open in `document.body` by default. Give them `popupSettings.appendTo` an element inside the field (a ref'd wrapper), as `Select` does.
* **Check what the package drops and fill it in the wrapper:** the package's `Badge` is `aria-hidden` (repeat the label in `nhsn-link__visually-hidden`); `MessageContainer` has no live-region role (the wrapper carries `role="alert"` / `"status"`) and its icon is a Kendo font icon (render a `react-icons` icon instead); `DataGrid2` pages at 10 rows and shows an English empty state; Kendo `Button` wraps children in `.k-button-text` (`display: contents` keeps the flex gap). Note anything you cannot fix under Open Items.
* **Styling:** the wrapper keeps its `nhsn-link__ds-*` classes, passed through `className` where the package accepts one, and wrapper-only classes use `nhsn-link__ds-core-*`. `styles.scss` imports the package's CSS into the `nhsn-core` cascade layer, so our unlayered rules win over it on a shared element (`k-button nhsn-link__ds-button`) whatever the import order; do not remove the `layer(...)`. Style Kendo classes only nested under an `nhsn-link__*` class.

## Where the Design System Lives

The design files are in `nhsn/Design/claude-design-export/`, next to the app. It is gitignored (`nhsn/.gitignore`), so a fresh clone does not have it; the team shares it separately. Read it for the component contracts, screens and tokens; do not copy its markup. Start with `design_handoff_nhsn_onboarding/COMPONENTS.md` (component list and props) and `README.md` (screens and acceptance criteria), and read `CORRECTIONS.md` before building any task screen. Use the v4 prototype (`../Design/claude-design-export/NHSN Onboarding Prototype v4.dc.html`), not v3.

* v4 is v3 rebuilt on the tokens and components, and it already includes the `CORRECTIONS.md` fixes (#1 to #13, 2b, 9b); `CORRECTIONS.md` names v3 only because it was written first. The README's acceptance-criteria headings also say v3; they apply to v4 unchanged.
* `design_handoff_nhsn_onboarding/NHSN Onboarding Prototype.dc.html` is the v1 prototype, not v4. Do not use it.
* `_ds/` holds an unrelated Angular/PrimeNG design system (Palette, `pt-*`). It is not the NHSN design; ignore it.

Check with `ls ../Design/claude-design-export/design_handoff_nhsn_onboarding` before starting UI work. If the folder is missing on this machine, say so and ask the user to supply it; do not work from memory. You may still do work that does not depend on the design (logic, API, validation, tests) and say which parts were skipped.

## The Components

The component list, props, states and build order are in `COMPONENTS.md`. Before building or changing a component, also read its `Nhsn<Name>.dc.html` in the design folder (variant lookup tables at the top). Follow that contract: variants and sizes as lookup tables, labels and errors passed in as strings, a controlled value when the parent passes `onChange`, and the parent owns validation timing.

## Conventions the Design System Sets

* **Tokens:** all design tokens (`--nhsn-*`, `--fs-*`, `--r-*`, `--s-*`, `--shadow-*`, Inter as `--nhsn-font`) are declared on `.nhsn-link` in `src/core/nhsn-tokens.css`. Use them by name; do not hard-code a value a token covers. `grep` the file before using one.
* **Changing tokens:** the source is `tokens.css` in the design handoff. Copy a new or changed token, same name and value, into `nhsn-tokens.css` only (never `NHSNLink.css`), and mention it in Open Items.
* **Do not copy `tokens.css` as it is:** it uses `:root` and a global `@keyframes`. Keep tokens on `.nhsn-link` and animation names scoped (`nhsn-link-spin`).
* **Focus ring:** keep the project's `--nhsn-focus-ring-*` (black, 2px, high contrast). Do not use the design's `--nhsn-focus` / `--ring-focus` (lavender, 3px), whose contrast is lower. The accessibility rules win over the design here.
* **Icons:** the design names Lucide icons (`arrow-right`, `trash-2`). Use `react-icons/lu` and confirm the icon exists. Do not add the Lucide font or its CDN link.
* **Font:** use `var(--nhsn-font)` (Inter) in design-system rules. Do not add a font link or `@font-face`; ask the team how the host delivers it.
* **Errors** show on blur (mapping rows on row blur) and clear when fixed. The component receives the error string; the step decides when.
* **Toasts:** show them through `useNotifications()` (`notifySuccess`, `notifyInfo`, `notifyError`). Read `NotificationProvider` before assuming how toasts look or time out: it may render its own `notification-stack` instead of the design's `Toast` from `fields`, and may not build the design's timing and hover pause. Moving the provider onto `Toast` is a change for all callers; do it only when asked. Use `Toast` directly only for a toast that is part of a component's own layout, and never build another toast stack or timer.
* **Motion:** respect reduced motion (the drawer slides 0.3s in and 0.24s out, and not at all for reduced motion).

## Where the shared components differ from the design

The shared components follow `COMPONENTS.md` except where the skill's rules win. Keep these differences when you extend them:

* **Strings and labels:** props that hold text take already-translated strings and have no English defaults. Accessible names the design hard-codes are props, for example `decreaseLabel` and `increaseLabel` (`NumberStepper`), `dismissLabel` (`Alert`, `Toast`), `closeLabel` (`Modal`), `stateLabel` (`TimelineNode`), `statusLabels` and `supportLabels` (`StepCard`), `removeLabel` (`Pill`), `ariaLabel` (`Drawer`, `PieChart`, `SubNav`).
* **Icons:** props that take an icon take a `react-icons` component (`iconRight={LuArrowRight}`), not a Lucide name. Pass `null` where there is a default icon you do not want.
* **Controlled only:** a value prop plus `onChange`; there is no uncontrolled mode.
* **Function and object props:** `StepCard.stepLabel` is `(step) => string` and `UploadCard` takes `result` with `resultTitle`, so no translated fragments are glued together.
* **Focus ring:** the project's, as above.
* **Package controls:** `Select` is a Kendo DropDownList and `YesNo` / `Segmented` are Kendo radio groups (through `nhsn-react-core`), so keyboard behaviour comes from Kendo; `Segmented` keeps its group name in a visually hidden label.
* **Modal and Drawer:** rendered inline, not portalled. `Modal` also takes a `footer` for a custom action row.
* **Class names:** the design has no class names (it styles inline). Shared-component classes are `nhsn-link__ds-*`; keep that prefix so they do not clash with screen-level `nhsn-link__*` rules, and give a rule more specificity than `.nhsn-link h2` and similar element rules when it styles a heading.
* **Not from the design:** `fields/layout.tsx` holds `HeadingPause`, `AcronymText`, `acronymLabel`, `acronymTitle`, `NewTabAnnouncement`, `RequiredAsterisk`, `StepActions`, `InlineSpinner`, `SidePanel` and `SidePanelLayout`, and re-exports `FormSection`, `MessageContainer`, `NHSNLoadingIndicator`, `NoData`, `PageHeader` and `RequiredFieldNotice` from `nhsn-react-core`. Use them only where no design-system component covers the need; they stay until the design covers them.

## Reconciling Design with the Existing App

* The prototype groups tasks into 3 steps with a dashboard. The flow in `flow.ts` is a linear list of steps (read it for the steps that are enabled). How the design's steps, tasks and dashboard map onto the flow is not decided; do not decide it as part of a screen change; ask first. Until it is, the onboarding nav (step tabs and sub-task row), the dashboard and the help rail cannot match the design; build the content area of a task screen to the design and list that chrome under Open Items.
* Do not re-enable a commented-out step in `flow.ts` or restore a deleted step folder; a screen is rebuilt to the design instead.
* The prototype's behavior (save on every exit, row-level error timing, re-check of dependent tasks) is described in `CORRECTIONS.md`. Implement it through the task foundation (`onboarding/tasks/`), the BFF's task statuses and the screen's `validate.ts`, not with prototype-style local state.
* The prototype is a click-through. Do not copy its outcome switches, sample data or timers. Use `ApiClient` and the mock.
* Where the design and the existing code disagree, or the design says "to be confirmed" (the README and `CORRECTIONS.md` list open items), report it and ask. Do not guess.
