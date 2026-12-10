# Link.UI sign-in on its own host

Link.UI has no sign-in of its own. It forwards `/api/*` to Admin.BFF and relies on Admin.BFF's
cookie session. When Link.UI is served from its own host (for example `dev-link-ui.nhsnlink.org`,
alongside Admin.UI on `dev-admin.nhsnlink.org`), two things have to hold for that to work.

## 1. Admin.BFF must see the Link.UI host

```
browser ──https://dev-link-ui/api/login──▶ Link.UI (YARP) ──Host: bff-svc──▶ Admin.BFF
                                                         X-Forwarded-Host: dev-link-ui
```

Link.UI's YARP proxy sends Admin.BFF's own address as `Host` and puts the browser's host in
`X-Forwarded-Host`. Admin.BFF builds the OpenID Connect `redirect_uri` from the request host, and
sets its correlation and session cookies on the host the browser called. Both have to be the
Link.UI host, so the callback lands where the cookies are.

Admin.BFF applies `X-Forwarded-Host` only for hosts listed in `ForwardedHeaders:AllowedHosts`
(`DotNet/Admin.BFF/Infrastructure/Extensions/Security/ForwardedHostTrust.cs`). With the list
empty it ignores the header, which is the behaviour every environment had before. A host that
is not listed is ignored, so a client cannot spoof one through the gateway.

Per environment, that means:

- a `ForwardedHeaders:AllowedHosts:N` row under the `LinkAdminBFF` label for the Link.UI host;
- `https://<link-ui-host>/api/signin-oidc` registered as a redirect URI on the app registration
  Admin.BFF signs in with.

Proxying with the original `Host` instead (YARP `RequestHeaderOriginalHost`) was not used. In the
Istio mesh the sidecar routes by `Host`, and a public host name does not match the Admin.BFF service.

## 2. The post-login landing needs no session

Admin.BFF's session cookie is `SameSite=Strict`. Sign-in ends with a redirect chain that starts on
the identity provider: callback, then `{origin}/dashboard`. Browsers withhold `Strict` cookies from
every request in a chain that started on another site, so the first `GET /dashboard` arrives
without the session even though the callback just set it.

Admin.UI never hit this: its `/dashboard` is a static page, and its later `/api/user` call starts
on its own site. Link.UI checks the session on the server before serving a page, so a gated
`/dashboard` redirected to `/api/login`, the identity provider signed the user straight back in,
and the loop never ended. Running locally hides it, because every port on `localhost` is one site.

So `/dashboard` is served without a session check (`SignInRules.IsLanding`). It reads the return
cookie (`link.ui.return`, `SameSite=Lax`, which the browser does send on that chain) and returns a
small page that navigates on to the target. That navigation starts on Link.UI's own site, so the
`Strict` cookie goes with it, and the target page's session check passes.
