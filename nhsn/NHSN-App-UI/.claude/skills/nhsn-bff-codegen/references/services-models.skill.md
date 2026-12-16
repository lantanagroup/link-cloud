# Application services and models

Detail file of the `nhsn-bff-codegen` skill. Read it when you add or change an Application service, a write path, validation or a UI model. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Application Services

## Structure

* The interface `I<Feature>Service` lives in `Application/Interfaces/Services/`, and the implementation `public sealed class <Feature>Service` lives in `Application/Services/<Area>/`.
* One service per feature area, matching an endpoint class. Don't add MediatR, command handler base classes, or one-class-per-operation types.
* Use an explicit constructor that assigns `private readonly` fields. Don't add null guards.
* Start the class with a `//` header explaining *why* the design is as it is: which hazards it handles and which Link routes it uses (see `OnboardingWriteService`).
* Every public method is `async`, ends with `CancellationToken cancellationToken = default`, and forwards the token to every call.

## Facility Scoping

* The first line of every facility-scoped method is `var facilityId = _userContext.RequireFacilityId();`.
* Never accept the facility id from the client. If you're given one, compare it with the token's facility using `StringComparison.OrdinalIgnoreCase` and refuse a mismatch.

## Dependencies

* Link is reached **only through `I*Gateway` ports**. New services must not inject LinkSdk clients or import `LantanaGroup.Link.Sdk` or `Infrastructure.Link`.
* BFF-owned state goes through `NhsnAppDbContext`, either directly or through a store class (see Persistence).
* Services may call other services (`IOnboardingWriteService` calls `IHslocMappingService` and others), but must not create a cycle.

## Onboarding Writes

* **Scope the write to one step.** Write only the section owned by `draft.CurrentStepId`, which is the step whose data the payload carries, *before* any transition. This prevents a stale tab from overwriting another step's data.
* **Hold the write lock for multi-call writes:**
  ```csharp
  await using (var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken))
  {
      // DB writes + gateway writes
      await writeLock.CommitAsync(cancellationToken);
  }
  ```
  If `CommitAsync` isn't reached, everything inside rolls back. Lock contention becomes a 409 (see Error Handling).
* Step scoping and the lock solve different problems; you need both.
* **Read back after the write.** Return `await _readService.GetAsync(ct)` rather than echoing the request, so the UI sees what Link actually stored.
* **For batches that can partly fail** (the Excel import path), wrap each section with a try helper, collect `ImportSectionSaveError { Section, Detail }` using `LinkResponseHandler.ProblemDetail(rawBody)` for `Detail`, and carry on with the other sections. This is the only place where catching a `LinkServiceException` is acceptable.

## Validation

* Field-correctness constants and patterns exist **only** in `FieldValidationRules`, which is shared by the online step forms and the Excel import. Never redefine a cap, range or regex locally. Add a new rule there.
* Shape checks happen at the endpoint and produce `ValidationProblem`.
* An enum-typed field in a request body is checked in the service with `TaskValidation.ThrowInvalidOptionException(task, OnboardingTaskErrorCodes.<Name>Field, value)`, after the FACADMIN check and before the write lock. It throws the standard 422 with `invalidOption`. Add the field name to the `#region Request fields` of `OnboardingTaskErrorCodes`. Do not write the `Enum.IsDefined` check inline again.
* Rules that depend on state (vendor not selected, step not unlocked) happen in the service. Throw a typed domain exception, or return a status enum the endpoint maps.
* Don't add FluentValidation.

## Capability Flags

* A feature that only partly exists in Link gets a `bool` on `LinkCapabilitiesSettings`, with a comment saying what is missing downstream and what the flag hides.
* The flag is surfaced to the UI through `UserInfoResponse.Capabilities`. The adapter behind it always calls Link for real: **a flag controls what the UI offers, never whether the data is fake.**

---

# Models (the UI Contract)

* They live in `Application/Models/<Feature>/` as `public sealed record` (or `sealed class` when mutated during assembly), with `required` and `init` properties.
* Name them `<X>Request` for input, `<X>Response` or `<X>Result` for output, and use a plain noun for shared shapes (`HslocMapping`, `ReportDetail`).
* Use `IReadOnlyList<T>` for collections. Use nullable types only when the absence of a value means something to the UI.
* Enums live in `Domain/Enums/`. Their member names are the wire values, and the UI declares matching unions (`AccessState`, `EhrVendor`, `OnboardingStatus`), so **never rename or reorder members.**
* Models never contain LinkSdk or Shared integration types.
* **Secrets are write-only.** Credential request models (such as `SftpCredentialsRequest`) are sent straight to Link and never persisted to the draft or returned. Responses expose only a `hasCredentials` boolean.
