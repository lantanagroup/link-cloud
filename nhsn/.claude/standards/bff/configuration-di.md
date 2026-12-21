# Configuration and DI

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Configuration and DI

## Settings Classes

```csharp
namespace LantanaGroup.Link.Nhsn.App.Bff.Settings;

// <What this governs.>
public class WidgetSettings
{
    public const string SectionName = "Widget";

    // <Why this default, and what it trades off.>
    public int TimeoutMs { get; set; } = 5000;
}
```

* Bind with `services.Configure<WidgetSettings>(configuration.GetSection(WidgetSettings.SectionName))`. Settings used only by gateways are bound in `LinkGatewayRegistration`; all others in `Program.cs`.
* Consume settings as `IOptions<T>` and read `.Value` once in the constructor. Do not use `IOptionsSnapshot` or `IOptionsMonitor`.
* Every key gets a working default in `appsettings.json`. Local overrides go in `appsettings.Development.json` and `appsettings.Docker.json`.
* A key with **no safe default** is checked in `ValidateConfiguration` (`Program.cs`, skipped in Development and Docker).
* Every `ServiceRegistry` URL for a Link service the BFF starts calling is added to `ValidateConfiguration` in the same change, so a missing URL fails at startup instead of on first use. Validate the configuration strings directly; never resolve a Link client or read an `*ApiUrl` property inside the check.
* New required keys go in `/app-config.yaml` under the `NHSNAppBFF` service, with `required` stated explicitly. Prefer `required: false` with a `defaultValue`.
* Secrets are `sensitive: true`, have no `defaultValue`, and are Key Vault references in App Configuration. Never commit a real value to `appsettings*.json`.
* Azure App Configuration outranks environment variables, so an env var is silently ignored for any key the store defines.
* Don't use data-annotation options validation; use defaults plus `ValidateConfiguration`.
* Give each default a comment saying why that value.

## Lifetimes

| Lifetime | Use for |
|---|---|
| Scoped (default) | Services, gateways, stores, `INhsnUserContext`, `IFacilityWriteLock`. They depend on the request's user and `NhsnAppDbContext`. |
| Singleton | Stateless or cached components: raw clients, blob clients, reference-data caches. They must not depend on anything scoped (a captive dependency). |
| Transient | `IApi` endpoint classes only. |

Register a service next to its peers in `Program.cs`, in the same `AddScoped<IX, X>()` style. Gateways go in `LinkGatewayRegistration`. Don't introduce assembly scanning or extension methods for each feature, and don't register outside those two places.
