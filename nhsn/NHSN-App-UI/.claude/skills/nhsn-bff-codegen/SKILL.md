---
name: nhsn-bff-codegen
description: Conventions for generating backend code in nhsn/NHSN-App-BFF - build order, calling Link microservices (I*Gateway ports, Infrastructure/Link adapters over LinkSdk, raw clients, LinkResponseHandler, LinkServiceException), minimal-API endpoints, application services and models, configuration and DI, EF Core persistence and migrations, exceptions and ProblemDetails, logging, JWT authentication and facility authorization, security, unit and integration tests, and the PR workflow. Use for any feature, fix or refactor in nhsn/NHSN-App-BFF; for reviews use nhsn-bff-review, which applies these standards. Not for other DotNet/ services.
---

# NHSN BFF Code Generation Skill

## Purpose

Generate production code for `nhsn/NHSN-App-BFF` that already follows the BFF's architecture, boundaries and conventions, so a reviewer has nothing structural to correct.

The BFF is the backend for the embedded NHSNLink UI (`nhsn/NHSN-App-UI-New`). It does three things:
- authenticates the NHSN user from a JWT;
- keeps a small amount of its own state in SQL Server;
- **orchestrates Link microservices** (Tenant, DataAcquisition, Normalization, Report, Validation, QueryDispatch, Census, MeasureEval, Terminology) through LinkSdk.

Write code that reads like the surrounding code: match its naming, comment density and idiom.

Paths are relative to `nhsn/NHSN-App-BFF/` unless they start with `DotNet/`, `Tests/` or `/`.

---

# Precedence: This Skill Over Existing Code

"Find the nearest feature and copy its shape" applies to naming, structure and idiom. It does not apply to known drift. Parts of the existing code break this skill's rules.

* Where existing code breaks a rule here, follow this skill. Do not copy the violation.
* Do not fix known drift in a PR about something else. Fix it only when you are already changing that code, and mention it in Open Items.

## Known Drift (Don't Copy)

This list can go out of date. Before relying on an item, check the file it names. If an item is already fixed, say so in Open Items. Do not treat the list as complete.

1. **Some Application services skip the gateway layer.** `HslocMappingService`, `EncounterMappingService` and `ReferenceDataService` inject LinkSdk `I*ServiceClient`s directly and import `Infrastructure.Link` to use `LinkResponseHandler`. New services go through a port (D1).
2. **An endpoint injects a gateway directly.** `ReportingPlanEndpoints` calls `IReportingPlanGateway` with no service in between.
3. **`FacilityAdministrationEndpoints` is an outlier.** It takes `{facilityId}` from the route, catches `InvalidOperationException` and returns `400 { message = ex.Message }` (sending an internal message to the client), uses the generic `"NHSN App BFF"` tag, and has no `WithOpenApi` or `ProducesProblem`.
4. **Error bodies use mixed shapes.** Some endpoints return `Results.BadRequest(new { message })` (Onboarding, Localization, Documents), while the exception handlers and `ReportsEndpoints` return ProblemDetails or ValidationProblem (D5).
5. **One route is outside the base path.** `LocalizationEndpoints` is mapped at `/api/localization`; every other route is under `/api/nhsn-app-bff/...`.
6. **`Paged<T>` doesn't match the repo's REST guidance.** The BFF uses `{ items, page, pageSize, totalCount }`, while `AGENTS.md` specifies `{ records, metadata }`. The UI depends on the BFF shape, so keep it within the BFF (D4).
7. **FACADMIN is enforced in only one place.** All endpoints require only `AuthenticatedUser`; `IsFacilityAdmin` is checked only in `FacilityAdministrationService` (D2).
8. **Application services use the DbContext directly.** This is the established BFF pattern; keep it and don't introduce repositories.
9. **BFF test coverage is incomplete (D3).** Tests live under `DotNet/ServiceTests/`. Check what exists for the area you change before assuming none, and check whether the BFF exposes what endpoint tests need (`public partial class Program`, `InternalsVisibleTo`).
10. **Startup validation checks only two service URLs.** `ValidateConfiguration` checks only the Tenant and DataAcquisition URLs, so other missing URLs fail on first use rather than at startup (D6).

