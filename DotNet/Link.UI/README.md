# Link.UI (phase 1)

ASP.NET Core 8 MVC shell that merges toward a single Admin + Automation console.
Stack and styling follow **Automation.UI**; browser auth follows **Admin.BFF**.

## Run

From repo root (or this folder):

```bash
dotnet run --project DotNet/Link.UI --launch-profile http
```

Default URL: `http://localhost:5280`

Health: `GET /health`

## Report batches

One process owns an open report batch while its lease is unexpired (30 seconds, refreshed when the batch is saved). Startup recovery and the dispatch loop skip a batch whose owner lease is still in the future. A new process waits for that lease to expire before it cancels in-flight work. The saved concurrency cap is the most report runs in flight across open batches. A batch stores the cap it started with and will not run more than that. FHIR resource claims and cleanup reservations stay in this process. Do not run two Link.UI replicas that both execute runs. The lease does not share those claims.

Link.UI selects the Azure App Configuration label `Link Automation UI`, the same label Automation.UI selects. The OpenTelemetry service name and the Loki `component` label stay `LinkUI`.

Development profile sets `Authentication:EnableAnonymousAccess=true` so the shell is browsable without a proxy.
Use the `docker` launch profile (or compose later) when Tenant + Admin.BFF are up and Link bearer tokens are configured.

## Auth (Admin.BFF cookie contract)

**Choice for phase 1: keep Admin.BFF as a separate deploy unit**, and expose its auth HTTP API
same-origin on Link.UI via **YARP reverse proxy**.

Both the proxy and the server-side user chip use **`ServiceRegistry:AdminBffServiceUrl`**
(default `http://localhost:8063`). There is not a second destination setting.

| Browser path on Link.UI | Proxied to Admin.BFF |
|-------------------------|----------------------|
| `/api/login`            | `{AdminBff}/api/login` |
| `/api/user`             | `{AdminBff}/api/user` |
| `/api/logout`           | `{AdminBff}/api/logout` |
| `/api/{**catch-all}`    | `{AdminBff}/api/...` |

- Sign-in is required exactly when `Authentication:RequireBffSession` is true. That is this host's equivalent of the retired Admin.UI `authRequired` flag. `Authentication:EnableAnonymousAccess` only decides whether the shell is browsable when a session is not required. Link.UI does not probe Admin.BFF to discover whether `/api/login` is mapped.
- When sign-in is not required, `AuthController` Login redirects to the validated `returnUrl` or the dashboard, and Logout redirects to the dashboard. Neither action calls Admin.BFF, and the sidebar does not show a Login link.
- When sign-in is required, Login and the shell gate redirect to `/api/login`. The local page is stored in an HttpOnly, SameSite=Lax cookie (`link.ui.return`, ten minutes) and consumed once on `GET /dashboard`. `ReturnUrlRules` accepts only a same-site path.
- Admin.BFF registers those auth routes only when its own `Authentication:EnableAnonymousAccess` is false. A local compose BFF left in anonymous mode answers `/api/login` and `/api/user` with 404, which is why Login must not call that path unless sign-in is required.
- Admin.BFF sends the browser to `/dashboard` after login and `/logout` after logout. `/dashboard` needs no session: it returns a page that moves on to the stored return page, or Home. A redirect there would lose Admin.BFF's `SameSite=Strict` cookie and loop sign-in. `/logout` maps to Home.
- On a host of its own, Link.UI needs that host in Admin.BFF's `ForwardedHeaders:AllowedHosts`, the calling proxy in `ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks` when it is not loopback, and its `/api/signin-oidc` registered with the identity provider. See [dev-docs/link-ui-sign-in.md](../../dev-docs/link-ui-sign-in.md).
- The login proxy sets `Referer` to the Link.UI origin root so Admin.BFF's post-login redirect is `{origin}/dashboard` from every page. The return cookie, not Referer, restores the page the person left.
- Server-side user display uses `AdminBffUserService` (`HttpClient` to Admin.BFF `/api/user` with the browser `Cookie` header forwarded). An empty 200 body (Development Admin.BFF anonymous mode) stays signed out.
- `Authentication:RequireBffSession=true` redirects unauthenticated MVC requests to `/api/login`, whether or not anonymous access is enabled. If Admin.BFF cannot be reached, those pages return 503. The same flag closes the native automation routes (`/api/runs`, `/api/api-health-runs`) unless `Authentication:ApiBearer:Enabled` is true, and then only the bearer-protected routes stay open. Anonymous dev mode (`RequireBffSession` false and `EnableAnonymousAccess` true) leaves those routes open.
- `Authentication:EnableAnonymousAccess=false` with `RequireBffSession=false` returns 503 for everything except `/health` and `/api` (Automation.UI posture).
- Cookie `Domain` / `SameSite` and IdP redirect allow-lists must include the Link.UI origin when auth is required in a real environment. Admin.BFF cookies are `SameSite=Strict` and `Path=/`.
- `ForwardedHeaders:KnownProxies` is a list of IP addresses, and `ForwardedHeaders:KnownNetworks` is a list of CIDR ranges. When either is set, Link.UI trusts `X-Forwarded-For`, `X-Forwarded-Proto`, and `X-Forwarded-Host` only from those proxies. When neither is set, forwarded headers are accepted from any source and startup logs a warning. An entry that is not an IP address or a CIDR range stops startup.

This prefers **same-site reverse proxy** over embedding BFF auth into the MVC host, so Admin.BFF stays independently deployable.

## Tenants

**Choice: LinkSDK**, not Admin.BFF, for facility, census, and query dispatch. Those clients already speak the service APIs. Admin.BFF stays the browser session.

- **Tenants** lists facilities (`IFacilityServiceClient.GetFacilityListAsync`). A row opens the facility hub.
- The hub creates and updates facility identity (name, IANA timezone, optional 5-digit NHSN Org ID, vendor version). An empty NHSN Org ID is stored as none, and submissions use the facility id. The facility page shows a stored id. While `DMRP:Enabled` is true, scheduled reports are read-only because Tenant rejects a caller-supplied schedule. While it is false, daily/weekly/monthly measure ids are editable and must be unique across periods.
- Census (`ICensusServiceClient`) and query dispatch (`IQueryDispatchServiceClient`) panels create, update, and delete that facility's configuration. A missing `ServiceRegistry` URL leaves the panel as a configuration message and does not take down the identity form.
- `FacilityIdSettings:NumericOnlyFacilityId` defaults to false, matching Tenant. Set it true only when that Tenant rejects alphanumeric ids.
- Calls use the same LinkSDK bearer path as Automation.UI (`AddLinkSdk` + `ServiceRegistry` + `LinkTokenService`).

## Phase scope

In:

- MVC + Razor, static files, SignalR stub hub (`/hubs/link`)
- LinkSDK registration, env + Azure App Config hooks, health
- `--au-*` CSS tokens + Bootstrap + **left vertical nav**
- Home, tenant list, facility hub (identity, census, query dispatch)
- Automation runs dashboard and run detail. Summaries are read from Automation.UI's `automation_runs` collection. Live status proxies that process's `/hubs/runs` hub.

Out:

- Data acquisition and normalization panels, facility view, reports, logs, configuration, system pages
- Product landing dashboard
- Automation new-run launch, scenarios, configuration editors, metrics, API health, and cleanup
- No changes to Automation.UI or Web/Admin.UI behavior beyond solution registration

## Solution

Project: `DotNet/Link.UI/Link.UI.csproj`  
Tests: `DotNet/Link.UI.Tests`  
Registered in `link-cloud.sln` as **Link.UI** and **Link.UI.Tests**.
