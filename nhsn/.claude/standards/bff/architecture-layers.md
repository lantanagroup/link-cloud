# Architecture, layers and build order

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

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

| Layer | What it owns | Location |
|---|---|---|
| Endpoint | Route group, auth policy, OpenAPI metadata, mapping results to status codes | `Presentation/Endpoints/` |
| Application service | Business flow for one feature area, scoped to the caller's facility | `Application/Services/<Area>/` |
| Port (gateway interface) | Link operations in BFF terms; no LinkSdk type crosses it | `Application/Interfaces/Infrastructure/` |
| Gateway adapter | Calls LinkSdk, maps wire ↔ BFF models, read-modify-write of whole objects | `Infrastructure/Link/` |
| Raw client | Link operations LinkSdk doesn't expose, on `LinkApiClientBase` | `Infrastructure/Link/` |
| Response boundary | `LinkResponseHandler`: the only place that inspects a status code | `Infrastructure/Link/` |
| Error translation | One `IExceptionHandler` per domain exception, writing RFC 7807 | `Infrastructure/Errors/` |
| User context | `INhsnUserContext`: identity and facility, computed from the JWT only | `Application/Services/Session/` |
| BFF-owned state | `NhsnAppDbContext`: drafts, acknowledgements, MRN intake, commits, tasks | `Persistence/`, `Domain/Entities/` |
| Startup and DI | Registration, authentication, ProblemDetails, Serilog, JSON options | `Program.cs`, `Infrastructure/Link/DependencyInjection/` |

Rules:

* No file outside `Infrastructure/Link/` imports `LantanaGroup.Link.Sdk` or `Infrastructure.Link`.
* New code always reaches Link through a port. A service never injects a LinkSdk client, and an endpoint never injects a gateway.
* Endpoints depend only on Application services. Services depend on ports, other services and `NhsnAppDbContext`. Ports depend only on `Application/Models`.
* Services may call other services, but must not create a cycle.
* Do not add MediatR, command-handler base classes, one-class-per-operation types, generic repositories or a unit-of-work abstraction.
* Do not add an abstraction, wrapper or helper with a single use (NB2).

## Finding the Shape to Copy

Before you add a feature, find the nearest existing feature of the same kind, by role, and copy its shape, not its defects. Check it against these standards first; where it differs, the standards win.

| You are adding | Find the nearest existing |
|---|---|
| A Link read or write behind a port | Port plus gateway adapter |
| A Link operation LinkSdk doesn't expose | Raw client |
| An endpoint (replace-the-set, create, paged list, GET by id) | Endpoint class with the same status-code pattern |
| A service that returns a status enum | Service plus the endpoint that maps its enum |
| An onboarding step write | The onboarding write path for a step |
| A new failure mode | Exception plus its handler |
| BFF-owned persisted state | Entity, configuration and store |
| A settings class or a feature flag | Settings class of the same kind |

If a Link controller changes in the same PR, **update LinkSdk in that PR** rather than writing a raw client.

## Build Order

| # | Step | Where | Standard |
|---|---|---|---|
| 1 | BFF model (UI contract) | `Application/Models/<Feature>/` | `services-models.md`, Models |
| 2 | Gateway port | `Application/Interfaces/Infrastructure/I<X>Gateway.cs` | `link-gateways.md` |
| 3 | Adapter, wire types, mapper | `Infrastructure/Link/`, `Infrastructure/Link/Mappers/` | `link-gateways.md` |
| 4 | Register the adapter | `Infrastructure/Link/DependencyInjection/LinkGatewayRegistration.cs` | `link-gateways.md` |
| 5 | Service interface and implementation, registered in `Program.cs` | `Application/Interfaces/Services/`, `Application/Services/<Area>/` | `services-models.md` |
| 6 | Endpoint class, `AddTransient<IApi, …>()` | `Presentation/Endpoints/` | `endpoints.md` |
| 7 | Domain exception and handler, for a new failure mode | `Domain/Exceptions/`, `Infrastructure/Errors/` | `errors-logging.md` |
| 8 | Entity, configuration, migration, for new state | `Domain/Entities/`, `Persistence/` | `persistence.md` |
| 9 | Settings, `appsettings*.json`, `/app-config.yaml` | `Settings/` | `configuration-di.md` |
| 10 | User-facing copy | `Localization/<locale>/*.json` for every locale folder, same keys | this file, below |
| 11 | Tests | `DotNet/ServiceTests/...` | `testing.md` |

Read `auth-security.md` whenever the change touches identity, facility scope, credentials, uploads, file serving or security configuration.

## Keeping the UI Contract Safe

* Never override camelCase or enum-by-name serialization for one DTO.
* Browsers cache the UI bundle independently of BFF releases. Renaming or removing a response property, changing its type, or renaming, removing or reordering an enum member breaks every cached copy. **Add fields; don't rename them.** If a break is unavoidable, ship the UI change in the same release and say so in the PR.
* Do not change a route, verb or status code the UI calls without the matching UI change.
* Compare changed responses with the UI's API contract types.
* A list endpoint returns 200 with an empty list, never 204 or `null`, and uses one list shape (see `endpoints.md`, Paging).
* Add every localization key to every locale folder, with the same keys. Adding a localization namespace means updating both the BFF allow-list and the UI's namespace configuration.
