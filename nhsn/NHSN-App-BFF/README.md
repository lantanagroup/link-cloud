# NHSN-App-BFF

## Overview

`NHSN-App-BFF` is the backend-for-frontend foundation for the NHSN App integration proof-of-concept described by the `nhsn-app-web-component-poc` ADR.

This project is intentionally separate from the existing Link `Account` service. The Account service governs Link Admin UI access, while `NHSN-App-BFF` resolves facility-facing NHSN App user context for the embedded NHSNLink experience.

## Core responsibilities

- Validate incoming JWTs (RS256 or ES256) using the NHSN gateway's configured public key.
- Require JWT bearer authentication for all authenticated NHSNLink operations.
- Resolve the effective user from the authenticated JWT principal.
- Persist minimal NHSNLink user-observation records in SQL Server for auditability and troubleshooting.
- Derive FACADMIN authorization and facility context from the validated JWT.
- Persist mutable onboarding state for facilities.
- Expose a `/userinfo` endpoint that returns the normalized UI initialization payload.

## Why this project exists

The NHSN App integration needs a backend that can answer a question like:

> Who is the current NHSNLink user and do they have facility-facing access inside NHSNLink?

That cannot be solved entirely in the UI because:

- the App Gateway injects the JWT on the backend request path,
- the FACADMIN role and facility context come from the validated JWT,
- the UI needs a server-shaped user context anyway.

As a result, the UI initializes from `/api/nhsn-app-bff/userinfo`, not from direct JWT parsing.

## Data model

The initial SQL schema is intentionally small:

### `Users`
- `Id`
- `ExternalUserId`
- `Email`
- `Name`
- `GroupsRaw`
- `FacilityId`
- `LastAccessedOn`
- audit fields

### `Facilities`
- `Id`
- `FacilityId`
- `IsOnboarded`

## JWT validation

JWT validation is performed against the NHSN gateway's public key and the configured issuer. The key
fixes the one algorithm a token may use:

| Key | Accepted algorithm | Used by |
|---|---|---|
| RSA, 2048 bits or more | RS256 only | The NHSN gateway |
| P-256 ECDSA | ES256 only | The NHSN App UI's test harness, in lower environments and locally |

A token cannot choose its own algorithm: an RSA key never accepts PS256 or HS256, and an EC key never
accepts RS256.

`NhsnJwt:PublicKeyPem` holds the key as a PEM `PUBLIC KEY` (SubjectPublicKeyInfo) block. Deployed
environments supply it from Azure App Configuration as a Key Vault reference; locally it comes from
`docker-compose.yml` or the Aspire AppHost. Given the gateway's certificate, take the key out of it:

```powershell
openssl x509 -in nhsn-gateway.pem -pubkey -noout
```

The BFF rejects at startup anything else in that setting: a certificate, a private key, an RSA key
under 2048 bits, or an EC key on another curve. The error names what it found.

The key carries no `kid` the BFF matches on. A token's `kid`, if it has one, is ignored; the BFF logs
its key's RFC 7638 JWK thumbprint as `SigningKeyId`.

### Deprecated: `NhsnJwt:PublicCertificatePem`

The BFF used to take a certificate. It only ever used the public key in it: the certificate's dates,
chain and subject were never checked. `NhsnJwt:PublicCertificatePem` is still read, for a certificate
or a public key, when `NhsnJwt:PublicKeyPem` is blank, and the BFF logs a warning at startup when it
is. It is removed once every environment sets `NhsnJwt:PublicKeyPem`.

## Lower-environment signed JWT flow

The standalone `NHSN-App-UI` shell can mint lower-environment bearer JWTs using a configured private key and issuer. Those JWTs are sent to the BFF through the normal `Authorization: Bearer ...` header so lower-environment testing follows the same authentication shape used in production.

## `/userinfo` endpoint contract

Endpoint:

- `GET /api/nhsn-app-bff/userinfo`

Expected response includes:

- `AccessState`
- `Email`
- `Name`
- `IsFacilityAdmin`
- `IsOnboarded`
- `FacilityId`
- `Groups`
- `AvailableNavigation`

The UI uses this to determine whether to render no-access, missing-facility, onboarding, or configuration states.

## Onboarding tasks (Phase 2, auto-save)

The v4 dashboard's nine tasks are served under `/api/nhsn-app-bff/onboarding/tasks`. `GET /onboarding` keeps returning the Phase 1 draft envelope.

