# Accessibility

Detail file of the `nhsn-ui-codegen` skill. Read it when you add or change anything interactive, labels, focus or announcements. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Accessibility

Target WCAG 2.1 AA. Accessibility is part of "done", not a follow-up. The users include people on screen readers (the code already compensates for NVDA behaviour) and keyboard-only users.

## Structure and Semantics

* Use the shared component first: `Button` for actions, `DataTable` for tabular data, the field components in `core/fields/` (which render the `label`, hint and error) for inputs. They already render the right native element. Where no shared component exists, use the native one: `a` for navigation, `ol` / `ul` for lists, a real `button` for an action that is not a styled `Button`. Add ARIA only when no native element fits.
* One `h1` per view and no skipped heading levels. Step titles come through `useStepChrome` unless the page renders its own `h1` (`useStepChrome(null)`); do not add a second `h1`.
* Do not use `div` or `span` with `onClick` as a control. If it acts, it is a `button`.
* Mark the current item with `aria-current` (`RouteLink` and `SubNav` use `"page"`).
* Group related controls with `fieldset` / `legend` or `role="group"` with a label (radio groups, repeated mapping rows).
* Tables have column headers (`th` with `scope`) and an accessible name (caption or `aria-label`). Make sure whichever table component you use renders them, and check its output.

## Names, Labels and Descriptions

* Every control has an accessible name. A visible label is preferred over `aria-label`.
* Repeated controls need distinguishing names: a "Remove" button per row gets an `aria-label` saying which row (the shared `Button` accepts `aria-label` for this).
* Link each field to its error and hint with `aria-describedby`, and set `aria-invalid` when it has an error. The shared fields do this; a custom control must do it too.
* Mark required fields in text or programmatically (`required` / `aria-required`), not only with an asterisk. `RequiredAsterisk` is `aria-hidden`.
* A link that opens a new tab must say so: render `NewTabAnnouncement` next to it.
* Decorative icons get `aria-hidden="true"`. An icon-only button needs an accessible name from a translated string.
* Never convey meaning by color alone: pair status colors with text or an icon.

## Keyboard and Focus

* Every interactive element is reachable and operable with the keyboard, in a logical tab order that matches the visual order. Do not use positive `tabindex`.
* Keep focus visible. Never write `outline: none` without an equal replacement.
* Custom widgets (tabs, menus, comboboxes, chip selects) follow the WAI-ARIA Authoring Practices keyboard model: arrow keys within the widget, Tab to leave, Escape to close.
* After navigating between steps, move focus into the new content (`StepHost` focuses the step panel; `RouterProvider` announces the new page title). When content appears or disappears because of a user action, put focus somewhere sensible, never on `body`.
* Modals: focus moves in on open, Tab and Shift+Tab are trapped, Escape closes, focus returns to the trigger on close, and the dialog is named by its title (`aria-labelledby`). Use the shared `Modal`; do not build another dialog.
* Do not trap keyboard focus anywhere else.

## Announcements and Dynamic Content

* Announce asynchronous results (saved, connection test passed or failed, upload result) in a live region: `role="status"` for polite, `role="alert"` only for errors that need immediate attention.
* The live region must exist in the DOM before its content changes, or it is not announced.
* A loading state is announced and the busy control is not removable from the tab order mid-action (`disabled` with `aria-disabled` and the loading text).
* After a failed Continue, tell the user what is wrong: show a summary message and move focus to it or to the first invalid field.
* Do not auto-dismiss messages that carry information the user needs to act on. Auto-dismiss only transient confirmations, and keep them long enough to read.
* Respect `prefers-reduced-motion` for any animation you add (spinners excepted when they are the only loading signal).

## Screen Reader Pronunciation

* Wrap translated text containing `HSLOC`, `POI` or `EHR` in `AcronymText` so NVDA spells it out. For `aria-label` strings use `acronymLabel(text)`. Extend the map in `fields/layout.tsx` if another short form is mispronounced.
* `HeadingPause` adds a pause after a heading for screen readers; use it where existing step titles do.
* Set the `lang` attribute on any text in a different language than the page.

## Visual

* Text contrast at least 4.5:1 (3:1 for large text and for UI component borders and icons). Check new tokens against their backgrounds.
* Content must reflow and remain usable at 200% zoom and at 320 px width without horizontal scrolling of the page. Wide tables scroll inside their own labelled container.
* Touch targets are at least 24 by 24 CSS pixels.
* Do not rely on hover alone. Anything shown on hover (tooltips) is also available on focus and by keyboard.

## Verifying Accessibility

* Write tests with Testing Library using role and name queries (`getByRole('button', {name: ...})`). If a control cannot be found by role and name, it likely has an accessibility defect.
* Test keyboard behaviour with `user-event`: Tab order, Enter and Space activation, Escape on dialogs, focus after open and close.
* Assert error wiring: `aria-invalid`, and that the error text is referenced by `aria-describedby`.
* No automated accessibility checker (such as `axe`) is installed. Do not add one without asking.
* In the browser, tab through the whole screen with the keyboard only, and check focus is always visible and in order.
* Read the accessibility tree with the browser's `read_page` or DevTools to confirm names, roles and states.
* Say which of these you did not do. Automated and manual checks do not replace testing with a real screen reader, so state when that was not done.
