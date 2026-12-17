# Architecture, layers and build order

Detail file of the `nhsn-bff-codegen` skill. Read it when you decide which layer code belongs in, pick a feature to copy, plan the build order, or change anything the UI reads. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Architecture and Dependency Direction

## The Request Flow

```text
NHSN-App-UI ──Bearer JWT──▶ Presentation/Endpoints/<Resource>Endpoints (IApi)
                                │  thin: bind, shape-validate, call one service, map result → status code
                                ▼
                            Application/Services/<Area>/<Feature>Service
                                │  RequireFacilityId(); orchestration; step scoping; write lock; read-back
                                ├──▶ NhsnAppDbContext (BFF-owned state only)
                                ▼
                            Application/Interfaces/Infrastructure/I<Concept>Gateway   ← port: BFF vocabulary only
                                │
                                ▼
                            Infrastructure/Link/<Concept>Gateway (internal sealed) + Mappers/<X>Mapper
                                │  LinkSdk I<Service>ServiceClient  — or —  <Service>RawClient : LinkApiClientBase
                                │  system token injected by the SDK base (never the user's JWT)
                                ▼
                            LinkApiResponse / LinkApiResponse<T>
                                │
                                ▼
                            LinkResponseHandler.Require | Optional | EnsureSuccess | OptionalFromRawBody
                                │  non-2xx ⇒ throw LinkServiceException(service, operation, status, traceId, rawBody, url)
                                ▼
                            Infrastructure/Errors/LinkServiceExceptionHandler ⇒ 502 ProblemDetails
                                  { downstreamService, downstreamStatusCode, downstreamTraceId }
```

## Layers

| Layer | What it owns | Reference file |
|---|---|---|
| Endpoint | Route group, auth policy, OpenAPI metadata, mapping results to status codes | `Presentation/Endpoints/HslocMappingsEndpoints.cs`, `ReportsEndpoints.cs` |
| Application service | Business flow for one feature area, scoped to the caller's facility | `Application/Services/Onboarding/OnboardingWriteService.cs`, `Application/Services/Reporting/ReportingService.cs` |
| Port (gateway interface) | Link operations in BFF terms; no LinkSdk type crosses it | `Application/Interfaces/Infrastructure/IFacilityGateway.cs` |
| Gateway adapter | Calls LinkSdk, maps wire ↔ BFF models, read-modify-write of whole objects | `Infrastructure/Link/FacilityGateway.cs` |
| Raw client | Link operations LinkSdk doesn't expose, on `LinkApiClientBase` | `Infrastructure/Link/NormalizationRawClient.cs` |
| Response boundary | The only place that inspects a status code | `Infrastructure/Link/LinkResponseHandler.cs` |
| Error translation | One `IExceptionHandler` per domain exception, writing RFC 7807 | `Infrastructure/Errors/*.cs` |
| User context | Identity and facility, computed from the JWT only | `Application/Services/Session/NhsnUserContext.cs` |
| BFF-owned state | `NhsnAppDbContext`: drafts, acknowledgements, MRN intake, commits, users | `Persistence/`, `Application/Services/Onboarding/OnboardingDraftStore.cs` |
| Startup and DI | Registration, authentication, ProblemDetails, Serilog, JSON options | `Program.cs`, `Infrastructure/Link/DependencyInjection/LinkGatewayRegistration.cs` |

Rules:

* No file outside `Infrastructure/Link/` imports `LantanaGroup.Link.Sdk` or `Infrastructure.Link`.
* Endpoints depend only on Application services. Services depend on ports, other services and `NhsnAppDbContext`. Ports depend only on `Application/Models`.
* Services may call other services, but must not create a cycle.

## Files to Copy

| You are adding… | Copy |
|---|---|
| A Link read or write behind a port | `Infrastructure/Link/FacilityGateway.cs` + `Application/Interfaces/Infrastructure/IFacilityGateway.cs` |
| A Link operation LinkSdk doesn't expose | `Infrastructure/Link/NormalizationRawClient.cs` |
| A "replace the whole set" resource | `Presentation/Endpoints/HslocMappingsEndpoints.cs` |
| A POST with input validation, a paged list, GET by id | `Presentation/Endpoints/ReportsEndpoints.cs` |
| A service that returns a status enum | `LocalizationEndpoints.cs` / `DocumentsEndpoints.cs` |
| An onboarding step write | `Application/Services/Onboarding/OnboardingWriteService.cs` |
| A new failure mode | `Infrastructure/Errors/FacilityWriteLockExceptionHandler.cs` |
| BFF-owned persisted state | `Application/Services/Onboarding/OnboardingDraftStore.cs` + `Persistence/Configurations/OnboardingDraftConfiguration.cs` |
| A settings class | `Settings/FacilityWriteLockSettings.cs` |
| A feature flag | `Settings/LinkCapabilitiesSettings.cs` |

If a Link controller changes in the same PR, **update LinkSdk in that PR** rather than writing a raw client.

## Build Order

| # | Step | Where | Section |
|---|---|---|---|
| 1 | BFF model (UI contract) | `Application/Models/<Feature>/` | Models |
| 2 | Gateway port | `Application/Interfaces/Infrastructure/I<X>Gateway.cs` | Calling Link Services |
| 3 | Adapter, wire types, mapper | `Infrastructure/Link/`, `Infrastructure/Link/Mappers/` | Calling Link Services |
| 4 | Register the adapter | `Infrastructure/Link/DependencyInjection/LinkGatewayRegistration.cs` | Calling Link Services |
| 5 | Service interface and implementation, registered in `Program.cs` | `Application/Interfaces/Services/`, `Application/Services/<Area>/` | Application Services |
| 6 | Endpoint class, `AddTransient<IApi, …>()` | `Presentation/Endpoints/` | Endpoints |
| 7 | Domain exception and handler, for a new failure mode | `Domain/Exceptions/`, `Infrastructure/Errors/` | Error Handling |
| 8 | Entity, configuration, migration, for new state | `Domain/Entities/`, `Persistence/` | Persistence |
| 9 | Settings, `appsettings*.json`, `/app-config.yaml` | `Settings/` | Configuration and DI |
| 10 | User-facing copy | `Localization/en-US/*.json` **and** `Localization/es/*.json`, same keys | — |
| 11 | Tests | `DotNet/ServiceTests/...` | Testing |

Check Authentication, Authorization and Security whenever the change touches identity, facility scope, credentials, uploads, file serving or security configuration.

## Keeping the UI Contract Safe

* Never override camelCase or enum-by-name serialization for one DTO.
* Browsers cache `nhsn-link.js` independently of BFF releases. Renaming or removing a response property, or renaming or reordering an enum member, breaks every cached copy. **Add fields; don't rename them.** If a break is unavoidable, ship the UI change in the same release and say so in the PR.
* Adding a localization namespace means updating both the BFF allow-list and the UI's namespace configuration.
