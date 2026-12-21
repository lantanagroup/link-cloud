---
name: nhsn-ui-codegen
description: Workflow for generating React and TypeScript code in nhsn/NHSN-App-UI - components, hooks, steps, state, API access, forms, i18n, styling, accessibility, design fidelity and tests. Use whenever writing or modifying any UI code in that project, so the output follows the project's standards and the NHSN design.
---

# NHSN UI Code Generation Skill

## Purpose

Generate production code for `nhsn/NHSN-App-UI` that already follows the project's standards, so a reviewer has nothing structural to correct, and that matches the NHSN design when it is built to it. Write code that reads like the surrounding code: match its naming, comment density and idiom.

Paths are relative to `nhsn/NHSN-App-UI` unless stated; the standards are in `nhsn/.claude/standards/ui/` and the design source is `nhsn/NHSN-Onboarding-Wireframes/`.

---

# Execution Model

1. Read the files you will touch and one or two neighbours of the same kind.
2. Do the Reuse check (below) before you write anything.
3. Read `nhsn/.claude/standards/ui/README.md`, then `non-negotiables.md` and the topic files for the areas you touch. Read them before you write, not after.
4. Identify which layer the new code belongs to, then write the smallest change that solves the request.
5. Add or update the tests for what you wrote (N8).
6. Run the Done check.
7. Report with the Final Output.

Do not refactor unrelated code. Do not add features that were not requested.

---

# Standards

The rules live in `nhsn/.claude/standards/ui/`. `non-negotiables.md` (N1 to N13) always applies; `README.md` says which file to read for which area, and how neighbouring code ranks against the standards.

---

# Reuse check

Do this before you write any new component, hook, query, validator, constant or CSS rule (N1, N2). Search, and read what you find:

```bash
git grep -n --untracked -i "<name or idea>" -- src
```

Look in these places:

* `core/fields/`: the shared design-system components.
* `core/onboarding/` and `core/onboarding/tasks/`: shared hooks, modals and the task foundation.
* `core/shared/` and `core/api/`: shared constants and query keys, helpers, the API layer.
* The neighbouring screens in `core/onboarding/steps/`. If two of them already do what you are about to do, extract it first.

Report what you found in the Final Output. "Searched, found nothing" without saying where is not a Reuse check.

---

# Done check

Run this before the Final Output and paste the results into the report.

1. Run the checks in `nhsn/.claude/standards/ui/verification.md` from `nhsn/NHSN-App-UI`, including `npm run verify` and `npm run test:boundary` where it says they apply. Every finding is fixed or listed in Open Items with the reason. A check that could not run is reported as not run, as verification.md says.
2. Answer these in the report:
   * N1: What did you search for, and what did you reuse? What did you create, and why did nothing existing fit?
   * N7: What did you remove, and did you delete everything only it used?
   * Would a reader comparing two screens side by side find a block you wrote pasted into both?
   * For a screen built to the design: did you do the Design Comparison in verification.md?

---

# Important Behavior

* Keep changes small and reviewable, and say what you assumed and what you did not check.
* The rules on abstractions and dependencies are in `architecture-components.md`; follow them.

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

Short list of the standards that shaped the code (layer, state location, API access, i18n keys added, tests added).

## 3. Reuse check

```text
Searched (where, for what):
Reused:
Created, and why nothing existing fit:
Removed, and what only it used (N7):
```

## 4. Done check

```text
npm run verify:
npm run test:boundary:
Manual browser check:
Design comparison (wireframe's desktop width / narrow width, rendered or static):
Keyboard-only pass:
Accessibility tree / labels checked:
Screen reader tested:
```

State what passed, what failed and what was not run.

## 5. Standards files read

List the files from `nhsn/.claude/standards/ui/` that you read before writing.

## 6. Open Items

Assumptions, missing backend endpoints, design questions, existing violations you noticed but did not fix, and anything left undone.
