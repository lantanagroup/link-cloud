---
name: nhsn-bff-review
description: Review C# and .NET changes in nhsn/NHSN-App-BFF for correctness, security and sensitive data, facility scoping and authorization, the Link gateway boundary, endpoint conventions, UI contract safety, persistence and migrations, error handling, logging, configuration, cancellation and tests, and report evidence-backed findings with severity. Use when asked to review a diff, PR, branch or set of files in the NHSN BFF, or to check backend code against the BFF's standards before merging. Not for other DotNet/ services.
---

# NHSN BFF Review Skill

## Scope

Review changes to `nhsn/NHSN-App-BFF` against:

* the `nhsn-bff-codegen` skill (the standards; read its Non-negotiables NB1 to NB13 first, and the `references/*.skill.md` files for the areas the change touches. It wins over this file where they differ),
* the code already in the repository,
* the UI that consumes the BFF (`nhsn/NHSN-App-UI-New/src/core/api/contracts.ts`), for contract changes.

Review from the perspective of correctness, security and sensitive data, facility isolation, architecture and boundaries, UI contract safety, data integrity, maintainability, testability, performance and long-term technical debt.

The goal is to catch problems before they merge, and to avoid noise that wastes the author's time.

Paths are relative to `nhsn/NHSN-App-BFF/` unless they start with `DotNet/`, `Tests/`, `nhsn/` or `/`.

---

# Execution Model

When this skill is invoked:

1. Determine the scope: the current diff, a PR number, a branch, or named files.
2. Read the Non-negotiables (NB1 to NB13) in the `nhsn-bff-codegen` skill, and its `references/*.skill.md` files for the areas the change touches (its Reading map says which).
3. Inspect the changed files first.
4. Trace dependencies into related files where necessary: the endpoint ↔ service ↔ port ↔ adapter chain, `Program.cs` and `LinkGatewayRegistration` registrations, the exception handler for a new exception, the migration snapshot, `/app-config.yaml`, and the UI's `contracts.ts` for a changed response.
5. Run the automated checks (including `skill-check`) and read their output. The `skill-check` table goes at the top of the review.
6. Identify violations and defects.
7. Verify each finding against the code before reporting it.
8. Provide actionable review comments, preferring minimal, targeted corrections over rewrites.

Do not assume that every difference from your preference is a problem.

---

# Getting the Scope

```bash
git status --short -- nhsn/NHSN-App-BFF
git diff --stat
git diff <base>...HEAD -- nhsn/NHSN-App-BFF app-config.yaml DotNet/LinkSdk DotNet/ServiceTests
```

For staged-but-uncommitted work use `git diff --cached`. For a PR, use `gh pr diff <number>` and `gh pr view <number>`. The base branch is `dev`.

Include changes outside the BFF folder that belong to the change: `/app-config.yaml`, `DotNet/LinkSdk` (when a Link controller changed), `DotNet/ServiceTests/**/NhsnAppBff/`, and the UI's `contracts.ts`.

If the scope is not clear, ask once. If the change is very large, review by area and say which areas were covered.

---

# Existing Violations vs New Ones

The codegen skill lists Known Drift (it can be out of date, so verify each item in the code before flagging or excusing it): gateway bypasses in `HslocMappingService`, `EncounterMappingService` and `ReferenceDataService`; `ReportingPlanEndpoints` injecting a gateway; `FacilityAdministrationEndpoints` taking `{facilityId}` and returning `400 { message }`; mixed error-body shapes; `/api/localization`; `Paged<T>`; FACADMIN in one place; incomplete tests; partial `ValidateConfiguration`. Apply the same precedence the codegen skill does:

* A violation on lines the change did not touch is not a finding. Mention it under Recommended Follow-ups only if it affects the change.
* New code that copies a known-drift pattern is a finding.
* A PR that fixes known drift unrelated to its purpose is a finding (LOW): it should be split out.
* A change that fixes drift in code it was already changing is fine; note it under Positive Observations.
* Behavior that follows an Open Team Decision's interim rule (D1–D6, in `references/team-decisions.skill.md` of the codegen skill) is not a finding.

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