| Route | What it does |
|---|---|
| `GET /onboarding/tasks` | Every task's derived status (`NotAvailable`, `Ready`, `InProgress`, `Recheck`, `Complete`, `NeedsAttention`) and re-check reason. `NeedsAttention` is an unfinished task whose connection test, census pull or census review failed or ran against values that have since changed. BFF tables only; no Link call. |
| `GET /onboarding/tasks/{task}` | The task's values (the draft while incomplete, otherwise read back from the owning Link service), `rowVersion` and evidence. |
| `PUT /onboarding/tasks/{task}` | The UI's debounced auto-save. `If-Match: "<rowVersion>"` is required once the task has been saved. 400 = a malformed `If-Match` or a body that isn't a JSON object; 422 = a value in a bad format, nothing saved. 412 = another tab or person saved first. Complete values are written to Link and the task is marked Complete in the same save; changing a Complete task's values resets the Complete tasks that depend on it. |
| `POST /onboarding/tasks/server/test-connection` | Tests the saved server values and records the result against their hash. Takes `If-Match`. |
| `POST /onboarding/tasks/poi/census-pull` | Writes the six list ids to Data Acquisition (it can only read configured lists; they stay inert until enrollment arms Census), then reads all six lists in one Data Acquisition call and keeps them in memory for 30 minutes (the snapshot the results table pages from; saving new list ids drops it). Takes `If-Match`. One list that can't be read fails that call, so it is a 200 with `allListsFound: false`, `failedListKey` and no per-list counts; Data Acquisition's own error text is logged, never returned. |
| `GET /patients-of-interest/lists/{listKey}/export` and `GET /patients-of-interest/lists/export` | Epic census downloads, built from the snapshot above. One list is a CSV of FHIR patient ID, last name and first name; the second route is a zip of the six CSVs. Both files start with a byte-order mark so Excel reads accented names, and a cell starting with `=`, `+`, `-` or `@` gets a leading apostrophe so a name cannot run as a formula. The files come from the shared `IExportFileService` (CSV and zip), which any page's download can use; the census service only chooses columns and file names. Each download logs the facility, list and patient count, never a name. 404 for an unknown list; 424 when there is no snapshot and the EHR cannot be read. |
| `POST /onboarding/tasks/poi/census-review` | Records the reviewer's answer (`Valid`, `DoesNotMatch`, `NeedsApprover`) and a census-accuracy acknowledgement. Takes `If-Match`. |
| `POST /onboarding/tasks/{test|status}/completion` | Completes Test FHIR Reports (a report exists) or FHIR Report Status (a report is marked accurate). |
| `PUT /onboarding/vendor` | Sets the facility's EHR vendor (`{ "vendor": "Epic" }`), which makes Facility Details available. Written to Tenant at once when Facility Details is complete, otherwise when it completes. Switching vendor resets the Complete tasks that depend on it (Patients of Interest, MRN Rules when its samples come from the census, Test, Status). No `If-Match`, and no task's `rowVersion` changes. The vendor is not a Facility task value: a Facility save ignores any `vendor` it is sent. A value that isn't a vendor (`{ "vendor": 7 }`) is a 422 with `vendor: invalidOption`. |
| `PUT /onboarding/facility-name` | Renames the facility (`{ "facilityName": "St Mary's North" }`; trimmed, 1-100 characters, no `<`, `>`, control or format characters; 422 otherwise, including for `null`). Stored on the `Facilities` row (migration `AddFacilityName`) and returned by `/userinfo` in place of the token's name. Written to Tenant at once when Facility Details is complete, otherwise when it completes. No `If-Match`; changes no task and resets nothing. 204 on success: it has nothing to return, unlike the other `PUT`s, which answer 202 with the tasks' statuses. |

`{task}` is one of `facility`, `server`, `hsloc`, `encounter`, `poi`, `identity`, `mrn`, `test`, `status` (case-insensitive); any other value is a ProblemDetails 404 with `errorCode: unknownTask`. Every write requires FACADMIN (403 otherwise) and runs under the facility write lock (409 while another save is in flight). Validation is split in two: **400** means the request itself can't be read (malformed JSON, a missing required property, a bad `If-Match`), and **422** means it was read but a value breaks a field rule (`ValidationProblem` keyed by field, with an error code). Field errors and 409s carry stable codes the UI translates as `onboarding:tasks.errors.<code>`.

State lives in the `OnboardingTask` table, one row per facility and task (migration `AddOnboardingTask`). The rules are in `Application/Services/Onboarding/Tasks`: `OnboardingTaskGraph` (prerequisites and dependents), `OnboardingTaskSave` (the save state machine) and one `*TaskHandler` per auto-saved task (validation, hash, Link read and write). `OnboardingTaskService` serves the task routes and `FacilitySettingsService` the vendor and facility-name routes; both load and save rows through `OnboardingTaskStore` and stage reset withdrawals through `OnboardingResetEffects`.

## Localization API and runtime resources

The BFF serves localization resources to the UI at runtime so language files can be updated without rebuilding UI assets.

### Endpoint

