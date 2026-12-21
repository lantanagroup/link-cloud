---
name: nhsn-bff-review
description: Review C# and .NET changes in nhsn/NHSN-App-BFF for correctness, security and sensitive data, facility scoping and authorization, the Link gateway boundary, endpoint conventions, UI contract safety, persistence and migrations, error handling, logging, configuration, cancellation and tests, and report evidence-backed findings with severity. Use when asked to review a diff, PR, branch or set of files in the NHSN BFF, or to check backend code against the BFF's standards before merging. Not for other DotNet/ services.
---

# NHSN BFF Review Skill

## Scope

Review changes to `nhsn/NHSN-App-BFF` against:

* the BFF standards in `nhsn/.claude/standards/bff/` (`README.md` is the index and the precedence rule; `non-negotiables.md` holds NB1 to NB15 and the removal checklist). This skill holds the review workflow only. The rules live in the standards; cite them by file and rule ID and do not restate them,
* the code already in the repository,
* the UI that consumes the BFF (`nhsn/NHSN-App-UI`, its API contract types), for contract changes.

The goal is to catch problems before they merge, and to avoid noise that wastes the author's time.

Paths are relative to `nhsn/NHSN-App-BFF/` unless they start with `DotNet/`, `Tests/`, `nhsn/` or `/`.

---

# Execution Model

1. Determine the scope: the current diff, a PR number, a branch, or named files.
2. Read `non-negotiables.md`, then the standards files for the areas the change touches (see Review Priority).
3. Inspect the changed files first.
4. Trace dependencies where necessary: the endpoint, service, port and adapter chain; `Program.cs` and gateway registrations; the exception handler for a new exception; the migration snapshot; `/app-config.yaml`; the UI contract types for a changed response.
5. Run the automated checks and read their output. The `skill-check` table goes at the top of the review.
6. Verify each finding against the code before reporting it.
7. Give actionable comments, preferring minimal, targeted corrections over rewrites.

Do not assume that every difference from your preference is a problem.

---

# Getting the Scope

```bash
git status --short -- nhsn/NHSN-App-BFF
git diff --stat
git diff <base>...HEAD -- nhsn/NHSN-App-BFF app-config.yaml DotNet/LinkSdk DotNet/ServiceTests
```

For staged-but-uncommitted work use `git diff --cached`. For a PR, use `gh pr diff <number>` and `gh pr view <number>`. The base branch is `dev`.

Include changes outside the BFF folder that belong to the change: `/app-config.yaml`, `DotNet/LinkSdk` (when a Link controller changed), `DotNet/ServiceTests/**/NhsnAppBff/`, and the UI's API contract types.

If the scope is not clear, ask once. If the change is very large, review by area and say which areas were covered.

---

# Existing Violations vs New Ones

Apply the precedence rule in `README.md` of the standards. For review:

* A violation on lines the change did not touch is not a finding. Mention it under Recommended Follow-ups only if it affects the change.
* New code that copies an existing violation is a finding.
* A PR that mixes in fixes unrelated to its purpose is a finding (LOW): it should be split.
* A change that fixes a violation in code it was already changing is fine; note it under Positive Observations.

---

# Automated Checks

Run from the repo root when the environment allows, and report the result of each:

```bash
dotnet build link-cloud.sln
dotnet test DotNet/ServiceTests/ServiceTests.csproj --filter "Category=UnitTests&FullyQualifiedName~NhsnAppBff"
dotnet test DotNet/ServiceTests/ServiceTests.csproj --filter "Category=IntegrationTests&FullyQualifiedName~NhsnAppBff"   # needs Docker
```

Run this one from `nhsn/NHSN-App-BFF` (it needs only Node and git, so it runs even when the build cannot):

```bash
node scripts/skill-check.mjs --base <base>
```

* The repository uses no private NuGet feed. If `dotnet restore` fails, the checks could not run; say so.
* A build error or failing test is a finding in itself. Report it with the output.
* New compiler warnings in changed files (nullable warnings especially) are findings.
* Never claim a check passed if it was not run.

`verification.md` lists what a clean run covers.

---

# Mechanical findings (NB-rules)

`skill-check` checks the Non-negotiables on the lines the change added, in C# only, skipping migrations, designer and snapshot files. Each finding it prints is a review finding, unless the author listed it in Open Items with a reason you accept. Verify it in the code first. Rule text is in `non-negotiables.md`.

