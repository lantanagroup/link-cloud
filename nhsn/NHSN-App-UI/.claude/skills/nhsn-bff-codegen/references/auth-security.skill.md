# Authentication, authorization and security

Detail file of the `nhsn-bff-codegen` skill. Read it when your change touches identity, facility scope, credentials, uploads, file serving or security configuration. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Authentication, Authorization and Security

## Authentication (Already Set Up; Don't Change It Casually)

* Requests come in with `Authorization: Bearer <NHSN JWT>`, which the App Gateway injects in production and the UI test harness mints in lower environments.
* The token is validated in `Program.cs` (`CreateValidationParameters`, `JwtBearerEvents`, `EnforceMaximumTokenAge`) against `NhsnJwt:PublicCertificatePem` (ECDSA or RSA public key):
  * the only accepted algorithm is `EcdsaSha256`;
  * the issuer is always checked, and the audience is checked when `NhsnJwt:Audience` is set;
  * the lifetime is checked with a two-minute clock skew;
  * `MaxTokenAgeMinutes` is optional and is enforced from the `iat` claim.
* `MapInboundClaims = false`. Claim names arrive exactly as issued.
* An expired or too-old token produces 401 with `Location` / `X-Expired-Token-Redirect-Url` when `ExpiredTokenRedirectUrl` is configured.
* **Don't** add authentication schemes, widen `ValidAlgorithms`, turn off issuer or lifetime validation, or accept a token from a query string or cookie.

## Identity and Facility Context

* Read identity **only** through `INhsnUserContext`: `ExternalUserId`, `Email`, `Name`, `Groups`, `FacilityId`, `FacilityName`, `HasFacility`, `IsFacilityAdmin`, `AccessState`, `RequireFacilityId()`.
* Never read `HttpContext.User` or claims anywhere else.
* Never hard-code claim type names (`"facility"`, `"groups"`, `"userId"`). They come from `NhsnJwtSettings`.
* `NhsnUserContext` is computed from the validated principal only. It must never read or write the database, because authorization state has no stored copy that could drift.
* **The facility always comes from the token.** Facility-scoped work starts with `RequireFacilityId()`. A facility id that arrives in a route or body is never trusted: compare it with the token's facility using `OrdinalIgnoreCase` and reject a mismatch.

## Authorization

* Every route group calls `.RequireAuthorization("AuthenticatedUser")`. Never use `AllowAnonymous` on a facility-scoped route.
* `AccessState` (`Allowed`, `MissingFacility`, `MissingRequiredRole`) is returned by `/userinfo` so the UI can choose a screen. **The UI hiding a screen isn't authorization.**
* **FACADMIN enforcement is inconsistent** (D2). Until it is decided:
  * in new routes that **change** facility configuration, check `IsFacilityAdmin` in the service and refuse with 403;
  * don't invent a new policy or middleware on your own.

## Calling Link

* Link calls authenticate with the **system token** (`ICreateSystemToken` and `LinkTokenServiceSettings`, applied by `LinkApiClientBase` and LinkSdk).
* **Never** forward the user's NHSN JWT to Link, and never build Authorization headers by hand.
* `Authentication:AllowAnonymous` exists for local stacks only and must stay `false` in deployed environments.

## Secrets and Credentials

* Credentials the user enters (such as SFTP username and password) are **write-only**:
  * send them straight to the owning Link service;
  * never write them to the draft, any BFF table, logs or telemetry;
  * never return them in a response. Responses show only `hasCredentials`.
* Configuration secrets (`LinkTokenService:SigningKey`, connection strings, blob connection strings) come from App Configuration as Key Vault references. In `/app-config.yaml` they are `sensitive: true` with **no** `defaultValue`. `appsettings*.json` holds empty placeholders only.
* `PublicCertificatePem` is a public certificate; the private signing key never belongs to the BFF.

## Input Safety

* Sanitize string query and route parameters with `HtmlInputSanitizer.Sanitize()` / `SanitizeAndRemove()` before business logic, and before logging.
* Validate request bodies at the endpoint (shape and range) and in the service (state). Caps and patterns come from `FieldValidationRules`.
* Uploads (the Excel import): check the file is present, its extension and content type, and its size **before** parsing. Never trust cell content as formulas or paths.
* File serving (static assets, documents, query-plan templates, localization): serve only from **allow-lists** inside the configured directory. Never build a filesystem path from client input, and reject `..` or any path separator in names.
* Never pass client input into raw SQL. The only raw SQL is the parameterized write lock.
* Prefer UUIDs to sequential ids for identifiers exposed to clients, to avoid enumeration.

## CORS and Transport

* CORS comes only from the `CORS` section through `AddLinkCorsService`. Don't add CORS policies per endpoint, except the existing `HealthCheckPolicy` on `/health`.
* `AllowAllOrigins` is for Development and Docker only. Deployed environments list explicit `AllowedOrigins`.
* `RequireHttpsMetadata` is on outside Development. Don't relax it.
