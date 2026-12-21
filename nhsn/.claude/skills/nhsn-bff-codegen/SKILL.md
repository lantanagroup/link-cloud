---
name: nhsn-bff-codegen
description: Workflow for generating or changing backend code in nhsn/NHSN-App-BFF - Link gateway calls, endpoints, application services, configuration and DI, EF Core persistence and migrations, errors and logging, authentication and facility scoping, tests and the PR workflow. Use for any feature, fix or refactor in nhsn/NHSN-App-BFF. Not for other DotNet/ services. For reviews use nhsn-bff-review.
---

# NHSN BFF Code Generation Skill

## Purpose

Generate code for `nhsn/NHSN-App-BFF` that already follows the BFF's architecture and standards, so a reviewer has nothing structural to correct. Write code that reads like the surrounding code.

The BFF is the backend for the embedded NHSNLink UI (`nhsn/NHSN-App-UI`). It does three things:
- authenticates the NHSN user from a JWT;
- keeps a small amount of its own state in SQL Server;
- orchestrates Link microservices through LinkSdk.

Paths are relative to `nhsn/NHSN-App-BFF/` unless they start with `DotNet/`, `Tests/`, `nhsn/` or `/`. The rules live in `nhsn/.claude/standards/bff/`. This skill holds only the workflow.

---

# Standards

* `nhsn/.claude/standards/bff/non-negotiables.md` (NB1 to NB15 and the Removal checklist) always applies.
* `nhsn/.claude/standards/bff/README.md` is the map: which file to read for which area, the precedence of standards over existing code, and the project facts.

---

# Execution Model

1. Read the files you will touch and the nearest existing feature of the same kind, found by role (`architecture-layers.md`, Finding the Shape to Copy).
2. Do the Reuse check (below) before you write anything.
3. Read `README.md`, then `non-negotiables.md`, then the topic files for the areas you touch. Read them before you write, not after.
4. Identify the layer the code belongs to. Check whether LinkSdk already has the operation (`DotNet/LinkSdk/Clients/Interfaces/`).
5. Write the smallest change that solves the request, in the Build Order (`architecture-layers.md`, Build Order).
6. Add or update the tests for what you wrote (NB9).
7. Run the Done check.
8. Report with the Final Output.

Do not refactor unrelated code. Do not add features that were not requested (NB10).

---

# Reuse check

NB1. Do this before you write any new service, port, mapper, model, constant, rule or helper:

```bash
git grep -n --untracked -i "<name or idea>" -- .
```

Read what you find in these places:

* `Application/Interfaces/` and `Application/Services/`: a port or service that already does it.
* The onboarding validation rules class under `Application/Services/`: caps, ranges and patterns (NB6).
* `Infrastructure/Link/` and `Infrastructure/Link/Mappers/`: gateways, mappers and the response handler.
* `Infrastructure/Errors/` and `Domain/Exceptions/`: an exception and handler for the failure you are about to model.
* `Application/Models/`: a model the UI already receives.
* Helpers and mappers next to the code you are changing. If two places already do what you are about to do, extract it first (NB2).

Report where you searched and what you found. "Searched, found nothing" without saying where is not a Reuse check.

---

# Done check

Run this before the Final Output and paste the results into the report.

1. `node scripts/skill-check.mjs` from `nhsn/NHSN-App-BFF`. Fix every finding, or list it in Open Items with the reason. To check a whole branch, add `--base <ref>`.
2. `dotnet build` and the tests, with the commands in `nhsn/.claude/standards/bff/verification.md`. If a check could not run, say so and say why. A restore failure (no network, or a stale private source in the machine's own NuGet config) means the checks could not run; there is no private feed to fall back on. Integration tests need Docker. Do not claim a check passed that you did not run.
3. Answer in the report:
   * NB1: what did you search for, and where? What did you reuse? What did you create, and why did nothing existing fit?
   * NB8: what did you remove, and did you delete everything only it used?
   * Would a reader comparing two services or endpoints find a block you wrote pasted into both (NB2)?
   * NB10: did you change anything outside the feature? If so, where, and is it in Open Items?

---

# Important Behavior

* Say what you assumed and what you did not check.
* If an existing rule cannot be followed for a good reason, say so in Open Items instead of working around it.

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

Short list of the standards that shaped the code (layer, port and adapter, facility scoping, write lock, status codes, settings and config keys added, migration added, localization keys added, tests added).

## 3. Reuse check

```text
Searched (where, for what):
Reused:
Created, and why nothing existing fit:
Removed, and what only it used (NB8):
```

## 4. Done check

```text
node scripts/skill-check.mjs (paste the table; each finding fixed or listed in Open Items):
dotnet build:
Unit tests:
Integration tests (Docker):
Manual endpoint check:
```

State what passed, what failed and what was not run.

## 5. Standards files read

List the files from `nhsn/.claude/standards/bff/` that you read before writing.

## 6. Open Items

Assumptions, missing Link or LinkSdk operations, standards you could not follow, violations you noticed but did not fix, and anything left undone.
