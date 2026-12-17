# Configuration and DI

Detail file of the `nhsn-bff-codegen` skill. Read it when you add a settings class, a config key or a registration. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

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
* Consume settings as `IOptions<T>` and read `.Value` once in the constructor.
* Every key gets a working default in `appsettings.json`. Local overrides go in `appsettings.Development.json` and `appsettings.Docker.json`.
* A key with **no safe default** is checked in `ValidateConfiguration` (`Program.cs`, skipped in Development and Docker).
* New required keys go in `/app-config.yaml` under the `NHSNAppBFF` service, with `required` stated explicitly. Prefer `required: false` with a `defaultValue`.
* Secrets are `sensitive: true`, have no `defaultValue`, and are Key Vault references in App Configuration. Never commit a real value to `appsettings*.json`.
* Azure App Configuration outranks environment variables, so an env var is silently ignored for any key the store defines.
* Don't use data-annotation options validation; use defaults plus `ValidateConfiguration`.

## Lifetimes

| Lifetime | Use for |
|---|---|
| Scoped (default) | Services, gateways, stores, `INhsnUserContext`, `IFacilityWriteLock`. They depend on the request's user and `NhsnAppDbContext`. |
| Singleton | Stateless or cached components: raw clients, `IReportBlobStorageClient`, `IReferenceDataService`. They must not depend on anything scoped. |
| Transient | `IApi` endpoint classes only. |

Register a service next to its peers in `Program.cs`, in the same `AddScoped<IX, X>()` style. Gateways go in `LinkGatewayRegistration`. Don't introduce assembly scanning or extension methods for each feature.
