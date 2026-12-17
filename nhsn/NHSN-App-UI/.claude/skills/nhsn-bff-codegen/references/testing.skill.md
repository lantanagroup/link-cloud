# Testing

Detail file of the `nhsn-bff-codegen` skill. Read it when you write or change tests. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Testing

Where tests go (D3): `DotNet/ServiceTests/UnitTests/NhsnAppBff/` and `DotNet/ServiceTests/IntegrationTests/NhsnAppBff/`. `ServiceTests.csproj` needs a `ProjectReference` to `..\..\nhsn\NHSN-App-BFF\NHSN-App-BFF.csproj`; check that it is there.

Reference files:

* `DotNet/ServiceTests/ServiceTests.csproj`: the packages already available (xUnit, Moq, Moq.AutoMock, FluentAssertions, Mvc.Testing, Testcontainers.MsSql, TimeProvider.Testing).
* `DotNet/ServiceTests/UnitTests/Admin.BFF/Aggregation/RestoreFacilityTests.cs`: house style, `MockHttpMessageHandler`, `Options.Create`.
* `DotNet/ServiceTests/IntegrationTests/Tenant/TenantIntegrationTestFixture.cs`: a Testcontainers fixture.

## Conventions

* Use xUnit `[Fact]` / `[Theory]` + `[InlineData]`, FluentAssertions (`.Should()`), and Moq. Don't use MSTest or NUnit.
* Mark classes `[Trait("Category", "UnitTests")]` or `[Trait("Category", "IntegrationTests")]`.
* Namespace `UnitTests.NhsnAppBff.<Area>` / `IntegrationTests.NhsnAppBff.<Area>`; class `<TypeUnderTest>Tests`; methods `Method_Condition_Expected`.
* Use Arrange / Act / Assert, with one behavior per test.
* Build options with `Options.Create(new XSettings { … })`, and use `NullLogger<T>.Instance` unless you assert on logging.
* **Unit tests make no network calls**: no real HTTP, sockets or databases. Anything external is mocked.
* `internal` types (gateways, mappers, `LinkResponseHandler`) need `[assembly: InternalsVisibleTo("ServiceTests")]` in the BFF. Check whether the attribute is already there and add it if not; don't make the types public.

## What to Mock at Each Layer

| Under test | Mock | Assert |
|---|---|---|
| Application service | `I*Gateway` ports, `INhsnUserContext`, `IFacilityWriteLock` / `IFacilityWriteLockHandle`, other `I*Service`s | Calls made with the token's facility, step scoping, `CommitAsync` called or not, the read-back is returned |
| Gateway adapter | LinkSdk `I*ServiceClient` returning `LinkApiResponse<T>` with a status, body, raw body and trace id | `Require`/`Optional` behavior, read-modify-write keeps fields Link owns, the `LinkServiceException` fields |
| Raw client | `MockHttpMessageHandler` behind the SDK base | Route, verb, payload JSON, non-2xx results in `LinkServiceException` |
| Mapper | nothing (pure functions) | Field by field, including defaults and the null-omission rules |
| Exception handler | `IProblemDetailsService` (capture the context) | Status code, `Title`, `Extensions`, and that **no downstream body** is present |
| `NhsnUserContext` | `IHttpContextAccessor` with a `ClaimsPrincipal` built in the test | `AccessState` for each combination, group casing, `RequireFacilityId` throws when there's no facility |

## Required Tests (Start Here)

1. **`LinkResponseHandler`**: every branch:
   * `Require`: a 2xx with a body, a 2xx with an empty body (throws), a 4xx or 5xx (throws with the trace id);
   * `Optional`: 404 returns null;
   * `EnsureSuccess`;
   * `OptionalFromRawBody`: 404, empty body, bad JSON (throws);
   * `ProblemDetail`: `detail`, `errors` wrapper, bare ModelState, non-object, invalid JSON.
2. **Each mapper**: `ToDomain`, `ToPayload`, `ForCreate`, and that `Overlay` leaves fields Link owns untouched.
3. **`NhsnUserContext`**: missing facility, missing FACADMIN, allowed, duplicate and differently-cased groups, fallback chains for email and name.
4. **Each `IExceptionHandler`**: returns `false` for other exception types, and gives the right status and ProblemDetails for its own.
5. **`FieldValidationRules`**: boundary values (min − 1, min, max, max + 1) and the regex cases.
6. **`OnboardingWriteService.SaveAsync`**: a save for step N writes only step N's section, and the lock is committed only when the save succeeds.
7. **Each new `if`/`switch` branch** has a test, and every bug fix gets a regression test.

## Endpoint Tests

* Use `WebApplicationFactory<Program>`. Because `Program.cs` uses top-level statements, add `public partial class Program;` to the BFF if it isn't already there.
* Run in the `Development` environment, so `ValidateConfiguration` is skipped.
* In `ConfigureTestServices`, replace the `I*Gateway` ports with fakes and replace `NhsnAppDbContext` with a Testcontainers SQL Server connection, or remove it for endpoints that don't use the database.
* **Test JWTs:**
  1. generate an ECDSA P-256 key and self-signed certificate in the fixture;
  2. set `NhsnJwt:PublicCertificatePem` and `NhsnJwt:Issuer` through in-memory configuration;
  3. sign ES256 tokens with the claim names from `NhsnJwtSettings` (`facility`, `groups`, `userId`, …).

  Don't mock the authentication handler; use the real validation path.
* **Assert on:**
  * routes and status codes;
  * 401 when there is no token, or the token is expired or unsigned;
  * the camelCase property names and string enum values in the response JSON;
  * the ProblemDetails shape for 400, 409 and 502.

## Integration Tests (SQL Server)

* Use `Testcontainers.MsSql` in a shared `IAsyncLifetime` fixture. **SQLite can't stand in for SQL Server**, because `sp_getapplock` exists only in SQL Server.
* **Cover:**
  * migrations apply from empty with `Migrate()`, and the latest one rolls back to its predecessor;
  * unique indexes (a duplicate `FacilityId` draft insert fails);
  * `OnboardingDraftStore`: round-trips the document and migrates an older `SchemaVersion` on read;
  * `SqlFacilityWriteLock`: a second acquire for the same facility times out with `FacilityWriteLockTimeoutException`, a different facility doesn't block, and a handle disposed without `CommitAsync` rolls back what was staged.
* Docker must be running. Mark these tests `IntegrationTests` so CI can filter them.

## Out of Scope

* The `Tests/BackendE2ETests` suites, which test the full Link pipeline against a running compose stack.
* UI tests (`nhsn/NHSN-App-UI-New`).