The decisions D1 to D6 named above are in `references/team-decisions.skill.md`.

---

# Execution Model

When this skill is invoked:

1. Read the files you will touch and the nearest existing feature of the same kind (see Files to Copy in `references/architecture-layers.skill.md`).
2. Do the Reuse check (below) before you write anything.
3. Read the reference files for the areas you touch (Reading map). Read them before you write, not after.
4. Identify which layer the new code belongs to. Check whether LinkSdk already has the operation (`DotNet/LinkSdk/Clients/Interfaces/`).
5. Write the smallest change that solves the request, in the Build Order (`references/architecture-layers.skill.md`).
6. Add or update the tests for what you wrote (NB9).
7. Run the Done check.
8. Report with the Final Output: the Reuse check, the Done check results and the reference files you read.

Do not refactor unrelated code. Do not add features that were not requested.

---

# Non-negotiables

These rules were broken most often in earlier work. They always apply, and each one has a number so the Done check and the review skill can point at it. `node scripts/skill-check.mjs` (run from `nhsn/NHSN-App-BFF`) checks the ones a command can check. It judges only the lines you added. Each rule comes from the existing text named in its row, or is marked new.

| # | Rule | How it is checked |
|---|---|---|
| NB1 | **Reuse before creating.** Before you write a service, port, mapper, model, constant, rule or helper, search for one that already does the job and use it. If one almost fits, extend it for every caller. (From the old Execution Model: "Reuse before creating".) | Reuse check, in your report |
| NB2 | **Extract on the second use.** If the code you are about to write is a block of about 10 lines or more that already exists in another file (or twice in this one), extract it and use it from both places. Never paste it. (From Important Behavior: "without a second use".) | `skill-check` NB2 |
| NB3 | **Endpoints inject only an Application service plus the token.** Never a gateway or `NhsnAppDbContext`. (`references/endpoints.skill.md`, Handlers.) | NB3 |
| NB4 | **The response boundary stays in `Infrastructure/Link`.** No `LinkServiceException`, `StatusCode` or `IsSuccessStatusCode` outside `Infrastructure/Link`. The only other places are the exception handlers in `Infrastructure/Errors` and the per-section import helper. (`references/link-gateways.skill.md`, Adapter.) | NB4 |
| NB5 | **No LinkSdk or `Infrastructure.Link` import outside `Infrastructure/Link`.** The one exception is the registration call in `Program.cs`. (`references/architecture-layers.skill.md`, Rules.) | NB5 |
| NB6 | **One rule, one place.** Caps, ranges and regexes come from `FieldValidationRules`. Never add a second regex, parser or constant for the same thing, and never parse downstream error bodies yourself (`LinkResponseHandler.ProblemDetail`). (`references/services-models.skill.md`, Validation.) | NB2 and the Reuse check |
| NB7 | **Delete, never comment out.** Git keeps the history. (`references/comments-pull-requests.skill.md`, Comments.) | NB7 |
| NB8 | **Remove what you orphan.** When you delete or replace something, delete what only it used (Removal checklist). New rule. | Removal checklist, in your report |
| NB9 | **Tests ship with the code.** New or changed logic in `Application/` or `Infrastructure/` comes with its test in `DotNet/ServiceTests/UnitTests/NhsnAppBff/` in the same change. If you think none is needed, say why in Open Items. (`references/testing.skill.md`, Required Tests 7.) | NB9 (flags a new file with a method body, or added methods and branches, when no test file that names the class was added or changed in the same change; it does not check what the test covers) |
| NB10 | **No unrelated edits.** Do not change constants or behaviour outside the feature. If you must, say so in Open Items. (From the old Execution Model and Precedence.) | By reading the diff |
| NB11 | **Files stay small, but readability wins.** A new `.cs` file stays under about 400 lines. A file already over 400 may take a small addition (about 30 lines) that belongs with the method you are changing; do not move a few lines to another file just to keep the count flat. A bigger addition that is a self-contained unit goes in a new class next to it. Splitting an existing large file is its own refactor, never part of a fix. New rule. | NB11 (informational: flags a new file over 400, or an existing one that grew by more than about 30 lines) |
| NB12 | **Async hygiene.** No `.Result`, `.Wait()`, `GetAwaiter().GetResult()` or `async void`, and no `CancellationToken.None` while a token is in scope. (`references/cancellation.skill.md`.) | NB12 (flags `.Result` only on a Task, and `CancellationToken.None` only when a token is in scope; other cases by reading) |
| NB13 | **Errors are ProblemDetails.** No `new { message }` bodies, and no `ex.Message` returned to the client. (`references/errors-logging.skill.md`, What May Reach the Browser, and D5.) | NB13 |
| NB14 | **Strings and magic values live in named constants, by area.** A field name, route segment, header or claim name, error key, option value, format string or limit that code uses is defined once in a static constants class and referenced everywhere. Never declare it as a `private const string` (or a literal) inside a service, endpoint, handler, mapper or gateway, and never repeat the literal. Each area has its own constants file next to the code it serves, grouped by category (names, error codes, options, limits), for example `<Area>Constants.cs` or the area's existing one (`OnboardingTaskErrorCodes.cs`, `NhsnAppConstants.cs`). A value used by more than one area goes in a shared constants class, not copied into each. Check for an existing constant first (NB1). Types, request and response models and enums stay in their own files, not above the code that uses them. Reuse the shared helper instead of rewriting a check: an enum-typed request body field is guarded with `TaskValidation.ThrowInvalidOptionException(task, <Constant>, value)` before the write lock (the JSON enum converter binds numbers, so `{"answer": 7}` would otherwise be stored). | By reading the diff |
| NB15 | **Comments describe declarations, not working code.** Put comments only on the description of a class, interface, endpoint, method, property or constant group, saying what it is for and why. Write no comments inside a method body or between statements. (`references/comments-pull-requests.skill.md`, Comments.) New rule. | By reading the diff |

