# Design reference and rebuilt screens

Detail file of the `nhsn-ui-codegen` skill. Read it when you build a screen to the design or add a step. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Design Reference

The design is high-fidelity: the README asks for a pixel-accurate rebuild. Take both behaviour and appearance from it, per screen:

* **Behaviour:** wording, field order, validation rules, states and flow branches.
* **Appearance:** sizes, spacing, type (size, weight, line height), colours, borders, radii, alignment, and the default, hover, focus, active, disabled and error look of each element.

Where the values come from, in this order:

1. The README's **Global layout** section (header, nav, main-content padding, help rail and drawer) and the numbered entry for the screen under **Screens**. Both give exact pixel values.
2. The rendered v4 prototype for anything the README does not state. Read the element's inline `style`; v4 uses tokens there, so the token name usually comes with it.
3. `COMPONENTS.md` and `Nhsn<Name>.dc.html` for a component's internal look. Do not restyle a shared component locally to match a screen; if the screen needs a different look, change the component for all callers, as above.

Turning values into CSS:

* Map every colour, size and space to a token in `nhsn-tokens.css` by value (`grep` the hex or px). Use a raw px value only where no token matches, and never a raw hex; add a token instead.
* The design is drawn at 1440px desktop. A fixed width in the design (a 270px field, a 640px input, a 780px modal) becomes the element's `max-width`, or `width: min(<design px>, 100%)`, so it matches at desktop and still reflows inside a narrow host. Grids keep the design's column count at desktop and wrap with `auto-fit` / `minmax` below it. See Embed Constraints for why not `@media`.
* Large display type may scale down with the container (`clamp()` on `cqi`, as the Welcome title does) but must reach the design's size at desktop.
* The accessibility and embed rules in this skill win over the design (focus ring, contrast, 24px targets, no fixed positioning). Where one changes how the screen looks, keep the difference small and list it under Open Items.

Finding things in the prototype:

* Screens in the prototype are marked `data-screen-label="NN Name"`. Find one with `grep -n 'data-screen-label="05' "../Design/claude-design-export/NHSN Onboarding Prototype v4.dc.html"` (from `nhsn/NHSN-App-UI-New/`).
* The README has acceptance criteria per screen (Welcome, Dashboard, Facility Details, Server Connection, HSLOC, Encounter, Patients of Interest, Census Results, MRN, Facility Identity, Test Reports, Report Status, Report Detail, patient timeline and mapping modals). Read the section for the screen you build.
* Do not copy the prototype's markup, inline styles or global rules. Rebuild it from the shared components.
* The prototype needs its `support.js` to render, which is in the handoff folder. If you cannot render it, read the markup and say the comparison was static.
* The older prototypes in `claude-design-export/` (`v3`, `v2` and the unversioned one) are superseded by v4.

## Rebuilt Screens

A screen rebuilt to the design lives in `src/core/onboarding/steps/<screen>/`, with `steps/welcome/` as the reference. Keep the folder to the same small set of files the old steps used (`nhsn/NHSN-App-UI/src/core/onboarding/steps/`); do not split a screen into extra `Page`/wrapper files.

```text
src/core/onboarding/steps/
  welcome/                    reference (no rules, so no validate.ts)
    WelcomeStep.tsx
    WelcomeStep.css
    WelcomeStep.test.tsx
  <screen>/                   e.g. fhir/
    <Screen>Step.tsx          the screen (FhirStep.tsx)
    <Screen>Step.css          its own styles (FhirStep.css)
    <Screen>Step.test.tsx     renders the step
    validate.ts               pure completion/field rules, only if the step has any
    validate.test.ts          tests for validate.ts
    <Child>.tsx               optional, only when large or reused
```

* `<Screen>Step.tsx` is the screen: it reads `useOnboarding()`, `useStepChrome`, `useNotifications` and `useApiClient` itself and renders the markup, composed from `fields`. Extract a child component into the same folder only when it is large or reused (as the old `report/PatientSelection.tsx` was).
* `<Screen>Step.css` holds the screen's own `nhsn-link__<screen>-*` rules and is imported by `<Screen>Step.tsx` (`import './<Screen>Step.css';`). Shared step and layout rules stay in `NHSNLink.css`.
* `validate.ts` (and `validate.test.ts`) holds the step's pure field rules when it has any.
* `<Screen>Step.test.tsx` renders the step (see `testing.skill.md`).
* Add the step to `STEPS` in `flow.ts`, its id to `STEP_IDS` in `onboarding/types.ts` (which derives `StepId`), and its route to `ROUTES` in `routing/routes.ts` (with `task` set for a task screen, so the availability guard applies).
* Export the Step named and as `default` (as `WelcomeStep` does), so it can be lazy-loaded later.
* Add the screen's copy under its own key group in the bundled `onboarding.json` (as `welcome` is).
* Call `useStepChrome(null)` only when the page renders its own `h1` and actions, as `WelcomeStep` does.
