# Testing

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Testing

## Where Tests Go

* Unit tests: `DotNet/ServiceTests/UnitTests/NhsnAppBff/<Area>/`.
* Integration tests: `DotNet/ServiceTests/IntegrationTests/NhsnAppBff/<Area>/`. The folder does not exist yet; create it when the first integration test is added.
* `ServiceTests.csproj` already references the BFF project and carries xUnit, Moq, Moq.AutoMock, FluentAssertions, Mvc.Testing, Testcontainers.MsSql and TimeProvider.Testing. Do not add a test project under `nhsn/`.
* For house style (`MockHttpMessageHandler`, `Options.Create`) and a Testcontainers fixture, find the nearest existing test of the same kind in `DotNet/ServiceTests` and copy its shape.

## Conventions

* Use xUnit `[Fact]` / `[Theory]` + `[InlineData]`, FluentAssertions (`.Should()`), and Moq. Don't use MSTest or NUnit.
* Mark classes `[Trait("Category", "UnitTests")]` or `[Trait("Category", "IntegrationTests")]`.
* Namespace `UnitTests.NhsnAppBff.<Area>` / `IntegrationTests.NhsnAppBff.<Area>`; class `<TypeUnderTest>Tests`; methods `Method_Condition_Expected`.
* Use Arrange / Act / Assert, with one behavior per test.
* Build options with `Options.Create(new XSettings { … })`, and use `NullLogger<T>.Instance` unless you assert on logging.
* **Unit tests make no network calls**: no real HTTP, sockets or databases. Anything external is mocked.
* Tests must verify behavior, not restate the implementation.
* `internal` types (gateways, mappers, `LinkResponseHandler`) are reached through the `InternalsVisibleTo("ServiceTests")` entry already present in the BFF project. Don't make types public for testing.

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
3. **Each gateway**: 2xx, 404, 4xx/5xx and empty-body responses, and that read-modify-write keeps fields Link owns.
4. **`NhsnUserContext`**: missing facility, missing facility-admin role, allowed, duplicate and differently-cased groups, fallback chains for email and name.
5. **Each `IExceptionHandler`**: returns `false` for other exception types, and gives the right status and ProblemDetails (no downstream body) for its own.
6. **`FieldValidationRules`**: boundary values (min − 1, min, max, max + 1) and the regex cases.
7. **Each service write**: a save for step N writes only step N's section, the call uses the token's facility, `CommitAsync` runs only when the save succeeds, and the read-back is returned.
8. **Each new `if`/`switch` branch** has a test, and every bug fix gets a regression test.

## Endpoint Tests

* Use `WebApplicationFactory<Program>`. `Program.cs` uses top-level statements and does not declare `public partial class Program;`; add that declaration to the BFF when the first factory-based test is written.
* Run in the `Development` environment, so `ValidateConfiguration` is skipped.
* In `ConfigureTestServices`, replace the `I*Gateway` ports with fakes and replace `NhsnAppDbContext` with a Testcontainers SQL Server connection, or remove it for endpoints that don't use the database.
* **Test JWTs:**
  1. generate an ECDSA P-256 key in the fixture;
  2. set `NhsnJwt:PublicKeyPem` and `NhsnJwt:Issuer` through in-memory configuration;
  3. sign ES256 tokens with the claim names from `NhsnJwtSettings`.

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
  * unique indexes (a duplicate-facility insert fails);
  * each store: round-trips the document and migrates an older `SchemaVersion` on read;
  * the write lock: a second acquire for the same facility times out with `FacilityWriteLockTimeoutException`, a different facility doesn't block, and a handle disposed without `CommitAsync` rolls back what was staged.
* Docker must be running. Mark these tests `IntegrationTests` so CI can filter them.

## Out of Scope

* The `Tests/BackendE2ETests` suites, which test the full Link pipeline against a running compose stack.
* UI tests (`nhsn/NHSN-App-UI`).