---

# Reuse check

Do this before you write any new service, port, mapper, model, constant, rule or helper. Search the code, and read what you find:

```bash
git grep -n --untracked -i "<name or idea>" -- .
```

Look in these places:

* `Application/Interfaces/` and `Application/Services/`: an existing port or service that already does it. Two services doing the same thing is one too many.
* `Application/Services/Onboarding/FieldValidationRules.cs`: caps, ranges and patterns.
* `Infrastructure/Link/`: the gateways, mappers and `LinkResponseHandler`.
* `Infrastructure/Errors/` and `Domain/Exceptions/`: an exception and handler for the failure you are about to model.
* `Application/Models/`: a model the UI already receives.
* Existing mappers and helpers next to the code you are changing. If two places already do what you are about to do, extract it first (NB2).

Report what you found in the Final Output. "Searched, found nothing" without saying where is not a Reuse check.

---

# Removal checklist

When your change deletes or replaces an endpoint, service, port or feature, find what only it used and delete that in the same change:

1. The endpoint class, its `AddTransient<IApi, ...>()` registration and its OpenAPI tag.
2. The service and interface, and their DI registration in `Program.cs` or `LinkGatewayRegistration`.
3. Models, enums and wire types that nothing else uses (the UI may still read them: check `nhsn/NHSN-App-UI-New/src/core/api/contracts.ts` first).
4. Settings classes, and their keys in `appsettings*.json` and `/app-config.yaml`.
5. Entities, configurations and the `DbSet`, with a new migration (never edit a merged one).
6. Localization keys in every locale folder.
7. Tests, fakes and test fixtures.
8. Statements in `nhsn/NHSN-App-BFF/README.md` that describe it.

Run `git grep -n --untracked "<name>" -- .` for each name you removed. Anything still referenced stays. Anything unreferenced goes. Do not leave code behind as a comment (NB7).

---

# Reading map

Read the reference file for each area you touch before you write. Most changes touch at least three. When in doubt, read it.

