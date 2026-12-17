# Forms, validation and translated text

Detail file of the `nhsn-ui-codegen` skill. Read it when you build forms, validation, task screens or translated text. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Forms and Validation

Do:

* Put rules in a pure `validate.ts` in the screen's folder returning `{[field]: i18nKey}`, with an `isXComplete(draft)` helper.
* Show errors for a field only after it is touched or after a submit attempt.
* Wire `id`, label, `aria-describedby` and `aria-invalid` for every field. The shared fields do this; reuse them.
* Use the same rule for what blocks Continue and for field errors so they cannot disagree.
* Trim and normalise before comparing values (case, whitespace) when duplicates matter.

Do NOT:

* Re-implement a field that exists in `core/fields/`.
* Validate in the render path with side effects.

## Onboarding task screens (Phase 2)

An auto-saved task screen (Facility, Server, Hsloc, Encounter, Poi, Identity, Mrn) is built on the shared task
foundation in `onboarding/tasks/`. Read `onboarding/tasks/README.md` before writing one; `steps/facility/FacilityStep.tsx`
is the reference. Scaffold a new one with `npm run new:task -- <TaskKey> <folder>`.

* Wrap the screen in `<TaskPage task="...">` and bind fields with `form.field()` (top level) or `form.update` /
  `form.touch` / `form.error` with `rowField(...)` paths (rows). Text inputs use `onChange` + `onBlur`; selects,
  checkboxes and yes/no use `onCommit`.
* A screen built to the design with its own sub-nav, heading and actions uses `TaskLoader` + `useTaskScreen` +
  `TaskAlerts` from `tasks/TaskScreen.tsx` instead (README "A screen with its own design layout"). Never keep task
  values in the Phase 1 draft (`patch`, `save`, `draft.<section>`); which tasks are complete comes from the BFF
  (`['onboardingTasks']`); whether a task is available is read through `taskStatusFor` in `onboarding/taskProgress.ts`, never checked again on a screen.
* A query for a task the EHR vendor change resets (census, MRN, test report), or for a census or report sign-off,
  uses a key in `VENDOR_CHANGE_QUERY_KEYS` (`shared/appConstants.ts`) so `useEhrEditor` refetches it after "Change EHR".
* Never call `saveOnboardingTask` / `getOnboardingTask` or use `useTaskAutosave` from a screen; ESLint blocks it.
* `validate.ts` returns a `TaskCheck` (`errors`: field path to BFF error code; `missing`: empty required paths), built
  with `TaskChecker`, and mirrors `<Task>TaskHandler.Validate` on the BFF: same paths, same codes, same missing-vs-error
  decision. Empty values give no errors. Rules that need server data (vocabulary membership, FHIR path compilation)
  stay on the BFF; its 422 shows on the field by itself.
* Add the task to `AUTO_SAVED_TASKS` in `onboarding/tasks/registry.ts`; never `switch` on a task key in shared code.
* Copy: `tasks.titles.<TaskKey>` and the screen's keys in the bundled `onboarding.json` and the BFF's
  `Localization/{en-US,es}/onboarding.json`. Error copy is `tasks.errors.<code>`.

---

# Internationalisation

* No literal user-visible text in TSX, including `aria-label`, `title`, placeholders and error messages.
* Use `useTranslation(['onboarding', 'common'])` and `t('namespace:key.path')`.
* Add keys to `src/core/localization/bundled/*.json`. Keep keys stable; other locales are served by the BFF.
* Fields never call `t` themselves for errors; the caller resolves the message.
* Never build sentences by concatenating translated fragments. Use interpolation, or `Trans` for inline markup: `<Trans t={t} i18nKey="onboarding:x.y" components={{b: <b />}} />`.
