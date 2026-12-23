# Forms, validation and translated text

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Forms and Validation

Do:

* Put rules in a pure `validate.ts` in the screen's folder, and test each rule and edge case (whitespace, case, duplicates, empty).
* Show errors for a field only after it is touched or after a submit attempt.
* Wire `id`, label, `aria-describedby` and `aria-invalid` for every field. The shared fields do this; reuse them.
* Use the same rule for what blocks Continue and for field errors so they cannot disagree.
* Trim and normalise before comparing values (case, whitespace) when duplicates matter.

Do NOT:

* Re-implement a field that exists in `core/fields/`.
* Validate in the render path with side effects.

## Onboarding task screens

A task screen that saves its own values is built on the task foundation in `onboarding/tasks/`. Read these before writing one: `useTaskForm.ts` (the form), `useTaskAutosave.ts` (the save queue), `registry.ts` (per-task definitions), `taskCheck.ts` (validation result and helpers), `rules.ts` (field rules) and `constants.ts`. The tests next to them show the intended use.

**Holding values and binding fields**

* A screen holds its task values only through `useTaskForm`. It does not keep them in its own state, and it does not save them itself.
* `useTaskForm` takes the facility id, the task key, the values and `rowVersion` from the task's GET, and an `onSaved` callback. Mount it only after that GET has resolved, because it reads `initialValues` once.
* Bind a top-level field with `form.field(name)`. It returns `id`, `value`, a translated `error` (only once the user should see it), `onChange`, `onBlur` and `onCommit`. A text input uses `onChange` and `onBlur`; a finished answer (select, checkbox, yes/no) uses `onCommit`.
* For rows and nested values use `form.update(path, change)`, `form.touch(path)` and `form.error(path)`, with paths built by `rowField(list, index, field)` so they match the BFF's paths.
* Put `form.rootRef` on the element that holds the fields, so a refused leave can focus the first invalid field.
* Show the form-level summary from `form.showSummary`; show the save state from `form.autosave.status` (its label keys are in `tasks/constants.ts`).

**Validating**

* A task's client rules are a `validate` function (in the screen's `validate.ts`) that its `registry.ts` entry points to. It returns a `TaskCheck`: `errors` (field path to error code; bad values) and `missing` (paths of required values still empty). Build it with `TaskChecker`.
* Mirror the task's handler on the BFF: same paths, same error codes, same decision between an error and a missing value. An empty value is never an error; it is `missing`. Rules that need server data (vocabulary membership, FHIR path compilation) stay on the BFF, and its 422 shows on the field by itself.
* Field rules and limits shared by tasks live once in `rules.ts` (N5). Test every rule.
* A value only the screen can see as bad, because the task's values cannot hold it, is passed to `useTaskForm` as `screenErrors`. It blocks saving and leaving like a rule error, and the screen shows its own message for it.
* While a value has a format error, nothing is sent. Missing values are saved as a draft and the task stays incomplete.

**Saving and leaving**

* Saving is automatic and debounced by `useTaskAutosave`; every save is the full task save with the `rowVersion` the previous one returned. A screen never calls `saveOnboardingTask` or `getOnboardingTask`, and never imports `useTaskAutosave`; ESLint blocks all three in `onboarding/steps`.
* `onSaved` receives every task's status after each save. Use it to refresh the statuses that the dashboard, navigation and route guards read.
* Leave through `form.leave()`. It saves, waits, and returns false when the user must stay. Register it with `useLeaveGuard` from the router, so navigating away runs it.
* A task that runs an action against saved values (a connection test, a census pull) goes through `form.autosave.runEvidenceAction`, which saves pending edits first.
* Which tasks are complete or available comes from the BFF's task statuses. Read a task's availability through `taskStatusFor` in `onboarding/taskProgress.ts`; never recompute it on a screen.

**Registering and copy**

* Add the task's definition to `AUTO_SAVED_TASKS` in `registry.ts` (title key, optional `validate`, `backup`). Never `switch` on a task key in shared code.
* Set `backup: false` for a task whose values can hold patient identifiers (see `security.md`).
* Copy lives in the bundled `onboarding.json`: `tasks.titles.<TaskKey>`, error copy under `tasks.errors.<code>` (looked up through `taskErrorKey`), and the screen's own keys. Add the same keys to the BFF's `Localization/{en-US,es}/onboarding.json`.
* Load the task with `TaskPage` (`onboarding/tasks/TaskPage.tsx`), never by calling `getOnboardingTask` from the step. It reads the task fresh on every visit, mounts the screen only once that read resolves, and hands the screen the task, an `onSaved` that records the statuses a save returns, and a `reload` for a conflict.

---

# Internationalisation

* No literal user-visible text in TSX, including `aria-label`, `title`, placeholders and error messages.
* Use `useTranslation(['onboarding', 'common'])` and `t('namespace:key.path')`.
* Add keys to `src/core/localization/bundled/*.json`. Keep keys stable: do not rename a key or reuse it with a new meaning, because other locales are served by the BFF. A rebuilt screen adds its own key group rather than repurposing another screen's keys.
* Fields never call `t` themselves for text or errors; the caller resolves the message.
* Never build sentences by concatenating translated fragments. Use interpolation, or `Trans` for inline markup: `<Trans t={t} i18nKey="onboarding:x.y" components={{b: <b />}} />`.