| You are working on | Read |
|---|---|
| Which layer code belongs in, the request flow, Files to Copy, Build Order, UI contract safety | `references/architecture-layers.skill.md` |
| Calling a Link service: ports, adapters, raw clients, mappers, wire types, paging | `references/link-gateways.skill.md` |
| Routes, route metadata, handlers, status codes, paging, uploads and downloads | `references/endpoints.skill.md` |
| Application services, facility scoping, onboarding writes, validation, capability flags, models | `references/services-models.skill.md` |
| Settings classes, `appsettings*.json`, `/app-config.yaml`, lifetimes | `references/configuration-di.skill.md` |
| Entities, queries, JSON columns, the write lock, migrations, seeding | `references/persistence.skill.md` |
| Exceptions, handlers, status mapping, logging | `references/errors-logging.skill.md` |
| JWT, identity, facility context, authorization, secrets, input safety, CORS | `references/auth-security.skill.md` |
| `CancellationToken`, async code | `references/cancellation.skill.md` |
| Tests | `references/testing.skill.md` |
| Comments, pull request titles and descriptions | `references/comments-pull-requests.skill.md` |
| Running the build and tests, the Pre-PR Checklist | `references/verification.skill.md` |
| The open team decisions D1 to D6 | `references/team-decisions.skill.md` |

Section names mentioned inside a reference file may live in another reference file. Use this table to find them.

---

# Project Facts

* .NET 8 minimal APIs, EF Core on SQL Server, Serilog, LinkSdk.
* Layers: `Presentation/Endpoints`, `Application/{Interfaces,Services,Models}`, `Domain/{Entities,Enums,Exceptions}`, `Infrastructure/{Link,Errors,Concurrency}`, `Persistence/`, `Settings/`, `Localization/`.
* Served under `/api/nhsn-app-bff`, dev port 8079.
* Namespace: `LantanaGroup.Link.Nhsn.App.Bff.<Layer>.<Area>.<Feature>`.
* JSON is camelCase and enums serialize by name (`JsonStringEnumConverter`), both set globally in `Program.cs`.
* Link calls use the system token, never the user's JWT.
* Explicit constructors assigning `private readonly` fields; no null guards (nullable reference types and DI cover it); no MediatR; no FluentValidation.
* `///` XML docs on ports (interfaces); a short `//` description above a class, method, endpoint or constant group saying *why*. No comments inside method bodies (NB15).
* User-facing copy is JSON namespaces under `Localization/<locale>/`, served at runtime by `LocalizationEndpoints`.
* Tests use xUnit, Moq and FluentAssertions.

---

# Done check

Run this before the Final Output, and paste the results into the report.

1. `node scripts/skill-check.mjs` from `nhsn/NHSN-App-BFF`. Every finding is fixed, or listed in Open Items with the reason. To check a whole branch, add `--base <ref>`.
2. `dotnet build` and the unit tests (and the integration tests when you changed persistence or the write lock), with the commands in `references/verification.skill.md`. If a check could not run, say so plainly and say why. A `401` on restore means the machine is not authenticated to the private `Shared_BOTW_Feed` NuGet feed; integration tests need Docker. Do not claim a check passed that you did not run.
3. Answer these in the report:
   * NB1: What did you search for, and where? What did you reuse? What did you create, and why did nothing existing fit?
   * NB8: What did you remove, and did you delete everything only it used?
   * Would a reader comparing two services or endpoints find a block you wrote pasted into both?
   * NB10: Did you change anything outside the feature (a constant, a default, behaviour)? If so, where, and is it in Open Items?

---

# Important Behavior

Most rules above already say what to do. These are not stated elsewhere:

* Do not add abstractions, wrappers, base classes or generic helpers without a second use.
* Do not add a NuGet package without asking.
* Do not invent a Link endpoint. If LinkSdk or the Link service lacks it, say so.
* Keep changes small and reviewable, and say what you assumed and what you did not check.
* At the second use of a block of about 10 lines or more, extract it (NB2). Do not paste it.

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

Short list of the project rules that shaped the code (layer, port and adapter, facility scoping, write lock, status codes, settings and config keys added, migration added, localization keys added, tests added).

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

## 5. Reference files read

List the files from `references/` that you read before writing.

## 6. Open Items

Assumptions, missing Link or LinkSdk operations, open team decisions touched, known drift noticed, and anything left undone.
