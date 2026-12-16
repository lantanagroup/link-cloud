---
name: nhsn-ui-codegen
description: Conventions for generating React and TypeScript code in nhsn/NHSN-App-UI-New - components, hooks, state, API access, forms, i18n, styling, accessibility, design fidelity and tests. Use whenever writing or modifying any UI code in that project, including new components, hooks, steps, utilities and tests, so the output follows the project's architecture, React standards and the NHSN design.
---

# NHSN UI Code Generation Skill

## Purpose

Generate production code for `nhsn/NHSN-App-UI-New` that already follows the project's architecture, boundaries and conventions, so a reviewer has nothing structural to correct, and that matches the NHSN design when it is built to it.

Write code that reads like the surrounding code: match its naming, comment density and idiom.

Paths are relative to `nhsn/NHSN-App-UI-New/` unless stated otherwise. The exception is `Design/`, which sits beside the app at `nhsn/Design/` (`../Design/` from `nhsn/NHSN-App-UI-New/`).

---

# Precedence: This Skill Over Neighbouring Code

"Read the neighbours and copy their pattern" applies to naming, structure, imports and idiom. It does not apply to defects. Existing code can break this skill's rules, so check a neighbour against them before copying from it. Known examples (verify in the code; this list can be out of date): `OnboardingProvider.tsx` and `NHSNLink.tsx` are oversized, `fields/layout.tsx` uses `key={index}`, and `NHSNLink.tsx` reads the page through `document` (hint handling).

* Where a neighbour breaks a rule here, follow this skill, not the neighbour. Do not copy the violation.
* Inside an oversized file, follow N10: do not grow it. Put new logic in a new child component or hook file next to it and import it.
* Do not fix the existing violations as part of the task. Mention them in Open Items.

---

# Execution Model

When this skill is invoked:

1. Read the files you will touch and one or two neighbours of the same kind.
2. Do the Reuse check (below) before you write anything.
3. Read the reference files for the areas you touch (Reading map). Read them before you write, not after.
4. Identify which layer the new code belongs to, then write the smallest change that solves the request.
5. Add or update the tests for what you wrote (N8).
6. Run the Done check.
7. Report with the Final Output: the Reuse check, the Done check results and the reference files you read.

Do not refactor unrelated code. Do not add features that were not requested.

---

# Non-negotiables

These rules were broken most often in earlier work. They always apply, and each one has a number so the Done check and the review skill can point at it. `npm run check:skill` (run from `nhsn/NHSN-App-UI-New`) checks the ones a command can check. It judges only the lines you added.

| # | Rule | How it is checked |
|---|---|---|
| N1 | **Reuse before creating.** Before you write a component, hook, query, validator, constant or style, search for one that already does the job and use it. If one almost fits, extend it for every caller. Do not fork a near-duplicate. | Reuse check, in your report |
| N2 | **Extract on the second use.** If the code you are about to write is a block of about 10 lines or more (JSX, a query, a validator, a CSS block) that already exists in another file, extract it and use it from both places. Never paste it. | `check:skill` N2 |
| N3 | **Shared components only.** No raw `<button>`, `<input>`, `<select>`, `<textarea>` or `<table>` outside `core/fields`. Use the `fields` component, or extend it. | N3 |
| N4 | **Import from `core/fields` only.** Never import `@nhsn/nhsn-react-core` or `@progress/*` outside `core/fields`. | N4 |
| N5 | **One rule, one place.** A validation rule, a query key or a constant exists once, and every screen imports it. Task rules live in `onboarding/tasks/rules.ts`, query keys in `QUERY_KEYS`. | N5 and N2, plus the Reuse check |
| N6 | **Delete, never comment out.** Git keeps the history. | N6 |
| N7 | **Remove what you orphan.** When you delete or replace something, delete what only it used: CSS classes, constants, types, i18n keys, exports and tests (Removal checklist). | Removal checklist, in your report |
| N8 | **Tests ship with the code.** New or changed logic in `src/core` comes with its test in the same change. If you think none is needed, say why in Open Items. | N8 |
| N9 | **Tokens only.** No `!important` and no hex colours in CSS. Use the tokens in `nhsn-tokens.css`. | N9 |
| N10 | **Files stay small.** A new file stays under about 350 lines. A file already over 350 lines does not grow: put the new logic in a new file next to it. | N10 |
| N11 | **No made-up results.** No sample data, fake ids or simulated success in `core/`. A button that cannot work yet is disabled with a visible reason. It does not show a message that pretends it worked. | N11 (`Math.random`); the rest by reading |
| N12 | **Comments only where they add something.** Do not write a comment that restates the code, narrates a step, or sits between statements inside a function, a component body or JSX. Keep a short comment only on a declaration (type, prop, exported function or constant group) where it says why or what a reader cannot see from the code. Delete such a comment you find in a file you touch for another reason only when you are already editing those lines. | By reading the diff |
| N13 | **No string or number literals in logic.** A field name, form path, route or storage key, query-key part, row-key prefix, file name, separator, delay or threshold that a feature uses is defined once, in a `constants.ts` next to the feature (or in `core/shared/` when two features use it), and imported at every site. Type aliases and prop interfaces go in a `types.ts` next to the feature, not above the component that uses them. Translation keys stay literal so they can be searched, and so do CSS class names. Check existing constants (`appConstants.ts`, `HELP_TOPIC`, `TASK_KEY`, `QUERY_KEYS`) before adding one (N1). | By reading the diff |

---

# Reuse check

