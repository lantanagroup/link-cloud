# Observability

.NET service logs carry two Loki labels and one JSON property.

| Field | Where it goes | Meaning |
| --- | --- | --- |
| `app` | Loki label | The deployment. |
| `component` | Loki label | The service. |
| `MachineName` | JSON property | The machine name. In Kubernetes this is the pod name. |

`MachineName` is not a Loki label. `propertiesAsLabels` stays `app` and `component`.

Loki stores each event as JSON. To select one pod:

```
| json | MachineName="..."
```

App Configuration sets `Serilog:Using:0` and `Serilog:Using:1` to the console and Grafana Loki sinks. It does not set `Serilog:Enrich`. The machine-name enricher is `Serilog:Using:2` in each service's `appsettings.json`, and `WithMachineName` is under `Serilog:Enrich`.

`Serilog.Settings.Configuration` also loads referenced assemblies whose names contain `Serilog`, so a `Serilog:Using:2` row replaces the explicit entry and still leaves `WithMachineName` in place while the package is referenced. A `Serilog:Enrich:0` row would replace `WithMachineName`.

The package is `Serilog.Enrichers.Environment`. Each service loads it with `ReadFrom.Configuration`. Automation.UI's console fallback, used when no Grafana Loki URI is set, calls `WithMachineName` in code because that branch does not read configuration.
