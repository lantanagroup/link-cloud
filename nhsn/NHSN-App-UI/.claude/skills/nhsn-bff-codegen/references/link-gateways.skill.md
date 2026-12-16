# Calling Link services

Detail file of the `nhsn-bff-codegen` skill. Read it when you call a Link service: ports, adapters, raw clients, mappers, wire types or paging. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Calling Link Services

## Port (Gateway Interface)

* One interface per Link concept: `Application/Interfaces/Infrastructure/I<Concept>Gateway.cs`.
* Signatures use BFF models from `Application/Models/` only. **Never** use `LinkApiResponse`, LinkSdk models, or `LantanaGroup.Link.Shared.Application.Models.*` integration types.
* Give each method a `/// <summary>`. Use `<remarks>` to state idempotency and concurrency guarantees and any surprising Link behavior (see `IFacilityGateway.SaveAsync` and `RequestAdHocReportAsync`).
* Return `null` for "doesn't exist yet". Throw for anything else.
* The last parameter is always `CancellationToken cancellationToken = default`.

## Adapter

* `internal sealed class <Concept>Gateway : I<Concept>Gateway` in `Infrastructure/Link/`.
* `private const string ServiceName = "<LinkService>";`, matching the Link service (`"Tenant"`, `"DataAcquisition"`, `"Normalization"`, …).
* Inject the LinkSdk client(s) and `ILogger<T>`. Use an explicit constructor with readonly fields.
* A header `//` comment lists the Link routes the adapter covers and any caveats.
* Pass every response through exactly one `LinkResponseHandler` call, using `nameof(<PublicMethod>)` as the operation name:

  | Call | When |
  |---|---|
  | `Require(response, ServiceName, op)` | The body must exist. An empty body on success also throws. |
  | `Optional(response, ServiceName, op)` | 404 means "absent", for example to decide between create and update. |
  | `EnsureSuccess(response, ServiceName, op)` | A write whose body you don't need. |
  | `OptionalFromRawBody<T>(response, ServiceName, op)` | The SDK method returns the non-generic `LinkApiResponse`. Delete these call sites once the SDK method is typed. |

* **Never read `IsSuccessStatusCode` or `StatusCode` outside `Infrastructure/Link`.** If you do, the boundary has leaked.
* To get a human-readable reason from a failed downstream body (for example for per-section import errors), use `LinkResponseHandler.ProblemDetail(rawBody)`. Never parse downstream error bodies yourself; their shape differs between services.

## Writes Are Read-Modify-Write of the Whole Object

* Fetch the current object (`Optional`), overlay **only the fields this step owns**, then create if it's absent or update if it's present. See `FacilityGateway.SaveAsync` and `FacilityInfoMapper.Overlay`.
* Pass the fetched instance to the mapper. **Never rebuild a Link object from scratch**, because that silently drops fields Link owns (for example Tenant's `scheduledReports`).
* Make writes idempotent so a failed commit can safely run again.
* This prevents a stale client from overwriting fields it doesn't own. It does **not** prevent two requests interleaving; callers that do several calls hold `IFacilityWriteLock` (see Onboarding Writes).

## Raw Clients (Only When LinkSdk Has No Suitable Method)

* `internal sealed class <Service>RawClient : LinkApiClientBase, I<Service>RawClient`, with the port in `Application/Interfaces/Infrastructure/`.
* The constructor takes `IOptions<ServiceRegistry>`, `IOptions<LinkTokenServiceSettings>`, `IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions>` and `ICreateSystemToken`. Resolve the base URL from `ServiceRegistry.<Service>ServiceApiUrl` and throw `InvalidOperationException` if it's missing.
* Send with `SendAsync(() => Request("<route>").<Verb>JsonAsync(body, cancellationToken: ct))`. On failure, throw `LinkServiceException` yourself.
* Register it as a **singleton**.
* Never `new HttpClient()`, never call `IHttpClientFactory` directly, and never hand-build an Authorization header.

## Wire Types and Mappers

* If LinkSdk has a model, use it inside the adapter.
* If LinkSdk has no model (it returns the non-generic `LinkApiResponse` or takes `object`), declare the wire types locally in the mapper file:
  * inbound: `internal sealed record <X>Wire` with explicit `[JsonPropertyName("camelName")]`;
  * outbound: `internal sealed class <X>Payload` with `required` / `init` properties.
* Use `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` where the server's binding rejects `null`, with a comment explaining why (see `SftpConfigurationPayload.Id`).
* Mappers are `internal static class <X>Mapper` with `ToDomain`, `ToPayload`, `ForCreate` and `Overlay`. Each is a pure function with no I/O.
* Defaults Link requires but the UI doesn't expose (timeouts, acquisition types) are named constants in the mapper, with a comment.
* Secrets in payloads are write-only. `ToDomain` never maps them back out.
* BFF-model ↔ BFF-model mapping is done inline in the service; mapping to Link wire shapes belongs here.

## Paging Link Searches

* Page through Link searches until a page returns fewer than `PageSize` records (see `HslocMappingService.SearchAllMappingsAsync`). Never assume one page holds everything.
* Use a `private const int SearchPageSize = 100;` per adapter.

## Logging in Adapters

* `Information`: one line per successful write, naming `{FacilityId}` and the resulting id.
* `Warning`: a downstream value that was skipped, unmatched or malformed, saying what the BFF does instead.
* Don't log the failure itself. `LinkServiceExceptionHandler` logs the service, operation, status, trace id, URL and body once.

## Registration

* Register each adapter in `LinkGatewayRegistration.AddLinkGateways`, **scoped** by default. Raw clients and the blob client are singletons.
* Settings that only adapters use are bound there too, with `Configure<T>(configuration.GetSection(T.SectionName))`.
* **When the BFF starts calling a Link service for the first time:**
  1. add its URL key under `ServiceRegistry` in `appsettings.json` (and the Docker/Development overrides);
  2. add it to `ValidateConfiguration` in `Program.cs`, so a missing URL fails at startup instead of on first use.

Do NOT:

* Add Polly, retries, circuit breakers or response caching inside a gateway. The per-call deadline already limits how long the write-lock transaction can stay open.
* Forward the user's bearer token to Link.
* Return `LinkApiResponse` or throw `HttpRequestException` up to the Application layer.