| Rule | Severity |
|---|---|
| NB5 | BLOCKER in a new file or service; HIGH when it extends an existing file the change was already editing |
| NB3 | HIGH |
| NB4 | HIGH (the import helper's `catch` is the accepted use) |
| NB9 | HIGH |
| NB12 | HIGH |
| NB2 | MEDIUM |
| NB6 | MEDIUM |
| NB7 | MEDIUM |
| NB13 | MEDIUM; BLOCKER when the text carries a downstream body, URL or internal detail |
| NB11 | LOW |

Why some differ from the general severities below: NB5 is a boundary break, BLOCKER as listed there. NB9 is HIGH (general "missing tests" is MEDIUM) because the author could have listed a reason in Open Items and did not; the check only sees that a test file changed, so read the test. NB3, NB4 and NB12 are HIGH because each leaks a boundary or can hang a request. NB6 is not run by `skill-check`; it is listed because it is the same kind of finding as NB2.

Rules no command can check, so read for them (one line each: rule, where to look, severity):

* NB1: the author's Reuse check, and the diff for a new service, port, mapper, model, constant or helper. Name the existing one with its path. MEDIUM.
* NB6: any cap, range, pattern or downstream-error parser in the diff. MEDIUM.
* NB8: the author's removal list against the removal checklist; search for each leftover. MEDIUM.
* NB10: the diff for constants, defaults or behaviour changed outside the feature. LOW, unless it changes behaviour the UI or Link depends on.
* NB14: literals and `private const` values in services, endpoints, handlers, mappers and gateways, and models declared above the code that uses them. MEDIUM.
* NB15: comments inside method bodies or between statements. LOW; MEDIUM when the pattern repeats through the change.
* Enum request fields: each new enum-typed request body property, in the service that handles it (NB14 names the guard). MEDIUM; HIGH when the unchecked value is stored or written to Link.

Reuse findings carry counts and the path of the existing thing that should have been used. Refer to a rule by its number instead of restating it.

---

# Review Priority

Review in this order. For each area, check the diff against the listed standards.

1. **Security and sensitive data.** Check against: `auth-security.md`, `errors-logging.md`, `configuration-di.md`. BLOCKER: credentials persisted or logged or returned, downstream detail sent to the browser.
2. **Facility scoping and authorization.** Check against: `auth-security.md`, `services-models.md`. BLOCKER: any path that reads or writes another facility's data.
3. **Correctness, including onboarding writes and cancellation.** Check against: `services-models.md`, `link-gateways.md`, `persistence.md`, `cancellation.md`. HIGH: a Link write that rebuilds from scratch and drops fields Link owns, a missing write lock, a non-idempotent retry.
4. **Architecture and the Link boundary.** Check against: `architecture-layers.md`, `link-gateways.md`, `endpoints.md`, `non-negotiables.md`. BLOCKER: a boundary break in new code.
5. **UI contract safety.** Check against: `architecture-layers.md`, `endpoints.md`, `services-models.md`. HIGH unless the PR ships the matching UI change and says so. Compare with the UI's API contract types.
6. **Persistence and migrations.** Check against: `persistence.md`. BLOCKER: an edited or deleted merged migration. HIGH: a model change without a migration.
7. **Error handling.** Check against: `errors-logging.md`.
8. **Endpoint conventions.** Check against: `endpoints.md`.
9. **Configuration and DI.** Check against: `configuration-di.md`. HIGH: a captive dependency.
10. **Logging.** Check against: `errors-logging.md`.
11. **Testing.** Check against: `testing.md`. Recommend tests where they give meaningful protection; do not demand tests for trivial details.
12. **Maintainability and performance.** Check against: `services-models.md`, `persistence.md`, `endpoints.md`. Do not recommend caching, parallelism or micro-optimizations without evidence.
13. **Comments and style.** Check against: `comments-pull-requests.md`. LOW unless a comment is misleading. Do not flag a short description comment that explains why, or ask for existing comments on untouched lines to be rewritten.
14. **Pull request** (when reviewing a PR). Check against: `comments-pull-requests.md`, `verification.md`.

---

# Review Comment Format

For every finding, use:

```text
[SEVERITY] CATEGORY

File: path/to/File.cs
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

* `BLOCKER`: should not merge without correction (secrets or credentials leaked or persisted, cross-facility access, downstream detail sent to the browser, a failing build or tests, an edited merged migration, a Link boundary break in new code).
* `HIGH`: a user-visible defect, data loss or overwrite, a breaking UI contract change, a captive dependency, a missing migration.
* `MEDIUM`: maintainability, missing tests for real behavior, missing OpenAPI metadata, logging at the wrong level, configuration not validated.
* `LOW`: minor clarity, comments, small consistency issues.

Category is one of: `SECURITY`, `AUTHZ`, `CORRECTNESS`, `CONCURRENCY`, `ARCHITECTURE`, `CONTRACT`, `PERSISTENCE`, `ERROR-HANDLING`, `ENDPOINT`, `CONFIG`, `LOGGING`, `TESTING`, `PERFORMANCE`, `STYLE`.

---

# Important Review Behavior

Do NOT:

* Report a finding you did not verify against the code.
* Flag existing violations on unchanged lines.
* Comment on formatting that tooling or the file's own style already settles.
* Recommend patterns because they are popular, or apply general .NET advice that the BFF's standards decide differently.
* Suggest unnecessary abstractions or rewrites.
* Flag every small duplication, or theoretical performance problems without plausible impact.
* Report stylistic preference as an architectural violation.
* Review code outside the scope without saying so.
* Edit files during a review unless asked.

DO:

* Find real problems and give exact locations.
* Trace the endpoint, service, port and adapter chain before commenting.
* Explain the impact in terms of facilities, the UI, Link data or maintainers.
* Suggest the smallest appropriate correction.
* Say what you did not review or could not run.
* Acknowledge good practices the change introduces.

---

# Final Output

Return:

## 1. Summary

```text
Scope:
Files reviewed:
Issues found:
Blockers:
High:
Medium:
Low:
Checks run: dotnet build / unit tests / integration tests / skill-check (passed, failed or not run)
Mechanical findings: <the skill-check table: rule and count>
```

## 2. Review Comments

List only actionable findings, most severe first.

## 3. Positive Observations

Mention important good practices introduced by the change.

## 4. Architecture Concerns

Only include concerns relevant to the reviewed code.

## 5. Not Reviewed

Areas or checks that were not covered, and why (integration tests without Docker, restore failures, manual endpoint check, UI contract comparison). Say which of NB1, NB6, NB8, NB10, NB14 and NB15 you checked by reading.

## 6. Recommended Follow-ups

Improvements that are valuable but should not block the current change, including existing violations the change touched but did not fix.

If there are no meaningful findings, explicitly say:

```text
No significant architectural or engineering violations found.
```

and state the limits of the review.