* `dotnet restore` returns 401 until the machine is authenticated to the `Shared_BOTW_Feed` Azure Artifacts feed (see `DEVELOPMENT.md`). If it does, say the checks could not run.
* A build error or failing test is a finding in itself. Report it with the output.
* New compiler warnings in changed files (nullable warnings especially) are findings.
* Never claim a check passed if it was not run.

---

# Mechanical findings (NB-rules)

`skill-check` checks the codegen skill's Non-negotiables on the lines the change added. Put its table at the top of the review. Each finding it prints is a review finding, unless the author listed it in Open Items with a reason you accept. Verify it in the code first (see Important Review Behavior). It reads C# only and skips migrations, designer and snapshot files.

| Rule | Finding | Severity |
|---|---|---|
| NB5 | LinkSdk or `Infrastructure.Link` imported outside `Infrastructure/Link` (BLOCKER in a new file or service; HIGH when it extends a known-drift file the change was already editing) | BLOCKER |
| NB3 | An endpoint takes a gateway or `NhsnAppDbContext` | HIGH |
| NB4 | `LinkServiceException`, `StatusCode` or `IsSuccessStatusCode` outside `Infrastructure/Link` (the import helper's `catch` is the one accepted use) | HIGH |
| NB9 | Logic added in `Application/` or `Infrastructure/` (a new file with a method body, or added methods and branches) with no test file naming its class added or changed in the same change, and no reason in Open Items. The check only sees that such a test file changed; read the test to see whether it covers the new logic | HIGH |
| NB12 | `.Wait()`, `GetAwaiter().GetResult()`, `async void`, `.Result` on a Task, or `CancellationToken.None` with a token in scope (the check only sees a token within about 25 lines above the line; read the method for the rest) | HIGH |
| NB2 | A copied block of about 10 lines or more | MEDIUM |
| NB6 | A second regex, parser or constant for something `FieldValidationRules` or `LinkResponseHandler` already owns | MEDIUM |
| NB7 | Commented-out code added | MEDIUM |
| NB11 | A new file over about 400 lines, or an existing large file that grew by more than about 30 lines. Smaller additions that belong with the method are fine; do not ask for lines to be moved only to keep the count flat | LOW |
| NB13 | A `new { message }` body or `ex.Message` returned to the client (BLOCKER when the text carries a downstream body, URL or internal detail; see Error Handling) | MEDIUM |

Where this table differs from the Review Comment Format severities: the Link boundary break in NB5 is BLOCKER as that list already says; NB9 is HIGH here (it is MEDIUM for "missing tests for real behavior" in general) because the author could have listed a reason and did not; NB3, NB4 and NB12 are HIGH because each leaks a boundary or can hang a request; NB6 is a read-the-code rule that `skill-check` does not run, and is listed because it is the same kind of finding as NB2.

Rules no command can check, so read for them:

* NB1: read the author's Reuse check. If the change creates a service, port, mapper, model, constant or helper that already exists, name the existing one with its path.
* NB6: look for a cap, range, pattern or downstream-error parser that duplicates `FieldValidationRules` or `LinkResponseHandler.ProblemDetail`.
* NB14: look for a `private const string`, or a literal repeated at more than one site, for a field name, route segment, header or claim name, error key, option value, format string or limit inside a service, endpoint, handler, mapper or gateway. It belongs in the area's constants class. A value that more than one area uses belongs in a shared constants class, and a name already defined in another area's constants is a duplicate. Types and models declared above the code that uses them are a finding too. MEDIUM.
* Enum request fields: for each new enum-typed request body property (for example `CensusReviewRequest.Answer`), check that the service calls `TaskValidation.ThrowInvalidOptionException` with a constant field name, after the FACADMIN check and before the write lock. A missing check, or an inline `Enum.IsDefined` copy, is a finding. MEDIUM (HIGH when the unchecked value is stored or written to Link).
* NB15: look for comments inside a method body or between statements. Comments belong only on the description of a class, interface, endpoint, method, property or constant group. LOW, or MEDIUM when the same pattern repeats through the change.
* NB8: read the author's removal list. If the change deletes or replaces something, search for what only it used (DI registrations, settings keys, `app-config.yaml` keys, models, tests, README lines) and report each leftover.
* NB10: read the diff for constants, defaults or behaviour changed outside the feature. It is a LOW finding (see Existing Violations vs New Ones) unless the change alters behaviour the UI or Link depends on.

Reuse findings carry counts, for example: "3 copies of the If-Match read and ValidationProblem block (`OnboardingTasksEndpoints.cs:122`, `:148`, `:179`) and no shared helper". Quote the existing thing that should have been used, with its path. Refer to a rule by its number (NB3) instead of restating it.

---

# Review Priority

Review in this order:

1. Security and sensitive data
2. Facility scoping and authorization
3. Correctness (including concurrency and cancellation)
4. Architecture and the Link boundary
5. UI contract safety
6. Persistence and migrations
7. Error handling
8. Endpoint conventions
9. Configuration and DI
10. Logging
11. Testing
12. Maintainability and performance
13. Style, consistency and comments

---

# Security and Sensitive Data

Check for:

* Credentials the user enters (SFTP username and password, any secret) written to the draft, a BFF table, a log, telemetry or a response. Responses expose only `hasCredentials`. Any of these is a BLOCKER.
* Secrets in `appsettings*.json` or source. In `/app-config.yaml` a secret must be `sensitive: true` with no `defaultValue`.
* The user's NHSN JWT forwarded to Link, or an Authorization header built by hand. Link calls use the system token.
* Changes to JWT validation in `Program.cs`: a new authentication scheme, a widened `ValidAlgorithms`, issuer or lifetime validation disabled, tokens accepted from a query string or cookie, `RequireHttpsMetadata` relaxed.
* `Authentication:AllowAnonymous` or `CORS:AllowAllOrigins` enabled for a deployed environment; a CORS policy added per endpoint.
* JWTs, MRNs, patient names or identifiers, or raw request or response bodies in logs.
* String query and route parameters reaching business logic or a log without `HtmlInputSanitizer.Sanitize()` / `SanitizeAndRemove()`.
* Uploads parsed before the file's presence, extension, content type and size are checked; cell content trusted as formulas or paths.
* Files served from a path built from client input, or names that allow `..` or a path separator, instead of an allow-list.
* Client input in raw SQL, or any new raw SQL other than the existing parameterized write lock.
* Sequential ids newly exposed to clients where a UUID would avoid enumeration.

---

# Facility Scoping and Authorization

Check for:

* A facility-scoped service method whose first line is not `var facilityId = _userContext.RequireFacilityId();`. A method that reads or writes another facility's data is a BLOCKER.
* A facility id accepted from a route, query or body and used without comparing it to the token's facility (`OrdinalIgnoreCase`) and refusing a mismatch.
* `{facilityId}` in a new route.
* A route group without `.RequireAuthorization("AuthenticatedUser")`, or `AllowAnonymous` on a facility-scoped route.
* Identity or claims read anywhere but `INhsnUserContext` (`HttpContext.User`, `ClaimsPrincipal` in a service), or claim type names hard-coded instead of coming from `NhsnJwtSettings`.
* `NhsnUserContext` reading or writing the database.
* A new route that **changes** facility configuration without an `IsFacilityAdmin` check returning 403 (interim rule for D2). A new authorization policy or middleware added for FACADMIN is also a finding; that is the D2 decision.
* Authorization that relies on the UI hiding a screen.

---

# Correctness

Check for:

* Logic errors, off-by-one, wrong comparisons, inverted conditions, string comparisons without the intended `StringComparison`.
* Unhandled `null` where nullable reference types allow it; a 404 from Link treated as an error where "absent" (`Optional`) is meant, or the reverse.
* A Link write that rebuilds the object from scratch instead of fetch → overlay → create/update, dropping fields Link owns (for example Tenant's `scheduledReports`). This is a HIGH finding even when the current UI never sends those fields.
* A write that is not idempotent, so a retry after a failed commit duplicates data.
* Link searches that assume one page holds everything instead of paging until a short page.
* `async void`, `.Result`, `.Wait()` or `GetAwaiter().GetResult()` on a request path.

## Onboarding Writes and Concurrency

* A write that touches a section other than the one owned by `draft.CurrentStepId` before the transition.
* Several DB or gateway calls in one save outside `IFacilityWriteLock`, or a path inside the lock that returns without `CommitAsync` when it should commit, or commits on a failure path.
* A save that echoes the request instead of reading back through the read service.
* A new lock, semaphore or `lock` statement instead of reusing `IFacilityWriteLock`.
* `LinkServiceException` caught anywhere but the per-section import helper.

## Cancellation

* An async method reachable from an endpoint without a `CancellationToken` parameter, or one that doesn't forward it to LinkSdk, EF async calls, streams or `Task.Delay`.
* `CancellationToken.None` or `default` passed while a token is in scope.
* A timeout-only `CancellationTokenSource` not linked to the caller's token.

---

# Architecture and the Link Boundary

Check for:

* A file outside `Infrastructure/Link/` importing `LantanaGroup.Link.Sdk` or `Infrastructure.Link`. In a new service this is a BLOCKER-level boundary break (HIGH if it extends an existing drift file the change was already editing).
* A port signature using `LinkApiResponse`, LinkSdk models or `LantanaGroup.Link.Shared.Application.Models.*` types.
* `IsSuccessStatusCode` or `StatusCode` read outside `Infrastructure/Link`.
* A response not passed through exactly one `LinkResponseHandler` call with `nameof(<PublicMethod>)`, or the wrong call for the situation (`Require` where 404 means absent; `EnsureSuccess` where the body is used).
* Downstream error bodies parsed by hand instead of `LinkResponseHandler.ProblemDetail(rawBody)`.
* A raw client written for an operation LinkSdk already has, or written instead of updating LinkSdk when the PR also changes the Link controller.
* A raw client that uses `new HttpClient()` or `IHttpClientFactory`, isn't based on `LinkApiClientBase`, or isn't a singleton.
* Wire types that aren't `internal`, lack explicit `[JsonPropertyName]`, or map secrets back out in `ToDomain`; mappers that do I/O.
* Polly, retries, circuit breakers or response caching added inside a gateway.
* An endpoint injecting a gateway, `NhsnAppDbContext` or anything from Infrastructure or Persistence.
* A handler with business logic, more than one service call, or `try/catch`.
* MediatR, command handler base classes, one-class-per-operation types, FluentValidation, generic repositories or a unit of work.
* A service-to-service dependency cycle.
* Abstractions, wrappers or helpers with a single use.
* A new NuGet package added without discussion.

---

# UI Contract Safety

The UI's `nhsn-link.js` is cached by browsers independently of BFF releases. Check for:

* A response property renamed or removed, or its type changed. Compare with `nhsn/NHSN-App-UI-New/src/core/api/contracts.ts`. HIGH unless the PR ships the matching UI change and says so.
* An enum member in `Domain/Enums/` renamed, removed or reordered.
* Serialization overridden for one DTO (camelCase or `JsonStringEnumConverter`).
* A route, verb or status code the UI calls changed without a matching UI change.
* A list endpoint returning 204 or `null` instead of 200 with an empty list.
* `Paged<T>` mixed with the `records` + `metadata` shape.
* Models that aren't sealed records (or sealed classes) with `required`/`init`, collections that aren't `IReadOnlyList<T>`, or nullability that doesn't reflect what the UI needs.
* A new localization namespace not added to both the BFF allow-list and the UI's namespace configuration, or keys added to one locale folder only.

---

# Persistence and Migrations

Check for:

* Link-owned data (facility, FHIR, census, mapping, report) copied or cached into BFF tables; authorization state or secrets persisted.
* An entity with EF attributes, a missing `IEntityTypeConfiguration`, a string without `HasMaxLength`, a non-nullable column without `IsRequired()`, or an index without a comment saying why.
* Get-or-create without a unique index protecting it.
* Read-only queries without `.AsNoTracking()`; `First…` where uniqueness is guaranteed and `Single…` was meant; filtering in memory after `ToListAsync`; EF async calls without the token.
* Writes that don't stamp `UpdatedOn = DateTime.UtcNow` and `UpdatedBy`; local time anywhere.
* A JSON-document column without `SchemaVersion`, written at a version other than `CurrentVersion`, or read in a way that throws on malformed JSON instead of logging a `Warning` and returning a default.
* A model change without a migration; a migration without a working `Down`; the `.Designer.cs` or `NhsnAppDbContextModelSnapshot.cs` missing from the diff; an already-merged migration edited or deleted (BLOCKER).
* A column added to an existing table that is non-nullable with no default.
* Seed code that isn't idempotent or overwrites rows users may have changed.
* New raw SQL, stored procedures, triggers or views.

---

# Error Handling

Check for:

* `try/catch` in an endpoint or service that turns an exception into a status code.
* `InvalidOperationException`, `ArgumentException` or `Exception` thrown for something a client or downstream service can cause.
* A new failure mode without a typed exception in `Domain/Exceptions/` and an `IExceptionHandler` in `Infrastructure/Errors/`.
* A handler not registered, or registered after `LinkServiceExceptionHandler`.
* A Link failure surfaced as 500 instead of 502; lock contention not 409.
* Downstream bodies, URLs, stack traces, connection strings, file paths or configuration values in a ProblemDetails `Title`, `Detail` or `Extensions` (BLOCKER).
* `ex.Message` returned to the client, or new `new { message }` error bodies instead of ProblemDetails (D5).
* `ProblemDetails:IncludeExceptionDetails` enabled outside local development.
* Swallowed exceptions (empty `catch`, or a catch that only logs and continues where the caller needs to know).

---

# Endpoint Conventions

Check for:

* Routes not under `/api/nhsn-app-bff`, not plural, lowercase and hyphenated, or with `/v1`.
* `WithTags` missing, generic (`"NHSN App BFF"`) or shared across endpoint classes.
* A route without `WithName` (unique, `<Verb><Resource>`), `Produces<T>` for each success shape, `ProducesProblem(401)`, `ProducesValidationProblem()` when it validates, `ProducesProblem(404/409/502)` when those can happen, or `WithOpenApi` with a `Summary`.
* A `Description` missing where a caller could get the semantics wrong (replace vs append, status always Pending).
* Status codes that don't follow the Status Codes table in `references/endpoints.skill.md` of the codegen skill (PUT → 202, created → 201 with a location, DELETE → 204, list → 200, status-enum `switch` ending with `_ => Results.Problem(statusCode: 500)`).
* Validation errors not keyed by camelCase field name, or caps and patterns redefined locally instead of using `FieldValidationRules` or an endpoint `private const`.
* Paging not clamped (`page < 1 ? 1 : page`, `Math.Clamp(pageSize, 1, 100)`).
* The endpoint class not registered with `AddTransient<IApi, …>()`.

---

# Configuration and DI

Check for:

* A settings class without `SectionName`, or defaults without a comment saying why.
* `IOptionsSnapshot`/`IOptionsMonitor` or repeated `.Value` reads where `IOptions<T>` read once in the constructor is the pattern.
* A key with no working default in `appsettings.json`, or a required key missing from `ValidateConfiguration` or from `/app-config.yaml` under `NHSNAppBFF` with `required` stated.
* A Link service called for the first time without its `ServiceRegistry` URL in `appsettings*.json` and `ValidateConfiguration` (D6).
* A wrong lifetime: a singleton depending on something scoped (captive dependency, HIGH), a scoped service registered as singleton, or an endpoint class not transient.
* Registration outside `Program.cs` / `LinkGatewayRegistration`, assembly scanning, or per-feature registration extension methods.
* A capability flag whose adapter returns fake data when the flag is off. A flag controls what the UI offers, never whether the data is real.

---

# Logging

Check for:

* String interpolation or concatenation in a log call instead of a message template with named properties.
* A facility-scoped event without `{FacilityId}`.
* `LogError(ex.Message)` instead of passing the exception first.
* User-supplied strings logged without `HtmlInputSanitizer.SanitizeAndRemove`.
* `Information` inside a per-row, per-patient or per-resource loop (should be `Debug`).
* A failure logged in the gateway and again by `LinkServiceExceptionHandler`, or logged at several layers.
* New Serilog sinks, enrichers or `LoggerConfiguration` added for one feature.

---

# Testing

Tests live in `DotNet/ServiceTests/UnitTests/NhsnAppBff/` and `DotNet/ServiceTests/IntegrationTests/NhsnAppBff/` (D3). Check whether the change has tests for:

* Each new `if`/`switch` branch, and a regression test for each bug fix.
* A new or changed gateway: 2xx, 404, 4xx/5xx and empty-body responses, and that read-modify-write keeps fields Link owns.
* A new or changed mapper: `ToDomain`, `ToPayload`, `ForCreate`, `Overlay`.
* A new exception handler: returns `false` for other exceptions, correct status and ProblemDetails, no downstream body.
* A service write: called with the token's facility, step scoping, `CommitAsync` called only on success, read-back returned.
* New `FieldValidationRules`: boundary values and regex cases.
* New persistence: the mapping and index against SQL Server through Testcontainers, and the migration applying from empty.

Flag tests that:

* Use MSTest or NUnit, lack a `[Trait("Category", …)]`, or don't follow `Method_Condition_Expected`.
* Make network calls or use a real database in a unit test.
* Use SQLite in place of SQL Server for persistence or lock behavior.
* Mock the authentication handler in endpoint tests instead of signing ES256 tokens with a test certificate.
* Make `internal` types public for testing instead of using `InternalsVisibleTo("ServiceTests")`.
* Only restate the implementation.

Recommend tests where they give meaningful protection. Do not demand tests for trivial details.

---

# Maintainability and Performance

Look for actual or likely issues:

* A service that grows a second feature area instead of a new service.
* Link calls made in a loop where one call or a page of results would do; sequential independent calls that could run together (outside the write lock).
* N+1 EF queries, missing projections on list views, unbounded result sets.
* Large uploads or downloads buffered fully in memory without need.
* Long work inside the write lock that doesn't need to be there.

Do not recommend caching, parallelism or micro-optimizations without evidence.

---

# Comments and Style

Flag, at LOW severity unless the comment is misleading:

* A port method without `/// <summary>`, or without `<remarks>` where idempotency, concurrency or surprising Link behavior matters.
* A new adapter, service, endpoint class, settings class or exception handler without its `//` header saying why.
* Comments that restate the code, commented-out code, or `TODO` without a ticket.
* A comment the change made wrong.
* Primary constructors or `ArgumentNullException` guards in new BFF classes (the house style is explicit constructors with `private readonly` fields and no null guards).

* A comment inside a method body or between statements (NB15). Comments belong on the description of a class, interface, endpoint, method, property or constant group.

Do not flag a short description comment that explains why. Do not ask the author to rewrite existing comments on lines they did not change.

---

# Pull Request

Check, when reviewing a PR:

* The title starts with `LEGLINK-XXX: ` (uppercase key, colon, space), or `TECH_DEBT:` / `DOCS:` used correctly.
* The description uses the `AGENTS.md` template and says what was run.
* `nhsn/NHSN-App-BFF/README.md` is updated when the contract, configuration or setup changed.
* A breaking UI contract change says so and ships with the UI change.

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
* `HIGH`: a user-visible defect, data loss or overwrite (from-scratch Link rebuild, missing write lock), a breaking UI contract change, a captive dependency, a missing migration.
* `MEDIUM`: maintainability, missing tests for real behavior, missing OpenAPI metadata, logging at the wrong level, configuration not validated.
* `LOW`: minor clarity, comments, small consistency issues.

Category is one of: `SECURITY`, `AUTHZ`, `CORRECTNESS`, `CONCURRENCY`, `ARCHITECTURE`, `CONTRACT`, `PERSISTENCE`, `ERROR-HANDLING`, `ENDPOINT`, `CONFIG`, `LOGGING`, `TESTING`, `PERFORMANCE`, `STYLE`.

---

# Important Review Behavior

Do NOT:

* Report a finding you did not verify against the code.
* Flag known drift on unchanged lines, or behavior that follows an Open Team Decision's interim rule.
* Comment on formatting that tooling or the file's own style already settles.
* Recommend patterns because they are popular, or apply general .NET advice that the BFF's conventions decide differently.
* Suggest unnecessary abstractions or rewrites.
* Flag every small duplication, or theoretical performance problems without plausible impact.
* Report stylistic preference as an architectural violation.
* Review code outside the scope without saying so.
* Edit files during a review unless asked.

DO:

* Find real problems and give exact locations.
* Trace the endpoint → service → port → adapter chain before commenting.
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

Areas or checks that were not covered, and why (integration tests without Docker, feed authentication, manual endpoint check, UI contract comparison). Say which of NB1, NB6, NB8 and NB10 you checked by reading.

## 6. Recommended Follow-ups

Improvements that are valuable but should not block the current change, including known drift the change touched but did not fix.

If there are no meaningful findings, explicitly say:

```text
No significant architectural or engineering violations found.
```

and state the limits of the review.
