# Calling Link services

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Calling Link Services

## Port (Gateway Interface)

* One interface per Link concept: `Application/Interfaces/Infrastructure/I<Concept>Gateway.cs`.
* Signatures use BFF models from `Application/Models/` only. **Never** use `LinkApiResponse`, LinkSdk models, or `LantanaGroup.Link.Shared.Application.Models.*` integration types.
* Give each method a `/// <summary>`. Use `<remarks>` to state idempotency and concurrency guarantees and any surprising Link behavior.
* Return `null` for "doesn't exist yet". Throw for anything else.
* The last parameter is always `CancellationToken cancellationToken = default`.

## Adapter

* `internal sealed class <Concept>Gateway : I<Concept>Gateway` in `Infrastructure/Link/`.
* A service-name constant matching the Link service (`"Tenant"`, `"DataAcquisition"`, `"Normalization"`, …), defined once per adapter (NB14).
* Inject the LinkSdk client(s) and `ILogger<T>`. Use an explicit constructor with readonly fields.
* A header `//` comment lists the Link routes the adapter covers and any caveats.
* Pass every response through exactly one `LinkResponseHandler` call, using `nameof(<PublicMethod>)` as the operation name:

  | Call | When |
  |---|---|
  | `Require(response, service, op)` | The body must exist. An empty body on success also throws. |
  | `Optional(response, service, op)` | 404 means "absent", for example to decide between create and update. |
  | `OptionalOrBadRequestContaining(response, marker, service, op)` | Like `Optional`, for a Link service that answers an absent resource with a 400 whose body contains a known marker; any other 400 still throws. |
  | `EnsureSuccess(response, service, op)` | A write whose body you don't need. |
  | `OptionalFromRawBody<T>(response, service, op)` | The SDK method returns the non-generic `LinkApiResponse`. Delete these call sites once the SDK method is typed. |

  Use the call that matches the situation: `Require` where 404 means absent, or `EnsureSuccess` where the body is used, is a defect.
* **Never read `IsSuccessStatusCode` or `StatusCode` outside `Infrastructure/Link`** (NB4). If you do, the boundary has leaked.
* To get a human-readable reason from a failed downstream body (for example for per-section import errors), use `LinkResponseHandler.ProblemDetail(rawBody)`. Never parse downstream error bodies yourself; their shape differs between services.

## Writes Are Read-Modify-Write of the Whole Object

* Fetch the current object (`Optional`), overlay **only the fields this step owns**, then create if it's absent or update if it's present, through a mapper `Overlay` function.
* Pass the fetched instance to the mapper. **Never rebuild a Link object from scratch**, because that silently drops fields Link owns. This is a high-severity defect even when the current UI never sends those fields.
* Make writes idempotent so a failed commit can safely run again.
* This prevents a stale client from overwriting fields it doesn't own. It does **not** prevent two requests interleaving; callers that do several calls hold `IFacilityWriteLock` (see `services-models.md`, Onboarding Writes).

## Raw Clients (Only When LinkSdk Has No Suitable Method)

* Never write a raw client for an operation LinkSdk already has, and never instead of updating LinkSdk when the PR also changes the Link controller.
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
* Use `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` where the server's binding rejects `null`, with a comment explaining why.
* Mappers are `internal static class <X>Mapper` with `ToDomain`, `ToPayload`, `ForCreate` and `Overlay`. Each is a pure function with no I/O.
* Defaults Link requires but the UI doesn't expose (timeouts, acquisition types) are named constants in the mapper's area constants, with a comment.
* Secrets in payloads are write-only. `ToDomain` never maps them back out.
* BFF-model ↔ BFF-model mapping is done inline in the service; mapping to Link wire shapes belongs here.

## Paging Link Searches

* Page through Link searches until a page returns fewer than the page size, never assuming one page holds everything. Make independent calls once, not in a loop, where one call or a page of results would do.
* Define the page size as a named constant per adapter (NB14).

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
