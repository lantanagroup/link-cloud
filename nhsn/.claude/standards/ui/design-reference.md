# Design reference and rebuilt screens

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Design Reference

The source of truth is the client-approved, pixel-accurate wireframe in `nhsn/NHSN-Onboarding-Wireframes/` (one self-contained HTML file plus its README). Take both behaviour and appearance from it, per screen:

* **Behaviour:** wording, field order, validation rules, states and flow branches.
* **Appearance:** sizes, spacing, type (size, weight, line height), colours, borders, radii, alignment, and the default, hover, focus, active, disabled and error look of each element.

Turning values into CSS:

* Map every colour, size and space to a token in `nhsn-tokens.css` by value (`grep` the hex or px). The wireframe's token names differ from ours; match by value, never by name. Use a raw px value only where no token matches, and never a raw hex: add a token instead and list it under Open Items.
* The wireframe is drawn for a desktop width. A fixed width in it (a field, an input, a modal) becomes the element's `max-width`, or `width: min(<design px>, 100%)`, so it matches at desktop and still reflows inside a narrow host. Grids keep the wireframe's desktop column count and wrap with `auto-fit` / `minmax`.
* The wireframe's responsive rules are `@media` queries (viewport width). Do not copy them: media queries see the host page's viewport, not the component's width (see Embed Constraints). Translate each into intrinsic wrapping (`flex-wrap`, `auto-fit` / `minmax`, `min-width: 0`) or an `@container` query on an element inside the component that sets `container-type: inline-size`. Keep the desktop layout identical to the wireframe, and use the wireframe's breakpoint values only to choose where the container query switches.
* Large display type may scale down with the container (`clamp()` on `cqi`) but must reach the wireframe's size at desktop.
* Never restyle a shared component locally to match one screen. If the screen needs a different look, change the component for all callers.
* The accessibility and embed rules in these standards win over the wireframe (focus ring, contrast, 24px targets, no fixed positioning, no portals, no external fonts, no document-level listeners). Where one changes how the screen looks, keep the difference small and list it under Open Items.
* Wireframe features that rely on the host being the page (app bar, floating help rail, `position: fixed` overlays, document-level listeners) are rebuilt with the shared layout and overlay components, not copied.

## How to read the wireframe

* **Open it.** Open the HTML file in a browser; it needs no server. Reach the screen and state through the wireframe's own navigation (dashboard, then the group and task), including error, empty, locked, complete and dialog states.
* **Read computed styles, do not eyeball.** In dev tools, select the element and read the Computed tab (font, size, line height, padding, border, radius, colour, height). The file declares tokens in more than one `:root` block, and a later block overrides earlier values and maps the working token names onto the final palette. The value that renders is the final cascade, so take a token's value from the computed style of an element that uses it, never from the first declaration. Check hover, focus and disabled by forcing the state in dev tools.
* **Find a screen in the source.** Search the HTML for the screen's visible heading or button text. That lands on its markup; its behaviour is in the single script block, found by the same text or by the ids and classes seen in the markup. Reach nested dialogs and drawers the same way.
* **Sample data is not data.** Facility names, hosts, counts, timers, simulated progress and the controls that switch an outcome (pass/fail, locked/unlocked) exist only to demo the states. Never copy them (N11). Build the real states from the API and the task rules, and use the wireframe only to see what each state looks like.
* **Do not copy markup or inline styles.** Rebuild from the shared components and the screen's own `nhsn-link__<screen>-*` classes.
* **Ignore links to external `claude.ai` artifacts** inside the file. The wireframe folder is the reference.

## When the wireframe is missing or ambiguous

* The folder sits next to the app, so a missing file means a wrong checkout or branch. Stop and say so; do not work from memory or from the old prototype.
* If the wireframe is ambiguous, contradicts itself, or does not show a state you need, ask. Do not guess. A stub with a clear visible note (a disabled control with a reason) is acceptable until the answer arrives; list it under Open Items.

## Rebuilt Screens

A screen rebuilt to the design lives in its own folder under `src/core/onboarding/steps/`. Use an existing rebuilt screen there as the model and keep to the same small set of files; do not split a screen into extra `Page` or wrapper files.

```text
steps/<screen>/
  <Screen>Step.tsx          the screen
  <Screen>Step.css          its own styles
  <Screen>Step.test.tsx     renders the step
  validate.ts               pure field and completion rules, only if the step has any
  validate.test.ts          tests for validate.ts
  <Child>.tsx               optional, only when large or reused
```

* `<Screen>Step.tsx` is the screen. It reads the contexts and hooks it needs itself and renders the markup composed from `core/fields`. Extract a child component into the same folder only when it is large or reused.
* `<Screen>Step.css` holds the screen's own `nhsn-link__<screen>-*` rules and is imported by the Step. Shared step and layout rules stay in `NHSNLink.css`.
* `validate.ts` and `validate.test.ts` hold the pure field rules when there are any.
* `<Screen>Step.test.tsx` renders the step (see `testing.md`).
* Export the Step by name (see `architecture-components.md` for `export default`).
* Register the screen in each place a step is listed: its id in `STEP_ID` (`shared/appConstants.ts`) and in `STEP_IDS` in `onboarding/types.ts` (which derives `StepId`); its route in `ROUTES` in `routing/routes.ts`, using ids and paths from `routing/constants.ts` (`kind` task with a `task` key for a task screen, so the availability guard applies); and its component in the route-to-screen switch in `NHSNLink.tsx`. Until a screen is built, the switch shows a placeholder.
* Add the screen's copy under its own key group in the bundled `onboarding.json` (`core/localization/bundled/`).