- `GET /api/localization/{locale}/{namespaceName}`

Supported namespaces:

- `common`
- `onboarding`
- `configuration`

Default source-controlled fallback files are stored in:

- `Localization/en-US/common.json`
- `Localization/en-US/onboarding.json`
- `Localization/en-US/configuration.json`

### Configuration

- `Localization:ResourceDirectory`
- Environment override: `Localization__ResourceDirectory`

Default value is `Localization` (relative path). Relative paths are resolved from application content root; absolute paths are also supported.

Fallback chain behavior:

- requested locale (for example `es-MX`)
- neutral locale when available (for example `es`)
- final fallback `en-US`

If a translated key is missing in the requested locale, the English value from `en-US` is used.

### Container mounted-volume override

When `Localization__ResourceDirectory` points to a mounted path, files in that path become the active runtime resources.

```yaml
env:
  - name: Localization__ResourceDirectory
    value: /app/localization

volumeMounts:
  - name: localization
    mountPath: /app/localization
    readOnly: true

volumes:
  - name: localization
    configMap:
      name: nhsnlink-localization
```

For larger independently managed resource sets, a persistent volume or other mounted source may be preferable to a ConfigMap.

### Adding localization content

1. Add a locale folder (for example `Localization/es-MX/`).
2. Add namespace files (`common.json`, `onboarding.json`, `configuration.json`) using the same key structure as `en-US`.
3. Keep JSON payloads as objects and do not include executable/script content.
4. For additional namespaces beyond the initial three, update both backend allow-list handling and UI namespace configuration together.

### Worksheet downloads

- `GET /api/nhsn-app-bff/worksheets/{worksheetId}?locale={locale}`

There are two kinds of download: the full worksheet (`full`), and one step's worksheet (`server-connection`, `hsloc-mappings`, `encounter-mappings`, `patient-of-interest`, `facility-identity`). Both come from one template per vendor, `StaticAssets/worksheets/full_worksheet_epic.xlsx` and `full_worksheet_cerner.xlsx`: `full` is the whole file, and a step's worksheet is the same file with only that step's tabs left (`hsloc-mappings` keeps `_hslocCodes` too, for its dropdown). The facility's vendor picks the template. `full`, `patient-of-interest` and `facility-identity` return 400 until a vendor is chosen; the other steps' tabs are the same in both templates, so they use the Epic one until then.

`locale` is optional and defaults to `en-US`. If `Localization/<locale>/worksheets/` has the template's text file, the download is in that language; otherwise it is in `en-US`. There is no other fallback: `es-MX` with no `es-MX` file is served in `en-US`, not `es`. The response's `Content-Language` names the language served.

Each download is built from two parts:

- the vendor's template, which keeps the layout, dropdowns, formulas, tables and data tabs;
- that template's text file, `Localization/<locale>/worksheets/full-worksheet-<vendor>.json`, shaped `{ "sheets": { "<tab name>": { "<A1 address>": "<text>" } } }`.

The text is filled first and the file cut to the step's tabs after, so one text file per vendor and language serves every download. Only the named cells are rewritten (as inline strings, in place in the sheet XML), an Excel table's column names follow its translated header cells, and a template's `_meta` tab, if it has one, gets the served locale in its `locale` row. A translated file may give only some cells; the rest keep their `en-US` text. `en-US` must exist for both templates.

To change a template, update the `.xlsx`, then update `Localization/en-US/worksheets/full-worksheet-<vendor>.json` to match its text and each translated file to the same cells. A new tab also needs its name in `NhsnAppConstants.WorksheetTabs` and, if a step downloads it, an entry in the catalog in `WorksheetDownloadService`.

A returned worksheet is read by tab name and cell address, never by the text in a cell, so every label may be translated, including the field labels in column A of the `server_info` and `patient_of_interest` tabs. On those two tabs the values are in `B4:B11`, one per row, and the vendor's template decides what each row holds (on `patient_of_interest`, Epic's FHIR list IDs or Cerner's SFTP settings). Because the reader depends on position, moving, inserting or removing a row or column in a template changes what it reads: change the reader in the same change.

Never translate tab names, dropdown values or formula cells: the reader finds tabs by name, and the formulas compare against the English dropdown values. The download fails (500) if a text file names a formula cell, a tab the template lacks, or a cell with no content in the template.

### HSLOC codes in the worksheets

- `PUT /api/nhsn-app-bff/worksheets/hsloc-codes` (no body)

The HSLOC tab's dropdown lists the codes saved in each template's `_hslocCodes` tab (code, location, CDC label), through the `HslocCodes` name. Downloads never call Normalization. When a new HSLOC version is loaded into Normalization, call this endpoint: it reads Normalization's active codes once and rewrites `_hslocCodes` in both templates. It returns 202 with `{ "codeCount": n, "worksheets": [...] }`, 502 when Normalization fails or returns no active codes (the templates are left as they were), and 503 when a template is missing.

