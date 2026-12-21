# Application services and models

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Application Services

## Structure

* The interface `I<Feature>Service` lives in `Application/Interfaces/Services/`, and the implementation `public sealed class <Feature>Service` lives in `Application/Services/<Area>/`.
* One service per feature area, matching an endpoint class. A service that grows a second feature area gets a new service instead. Don't add MediatR, command handler base classes, or one-class-per-operation types.
* Use an explicit constructor that assigns `private readonly` fields. Don't add null guards or primary constructors.
* Start the class with a `//` header explaining *why* the design is as it is: which hazards it handles and which Link routes it uses.
* Every public method is `async`, ends with `CancellationToken cancellationToken = default`, and forwards the token to every call.
* Compare strings with an explicit `StringComparison` where case or culture matters.

## Facility Scoping

* The first line of every facility-scoped method is `var facilityId = _userContext.RequireFacilityId();`.
* Never accept the facility id from the client. If you're given one, compare it with the token's facility using `StringComparison.OrdinalIgnoreCase` and refuse a mismatch.
* A service that changes facility configuration checks `IsFacilityAdmin` and refuses with 403 (see `auth-security.md`, Authorization).

## Dependencies

* Link is reached **only through `I*Gateway` ports**. New services must not inject LinkSdk clients or import `LantanaGroup.Link.Sdk` or `Infrastructure.Link` (NB5).
* BFF-owned state goes through `NhsnAppDbContext`, either directly or through a store class (see `persistence.md`).
* Services may call other services, but must not create a cycle.

## Onboarding Writes

* **Scope the write to one step.** Write only the section owned by the draft's current step, which is the step whose data the payload carries, *before* any transition. This prevents a stale tab from overwriting another step's data.
* **Hold the write lock for multi-call writes:**
  ```csharp
  await using (var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken))
  {
      // DB writes + gateway writes
      await writeLock.CommitAsync(cancellationToken);
  }
  ```
  If `CommitAsync` isn't reached, everything inside rolls back. Reach it on every success path and never on a failure path. Lock contention becomes a 409 (see `errors-logging.md`). Several DB or gateway calls in one save outside the lock are a defect.
* Step scoping and the lock solve different problems; you need both.
* **Read back after the write.** Return the result of the read service rather than echoing the request, so the UI sees what Link actually stored.
* **For batches that can partly fail** (the Excel import path), wrap each section with a try helper, collect `ImportSectionSaveError { Section, Detail }` using `LinkResponseHandler.ProblemDetail(rawBody)` for `Detail`, and carry on with the other sections. This is the only place where catching a `LinkServiceException` is acceptable (NB4).

## Validation

* Field-correctness constants and patterns exist **only** in `FieldValidationRules`, which is shared by the online step forms and the Excel import. Never redefine a cap, range or regex locally. Add a new rule there (NB6).
* Shape checks happen at the endpoint and produce `ValidationProblem`.
* An enum-typed field in a request body is checked in the service with `TaskValidation.ThrowInvalidOptionException(task, <field-name constant from OnboardingTaskErrorCodes>, value)`, after the facility-admin check and before the write lock. It throws the standard 422 with `invalidOption`. Add the field name to the request-fields region of `OnboardingTaskErrorCodes`. Do not write the `Enum.IsDefined` check inline again. A missing check is a defect, and a high-severity one when the unchecked value is stored or written to Link.
* Rules that depend on state (vendor not selected, step not unlocked) happen in the service. Throw a typed domain exception, or return a status enum the endpoint maps.
* Don't add FluentValidation.

## Capability Flags

* A feature that only partly exists in Link gets a `bool` on `LinkCapabilitiesSettings`, with a comment saying what is missing downstream and what the flag hides.
* The flag is surfaced to the UI through `UserInfoResponse.Capabilities`. The adapter behind it always calls Link for real: **a flag controls what the UI offers, never whether the data is fake.**

## Efficiency

* Don't make Link calls in a loop where one call or a page of results would do. Independent calls outside the write lock may run together.
* Don't buffer large uploads or downloads fully in memory without need.
* Don't add caching, parallelism or micro-optimizations without evidence.

---

# Models (the UI Contract)

* They live in `Application/Models/<Feature>/` as `public sealed record` (or `sealed class` when mutated during assembly), with `required` and `init` properties.
* Name them `<X>Request` for input, `<X>Response` or `<X>Result` for output, and use a plain noun for shared shapes.
* Use `IReadOnlyList<T>` for collections. Use nullable types only when the absence of a value means something to the UI.
* Enums live in `Domain/Enums/`. Their member names are the wire values, and the UI declares matching unions, so **never rename, remove or reorder members.**
* Models never contain LinkSdk or Shared integration types.
* **Secrets are write-only.** Credential request models are sent straight to Link and never persisted to the draft or returned. Responses expose only a `hasCredentials` boolean.
