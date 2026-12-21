# Authentication, authorization and security

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Authentication, Authorization and Security

## Authentication (Already Set Up; Don't Change It Casually)

* Requests come in with `Authorization: Bearer <NHSN JWT>`, which the App Gateway injects in production and the UI test harness mints in lower environments.
* The token is validated in `Program.cs` and `Infrastructure/Authentication` against the public key in `NhsnJwt:PublicKeyPem` (RSA or ECDSA P-256; the deprecated `NhsnJwt:PublicCertificatePem` is read only when the key setting is blank):
  * exactly one algorithm is accepted, derived from the key type (RS256 for RSA, ES256 for P-256);
  * the issuer is always checked, and the audience is checked when `NhsnJwt:Audience` is set;
  * the lifetime is checked with a two-minute clock skew;
  * `MaxTokenAgeMinutes` is optional and is enforced from the `iat` claim.
* `MapInboundClaims = false`. Claim names arrive exactly as issued.
* An expired or too-old token produces 401 with `Location` / `X-Expired-Token-Redirect-Url` when `ExpiredTokenRedirectUrl` is configured.
* Do not add authentication schemes, widen `ValidAlgorithms`, turn off issuer or lifetime validation, relax `RequireHttpsMetadata` outside Development, or accept a token from a query string or cookie.

## Identity and Facility Context

* Read identity **only** through `INhsnUserContext`: `ExternalUserId`, `Email`, `Name`, `Groups`, `FacilityId`, `FacilityName`, `HasFacility`, `IsFacilityAdmin`, `AccessState`, `RequireFacilityId()`.
* Never read `HttpContext.User`, `ClaimsPrincipal` or claims anywhere else (no `ClaimsPrincipal` in a service).
* Never hard-code claim type names. They come from `NhsnJwtSettings`.
* `NhsnUserContext` is computed from the validated principal only. It must never read or write the database, because authorization state has no stored copy that could drift.
* **The facility always comes from the token.** Facility-scoped work starts with `RequireFacilityId()`. A facility id that arrives in a route, query or body is never trusted: compare it with the token's facility using `OrdinalIgnoreCase` and reject a mismatch. A method that reads or writes another facility's data is a defect of the highest severity.

## Authorization

* Every facility-scoped route group calls `.RequireAuthorization("AuthenticatedUser")`. Never use `AllowAnonymous` on a facility-scoped route. Anonymous routes are limited to public static content.
* `AccessState` (`Allowed`, `MissingFacility`, `MissingRequiredRole`) is returned by `/userinfo` so the UI can choose a screen. **The UI hiding a screen isn't authorization.**
* A service that **changes** facility configuration checks `INhsnUserContext.IsFacilityAdmin` and refuses with 403 (throw `FacilityAdminRequiredException`; its handler writes the 403). Do not add an authorization policy or middleware for the facility-admin role on your own.

## Calling Link

* Link calls authenticate with the **system token** (`ICreateSystemToken` and `LinkTokenServiceSettings`, applied by `LinkApiClientBase` and LinkSdk).
* **Never** forward the user's NHSN JWT to Link, and never build Authorization headers by hand.
* `Authentication:AllowAnonymous` exists for local stacks only and must stay `false` in deployed environments.

## Secrets and Credentials

* Credentials the user enters (such as SFTP username and password) are **write-only**:
  * send them straight to the owning Link service;
  * never write them to the draft, any BFF table, logs, telemetry, source or `appsettings*.json`;
  * never return them in a response. Responses show only `hasCredentials`.
* Configuration secrets (signing keys, connection strings, blob connection strings) come from App Configuration as Key Vault references. In `/app-config.yaml` they are `sensitive: true` with **no** `defaultValue`. `appsettings*.json` holds empty placeholders only.
* The JWT key setting holds a public key; a private signing key never belongs to the BFF.

## Input Safety

* Sanitize string query and route parameters with `HtmlInputSanitizer.Sanitize()` / `SanitizeAndRemove()` before business logic, and before logging.
* Validate request bodies at the endpoint (shape and range) and in the service (state). Caps and patterns come from `FieldValidationRules`.
* Uploads: check the file is present, its extension and content type, and its size **before** parsing. Never trust cell content as formulas or paths.
* File serving (static assets, documents, query-plan templates, localization): serve only from **allow-lists** inside the configured directory. Never build a filesystem path from client input, and reject `..` or any path separator in names.
* Never pass client input into raw SQL. The only raw SQL is the parameterized write lock.
* Prefer UUIDs to sequential ids for identifiers newly exposed to clients, to avoid enumeration.

## CORS and Transport

* CORS comes only from the `CORS` section through `AddLinkCorsService`. Don't add CORS policies per endpoint, except the existing health-endpoint policy.
* `AllowAllOrigins` is for Development and Docker only. Deployed environments list explicit `AllowedOrigins`.
* `RequireHttpsMetadata` is on outside Development. Don't relax it.
