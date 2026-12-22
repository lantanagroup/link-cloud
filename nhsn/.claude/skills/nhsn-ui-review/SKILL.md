---
name: nhsn-ui-review
description: Review React and TypeScript changes in nhsn/NHSN-App-UI against the NHSN UI standards and the onboarding wireframe, and report evidence-backed findings with severity. Use when asked to review a diff, PR, branch or set of files in the NHSN UI, or to check UI code before merging.
---

# NHSN UI Review Skill

## Scope

Review changes to `nhsn/NHSN-App-UI` against:

* the standards in `nhsn/.claude/standards/ui/` (`README.md` is the index and precedence; `non-negotiables.md` holds N1 to N13),
* the wireframe in `nhsn/NHSN-Onboarding-Wireframes/` (screens, behaviour, appearance),
* the code already in the repository.

The goal is to catch problems before they merge and to avoid noise that wastes the author's time. This file holds the review workflow only. The rules live in the standards; cite them by file and rule ID and do not restate them.

Paths are relative to `nhsn/NHSN-App-UI/` unless stated otherwise. Standards files are in `nhsn/.claude/standards/ui/`.

---

# Execution Model

1. Determine the scope: the current diff, a PR number, a branch, or named files.
2. Read `non-negotiables.md`, then the standards for the areas the change touches (see Review Priority).
3. Check the wireframe folder is present (see Design Check).
4. Inspect the changed files first.
5. Trace dependencies where needed: callers of a changed shared component, the screen's routes and registrations, the API layer.
6. Run the automated checks and read their output. Their table goes at the top of the review.
7. Identify violations and defects.
8. Verify each finding against the code before reporting it.
9. Give minimal, targeted, actionable comments, not rewrites.

Do not assume that every difference from your preference is a problem.

---

# Getting the Scope

```bash
git status --short -- nhsn/NHSN-App-UI
git diff --stat
git diff dev...HEAD -- nhsn/NHSN-App-UI
```

For staged-but-uncommitted work use `git diff --cached`. For a PR use `gh pr diff <number>` and `gh pr view <number>`. The base branch is `dev`.

`nhsn/NHSN-App-UI-Phase1/` is the old app and is not part of the active app.

If the scope is not clear, ask once. If the change is very large, review by area and say which areas were covered.

---

# Existing Violations vs New Ones

`README.md` (Precedence) decides what counts. In review:

* A violation on lines the change did not touch is not a finding. Mention it under Recommended Follow-ups only if it affects the change.
* New code that copies a neighbour's violation is a finding.
* New logic added inside an already oversized file, instead of a new file next to it, is a finding (N10, MEDIUM).
* A change that fixes a violation in passing is fine; note it under Positive Observations.

---

# Automated Checks

Run from `nhsn/NHSN-App-UI` when the environment allows, and report each one:

```bash
npm run verify          # typecheck + lint + vitest
npm run test:boundary   # when imports, styles or the embed entry changed
```

* A check that could not run is not passed. Say which and why (see `verification.md`).
* A failing check is a finding in itself. Report it with the output.
* Unless `eslint.config.js` has `react-hooks` and `jsx-a11y` rules, a clean lint run says nothing about effect dependencies or accessibility. Read the code for those.

---

# Findings by Rule (N-rules)

No script checks the Non-negotiables, so read the added lines for each rule. A violation is a finding unless the author listed it in Open Items with a reason you accept. Verify it in the code first.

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

Rules the table does not list, so read for them:

* N1: MEDIUM.
* N7: MEDIUM.
* N12: LOW, or MEDIUM when the pattern repeats through the change.
* N13: MEDIUM.

Reuse findings carry counts and quote the existing thing that should have been used, with its path. Refer to a rule by its number instead of restating it.

---

# Review Priority

Review in this order. For each area, check against the named standards.

