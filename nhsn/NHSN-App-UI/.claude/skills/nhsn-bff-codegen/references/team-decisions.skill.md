# Open team decisions

Detail file of the `nhsn-bff-codegen` skill. Read it when a rule here points at D1 to D6 or you touch known drift. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Open Team Decisions

Until each is decided, follow the interim rule.

| # | Decision | Interim rule |
|---|---|---|
| D1 | Migrate the existing gateway bypasses (Known Drift 1–2) to ports, or leave them as documented exceptions? | New code always uses ports. Leave the bypasses unless you are already changing them. |
| D2 | Enforce FACADMIN on the server for every non-`/userinfo` route through a policy? | Check `IsFacilityAdmin` in services that change facility configuration and return 403. Don't add a policy. |
| D3 | BFF tests in `DotNet/ServiceTests` or a new `nhsn/NHSN-App-BFF.Tests` project? | Use `DotNet/ServiceTests/{UnitTests,IntegrationTests}/NhsnAppBff/`. |
| D4 | Keep `Paged<T>` or move to the `AGENTS.md` shape? | Keep `Paged<T>`. Don't mix shapes. |
| D5 | Standardize error bodies on ProblemDetails, replacing `new { message }`? | New code uses ProblemDetails. |
| D6 | Should `ValidateConfiguration` check every `ServiceRegistry` URL the BFF calls? | Add any service URL you start calling. |
