# Verification

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Verification

Run from the repo root:

```bash
dotnet build link-cloud.sln
dotnet test DotNet/ServiceTests/ServiceTests.csproj --filter "Category=UnitTests&FullyQualifiedName~NhsnAppBff"
dotnet test DotNet/ServiceTests/ServiceTests.csproj --filter "Category=IntegrationTests&FullyQualifiedName~NhsnAppBff"   # needs Docker
```

For endpoint changes, also run the BFF (port 8079) and call the route through Swagger with a test token: the happy path, a validation error, a missing token, and a downstream failure where you can.

If you could not run a check, say so. Do not claim it passed.

## Pre-PR Checklist

**Architecture and Link calls**
- [ ] No file outside `Infrastructure/Link/` imports `LantanaGroup.Link.Sdk` or `Infrastructure.Link`.
- [ ] Ports have no LinkSdk or Shared integration types; every response goes through `LinkResponseHandler` with `nameof(...)`.
- [ ] Writes fetch first and overlay; no from-scratch rebuilds of Link objects.
- [ ] Wire types are internal with explicit JSON names; secrets aren't mapped out.
- [ ] Adapters are registered in `LinkGatewayRegistration`; any new `ServiceRegistry` URL is in `ValidateConfiguration`.

**Endpoints**
- [ ] Route is plural, kebab-case and under `/api/nhsn-app-bff`, with no facility id.
- [ ] The group has `WithTags` and `RequireAuthorization("AuthenticatedUser")`.
- [ ] Each route has `WithName`, `Produces*`, `ProducesProblem(401)` and `WithSummary` (and `WithDescription` where semantics could be misread).
- [ ] Handlers inject only services plus `CancellationToken`, with no `try/catch`.
- [ ] Status codes follow the table; lists return 200 with an empty list; list responses use `Paged<T>`; errors are ProblemDetails.
- [ ] Registered as `AddTransient<IApi, …>()`.

**Services, models and configuration**
- [ ] `RequireFacilityId()` comes first; no facility id from the client.
- [ ] Multi-call writes are inside the write lock with `CommitAsync`, and the result is read back.
- [ ] Validation constants come from `FieldValidationRules`.
- [ ] Models are sealed records with `required`/`init`; no secrets in responses; enum names unchanged.
- [ ] Settings class has `SectionName` and documented defaults; required keys are in `/app-config.yaml` (`NHSNAppBFF`) and `ValidateConfiguration`; secrets are `sensitive: true` with no default.
- [ ] Correct lifetime; registered next to its peers.

**Persistence**
- [ ] The data is BFF-owned (not Link data, auth state or secrets).
- [ ] One `IEntityTypeConfiguration` per entity, `HasMaxLength` on every string, index intent commented.
- [ ] Reads use `AsNoTracking`, every async call has a token, and writes stamp `UpdatedOn` and `UpdatedBy` in UTC.
- [ ] JSON columns are versioned and migrate on read; no new raw SQL.
- [ ] The migration has `Up` and `Down`, and the snapshot and designer are committed; seed stays idempotent.

**Errors, logging and security**
- [ ] New failures have a typed exception and a handler registered before `LinkServiceExceptionHandler`; 502 for Link failures.
- [ ] No downstream body or internal detail reaches the browser.
- [ ] Logs are structured, include `FacilityId`, contain no PII or secrets, sanitize user strings, use `Debug` in loops, and log each failure once.
- [ ] Identity is read only through `INhsnUserContext`; services that change facility configuration check `IsFacilityAdmin` and return 403.
- [ ] Link calls use the system token; credentials are write-only.
- [ ] String inputs are sanitized; uploads are checked before parsing; files come from allow-lists.
- [ ] `CancellationToken` is forwarded everywhere; no `CancellationToken.None` while a token is in scope.

**Tests**
- [ ] xUnit + Moq + FluentAssertions with a `Category` trait; no network in unit tests.
- [ ] Each new branch is tested; gateways cover 2xx, 404, 4xx/5xx and empty-body responses; the bug fix has a regression test.
- [ ] Endpoint tests use real JWT validation; persistence and lock behavior is tested against SQL Server through Testcontainers.
- [ ] Localization keys are added to every locale folder; LinkSdk is updated if a Link controller changed.