1. **Security and sensitive data.** Check against: `security.md`.
2. **Correctness, including hooks and async.** Check against: `hooks.md`, `forms-i18n.md` (task foundation), `state-data-errors.md`.
   * Verify every new or changed effect and memo hook by reading it; no lint rule covers this.
   * Do not ask for `useMutation` where the codebase uses the in-flight-flag pattern.
3. **Architecture and boundaries.** Check against: `architecture-components.md`, `design-reference.md` (screen folder shape), `state-data-errors.md` (where API calls are added, vendor query keys).
   * A boundary violation, or a lint disable used to get past one, is a BLOCKER.
   * A `fields` component or abstraction with a single use is a finding only if the change added it.
4. **Embed safety.** Check against: `embed.md`.
   * If the change touches overlays, positioning or styles and nobody loaded `dist/embed`, list that under Not Reviewed.
5. **Design-system conformance.** Check against: `shared-components.md`, `design-reference.md`, `styling.md`.
   * Read the component's source and the wireframe's rendering before judging; do not rely on remembered props.
   * The deliberate differences between shared components and the design are defined in `shared-components.md`. They are not findings.
6. **Error handling.** Check against: `state-data-errors.md`.
   * Do not require an Error Boundary. A missing one is a follow-up, not a finding against an unrelated change.
7. **Accessibility.** Check against: `accessibility.md`.
   * Treat accessibility defects as real findings, not style.
8. **State and data flow.** Check against: `state-data-errors.md`.
   * Do not flag every `useEffect`. Flag one that compensates for poor state design.
9. **Maintainability.** Check against: `architecture-components.md`, `non-negotiables.md`.
10. **Performance and TypeScript.** Check against: `typescript-performance.md`.
    * Do not recommend `useMemo`, `useCallback` or `React.memo` without evidence.
    * Do not report theoretical performance problems without plausible impact.
11. **Testing.** Check against: `testing.md` and N8.
    * Recommend tests where they give meaningful protection. Do not demand tests for trivial details.
12. **Internationalisation.** Check against: `forms-i18n.md`.
13. **Style and comments.** Check against: `code-style-comments.md` and N12.
    * Do not flag a short comment that explains why. Do not ask the author to rewrite comments on lines they did not change.

---

# Design Check

```bash
ls ../NHSN-Onboarding-Wireframes
```

* The wireframe is committed. If the folder is missing it is the wrong checkout: review everything else and list design conformance under Not Reviewed. Do not review from memory.
* Judge visual drift by the comparison in `verification.md` (Design Comparison): the wireframe and the built screen rendered at the same state, at desktop and narrow width. A drift is a finding unless the author gave a reason in Open Items (accessibility rule, embed rule, open question). Deliberate differences are in `design-reference.md` and `shared-components.md`.
* A screen built to the design needs a rendered comparison reported by the author. A missing one, or one made from markup only and not labelled static, is a finding.
* Where the wireframe is ambiguous or silent, the author should have asked, not guessed (`design-reference.md`). A guess is a finding; a stub with a clear visible note is acceptable.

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
* `MEDIUM`: maintainability, missing tests for real behaviour, design drift on one screen.
* `LOW`: minor clarity, comments, small consistency issues.

Category is one of: `SECURITY`, `CORRECTNESS`, `ARCHITECTURE`, `DESIGN`, `EMBED`, `ERROR-HANDLING`, `ACCESSIBILITY`, `STATE`, `TYPESCRIPT`, `I18N`, `PERFORMANCE`, `TESTING`, `STYLE`.

---

# Important Review Behavior

Do NOT:

* Report a finding you did not verify against the code.
* Flag a deliberate difference from the design, or a pre-existing violation on unchanged lines.
* Comment on formatting that tooling or the file's own style already settles.
* Recommend patterns because they are popular.
* Suggest unnecessary abstractions or rewrites.
* Flag every small duplication.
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

## 1. Summary

```text
Scope:
Files reviewed:
Issues found:
Blockers:
High:
Medium:
Low:
Checks run: verify / test:boundary / embed build (passed, failed or not run)
Findings by rule: <rule and count>
Wireframe folder present: yes / no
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
