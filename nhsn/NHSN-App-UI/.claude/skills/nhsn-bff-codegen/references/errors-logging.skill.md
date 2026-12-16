# Error handling and logging

Detail file of the `nhsn-bff-codegen` skill. Read it when you add a failure mode, change a status code or write log calls. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Error Handling

## How Errors Flow

```text
service / gateway throws a typed exception
        ▼
app.UseExceptionHandler()  →  registered IExceptionHandlers, tried in registration order
        ▼
matching handler: set status, log if needed, IProblemDetailsService.TryWriteAsync(ProblemDetails)
        ▼
anything unmatched → ProblemDetails 500 with traceId (Shared AddProblemDetailsService)
```

Endpoints and services **don't catch exceptions to turn them into status codes.** The one exception is collecting per-section errors on the import path (see Onboarding Writes).

## Adding a Failure Mode

1. **Exception.** Add `public class <Meaning>Exception : Exception` to `Domain/Exceptions/`. Name it after what happened (`FacilityWriteLockTimeoutException`, `InvalidFhirConfigurationException`), and give it read-only properties for everything the handler needs (ids, limits, the downstream service). Build the message in the constructor.
   * Don't throw `InvalidOperationException`, `ArgumentException` or `Exception` for anything a client or a downstream service can cause. Those are for programmer errors and become 500s.
2. **Handler.** Add `public sealed class <Meaning>ExceptionHandler : IExceptionHandler` to `Infrastructure/Errors/`:
   ```csharp
   // <Why this status and not 500.>
   public sealed class WidgetConflictExceptionHandler : IExceptionHandler
   {
       private readonly IProblemDetailsService _problemDetailsService;

       public WidgetConflictExceptionHandler(IProblemDetailsService problemDetailsService)
       {
           _problemDetailsService = problemDetailsService;
       }

       public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
       {
           if (exception is not WidgetConflictException conflict)
           {
               return false;
           }

           httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
           return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
           {
               HttpContext = httpContext,
               Exception = conflict,
               ProblemDetails = new ProblemDetails
               {
                   Status = StatusCodes.Status409Conflict,
                   Title = "<Short, user-safe sentence.>",
                   Detail = "<What to do next.>"
               }
           });
       }
   }
   ```
3. **Register** it in `Program.cs` with `builder.Services.AddExceptionHandler<…>()`. Put it **before** `LinkServiceExceptionHandler`, which stays last of the specific handlers.
4. **Document** the status on the affected routes with `.ProducesProblem(<status>)`.

## Status Mapping

| Cause | Status | Notes |
|---|---|---|
| Client input fails a shape or range check | 400 | `Results.ValidationProblem` at the endpoint |
| Not authenticated or token expired | 401 | Handled by JWT bearer events; may carry the renewal redirect headers |
| Authenticated but not allowed | 403 | |
| Single resource not found | 404 | The endpoint maps a `null` |
| Another save for this facility is in progress | 409 | `FacilityWriteLockTimeoutException` |
| A Link service failed | **502** | `LinkServiceException`. Never 500, so a Link outage doesn't look like a BFF bug. |
| A dependency or local resource is unavailable | 503 | For example the document or localization directory |
| Anything unexpected | 500 | Only as the fallback; never thrown on purpose |

## What May Reach the Browser

* `Title` and `Detail` are short, user-safe sentences.
* `Extensions` carry correlation data only, such as `downstreamService`, `downstreamStatusCode` and `downstreamTraceId`.
* **Never** send downstream response bodies, request URLs, stack traces, connection strings, file paths or configuration values. Downstream bodies can contain configuration detail, so the handler logs them instead.
* `ProblemDetails:IncludeExceptionDetails` stays `false` outside local development.

---

# Logging

* Use `ILogger<T>` injected through the constructor, with message templates and **named properties**. Never use string interpolation in log calls. Both house styles are fine:
  * a sentence: `"Updated Tenant facility {FacilityId}."`
  * key/value pairs for diagnostics: `"Link call failed. Service={Service}; Operation={Operation}; Status={StatusCode}; …"`
* Always include `{FacilityId}` on facility-scoped events. Include the downstream trace id when you have it.
* Pass the exception as the first argument (`LogError(ex, …)`). Don't log `ex.Message` by itself.
* **Sanitize** every user-supplied string before logging it, using `HtmlInputSanitizer.SanitizeAndRemove(value)`. SAST checks for this.
* **Never log** JWTs or the Authorization header, SFTP or other credentials, MRNs, patient names or identifiers, or raw request or response bodies. The one exception is the downstream body inside `LinkServiceExceptionHandler`, which is already there.
* Log a failure **once**, where it's handled. Gateways don't log failures that `LinkServiceExceptionHandler` will log.

| Level | Use for |
|---|---|
| `Debug` | Per-row, per-patient and per-resource loops. `Information` on a hot path is treated as a defect. |
| `Information` | Successful state changes (created, updated, migrated, requested) |
| `Warning` | Data skipped, unmatched or malformed, or a recoverable fallback taken. Say what the BFF did instead. |
| `Error` | A failure that becomes a 5xx. Usually logged once, in the handler. |

* Serilog is configured once in `Program.cs` (excluding `/health` and `/swagger`, enriched from the log context and span). Don't add sinks, enrichers or `LoggerConfiguration` for each feature. Change levels in the `Serilog` configuration section.