Do this before you write any new component, hook, query, validator, constant or CSS rule. Search the code, and read what you find:

```bash
git grep -n --untracked -i "<name or idea>" -- src
```

Look in these places:

* `core/fields/`: the design-system components.
* `core/onboarding/` and `core/onboarding/tasks/`: shared hooks, modals, task rules.
* `core/shared/` and `core/api/`: constants such as `QUERY_KEYS`, helpers, the `ApiClient`.
* The neighbouring screens in `core/onboarding/steps/`. If two of them already do what you are about to do, extract it first (N2).

Report what you found in the Final Output. "Searched, found nothing" without saying where is not a Reuse check.

---

# Removal checklist

When your change deletes or replaces a screen, component, hook, function or feature, find what only it used and delete that in the same change:

1. Its CSS classes and styles. `git grep -n "<class-name>" -- src` returns nothing.
2. Its constants, types and exports. Nothing else imports them.
3. Its i18n keys, in every locale file.
4. Its tests and test fixtures.
5. Its imports. Do not leave code behind as a comment (N6).

Run the search for each name you removed. Anything still referenced stays. Anything unreferenced goes.

---

# Reading map

Read the reference file for each area you touch before you write. Most changes touch at least three. When in doubt, read it.

| You are working on | Read |
|---|---|
| A screen, component, button, field, table or modal; using the design system | `references/shared-components.skill.md` |
| A screen built to the design; the folder shape of a step | `references/design-reference.skill.md` |
| Styles, imports, DOM access or anything that could leak into the host page | `references/embed.skill.md` |
| New files, imports between folders, how a component is structured | `references/architecture-components.skill.md` |
| `useEffect`, `useMemo`, `useCallback`, async work in a component | `references/hooks.skill.md` |
| State, the draft, API calls, queries, error handling | `references/state-data-errors.skill.md` |
| Forms, validation, task screens, translated text | `references/forms-i18n.skill.md` |
| CSS | `references/styling.skill.md` |
| Any interactive element, labels, focus, announcements | `references/accessibility.skill.md` |
| Types, performance | `references/typescript-performance.skill.md` |
| Tests | `references/testing.skill.md` |
| Code style, comments | `references/code-style-comments.skill.md` |
| Running checks, comparing a screen with the design | `references/verification.skill.md` |

Section names mentioned inside a reference file may live in another reference file. Use this table to find them.

---

# Project Facts

* React 18, TypeScript with `strict: true`, webpack, vitest, i18next.
* One codebase, two outputs: an embeddable web component loaded by a host application, and a standalone shell used only for development.
* The component is embedded in someone else's page, so it must not leak styles, globals or secrets. The rules for this are in `references/embed.skill.md`.
* Data access goes through an `ApiClient` port with a real `BffApiClient` and an offline `MockApiClient`.
* Shared components live in `core/fields/`: the 25 NHSN design-system components, exported from `fields/index.ts`, plus `fields/layout.tsx`, which holds layout and screen-reader helpers and re-exports a few older components from the Kendo-based `nhsn-react-core` package. Where the package has a matching component, the shared component wraps it (see "Wrap nhsn-react-core" in `references/shared-components.skill.md` below). `core/fields/` is the only place that package may be reached.
* Onboarding is a flow of steps; each task screen loads and auto-saves its own task through `onboarding/tasks/` (the Phase 1 draft is not loaded). The steps are listed in `STEPS` in `onboarding/flow.ts`; read it, and do not assume which steps exist or are enabled.

---

# Done check

Run this before the Final Output, and paste the results into the report.

1. `npm run check:skill` from `nhsn/NHSN-App-UI-New`. Every finding is fixed, or listed in Open Items with the reason. To check a whole branch, add `-- --base <ref>`.
2. `npm run verify`, and `npm run test:boundary` when imports, styles or the embed entry changed. If a check could not run, say so.
3. Answer these in the report:
   * N1: What did you search for, and what did you reuse? What did you create, and why did nothing existing fit?
   * N7: What did you remove, and did you delete everything only it used?
   * Would a reader comparing two screens side by side find a block you wrote pasted into both?
   * For a screen built to the design: did you do the Design Comparison (`references/verification.skill.md`)?

---

# Important Behavior

Most rules in the reference files already say what to do. These are not stated elsewhere:

* Do not add abstractions, wrappers or generic helpers before a second use. At the second use, extract (N2). The one exception is a shared component in `core/fields/`, which follows the stricter rule in `references/shared-components.skill.md`: the design system defines it, or it is needed on three or more screens.
* Do not add a dependency without asking.
* Keep changes small and reviewable, and say what you assumed and what you did not check.

---

# Final Output

Return:

## 1. Summary

```text
What was built or changed:
Files created:
Files changed:
```

## 2. Conventions Applied

Short list of the project rules that shaped the code (layer, state location, API access, i18n keys added, tests added).

## 3. Reuse check

```text
Searched (where, for what):
Reused:
Created, and why nothing existing fit:
Removed, and what only it used (N7):
```

## 4. Done check

```text
npm run check:skill (paste the table; each finding fixed or listed in Open Items):
npm run verify:
npm run test:boundary:
Manual browser check:
Design comparison (1440px / narrow, rendered or static):
Keyboard-only pass:
Accessibility tree / labels checked:
Screen reader tested:
```

State what passed, what failed and what was not run.

## 5. Reference files read

List the files from `references/` that you read before writing.

## 6. Open Items

Assumptions, missing backend endpoints, design questions, and anything left undone.