The templates are files under the content root, so an update made on a running container lasts until the image is redeployed and applies to that instance only. To make an update permanent, call the endpoint locally and commit the two `.xlsx` files.

## Configuration

### Required app settings

The JWT validation settings below have no file-based defaults. Docker Compose supplies them as
environment variables for the local stack; deployed environments must provision them in Azure App
Configuration under either no label or the exact service label `NHSNAppBFF`:

| Setting | Docker Compose environment variable | Azure App Configuration key | Required |
|---|---|---|---|
| Accepted JWT issuer | `NhsnJwt__Issuer` | `NhsnJwt:Issuer` | Yes |
| JWT signature validation public key | `NhsnJwt__PublicKeyPem` | `NhsnJwt:PublicKeyPem` | Yes (or the deprecated `NhsnJwt:PublicCertificatePem`) |

`PublicKeyPem` is the public key used to validate signatures, not the private key used by the test
harness to sign JWTs.

### Azure App Configuration support

This project follows the same platform pattern used by other backend services and already calls:

- `builder.AddExternalConfiguration(NhsnAppConstants.ServiceName)`

in `Program.cs`.

That is the standard extension method used across the platform to enable Azure App Configuration support.

To enable Azure App Configuration for this service:

- set `ExternalConfigurationSource` to `AzureAppConfiguration`
- provide `ConnectionStrings:AzureAppConfiguration`
- optionally configure `SecretManagement`/Key Vault-related values the same way other platform services do

This allows the BFF to start with local file-based configuration and later move to centralized configuration without changing the service startup flow.

#### Connection string
- `ConnectionStrings:DatabaseConnection`
- `ConnectionStrings:AzureAppConfiguration` (when using Azure App Configuration)

#### External configuration source
- `ExternalConfigurationSource`

#### Secret management
- `SecretManagement:Manager`
- `SecretManagement:ManagerUri`

#### JWT settings
- `NhsnJwt:PublicKeyPem` (or the deprecated `NhsnJwt:PublicCertificatePem`)
- `NhsnJwt:Issuer`
- optional `NhsnJwt:Audience`
- optional `NhsnJwt:MaxTokenAgeMinutes`
- optional `NhsnJwt:ExpiredTokenRedirectUrl`
- claim mapping keys such as `EmailClaimType`, `UserIdClaimType`, etc.

### Token renewal behavior

The BFF validates JWT signature, issuer, lifetime, and optionally a maximum token age when `NhsnJwt:MaxTokenAgeMinutes` is configured.

If the JWT is expired or exceeds the configured maximum token age, the BFF can emit a configurable renewal redirect URL using `NhsnJwt:ExpiredTokenRedirectUrl`.

- If the configured URL contains `{redirectUrl}`, the BFF replaces that token with the current request URL.
- Otherwise, the BFF appends `redirectUrl=<current request url>` as a query parameter.

## EF Core migrations

This project includes EF migrations that create and evolve the foundational schema for:

- users
- facilities

The repo guidance requires migrations for persisted EF entities, so schema changes should always be accompanied by a new migration.

## Running locally

### Development
1. Set `ConnectionStrings:DatabaseConnection`
2. Optionally set `ExternalConfigurationSource=AzureAppConfiguration` and `ConnectionStrings:AzureAppConfiguration` if you want to use centralized configuration
3. Ensure `NhsnJwt:Issuer` and `NhsnJwt:PublicKeyPem` are configured
4. Run the project
5. Call `/api/nhsn-app-bff/userinfo` with a signed bearer JWT

### Migration behavior

This service follows the same `AutoMigrate` pattern used by other SQL-backed Link services.

- `AutoMigrate: true` in development/docker enables startup execution of EF migrations
- `AutoMigrate: false` can be used in environments where schema is managed separately

The BFF calls `app.AutoMigrateEF<NhsnAppDbContext>()` before seed logic runs, so the `Users` and `Facilities` tables should exist before seed data is inserted when `AutoMigrate` is enabled.

## Relationship to the UI project

`NHSN-App-UI` does not own roles. It asks this service for normalized facility-facing user context.

That means the component startup flow is:

1. render `NHSNLink`
2. call `/userinfo`
3. receive normalized context
4. render no-access, onboarding, or configuration behavior based on JWT-derived access and facility onboarding state

## Foundation intent

This project is a framework/foundation, not the full facility configuration product. It establishes:

- authentication shape
- identity resolution
- FACADMIN/facility-context interpretation
- facility onboarding state
- the UI initialization contract

Future work can expand this foundation with richer onboarding state, facility relationships, audit history, and configuration orchestration.
