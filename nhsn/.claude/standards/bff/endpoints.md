# Endpoints

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Endpoints

## Shape

```csharp
// <Which UI step / screen this serves, and anything non-obvious about where its data lives.>
public class WidgetsEndpoints : IApi
{
    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup("/api/nhsn-app-bff/widgets")
            .WithTags("Widgets")
            .RequireAuthorization("AuthenticatedUser");

        group.MapGet("/", async (IWidgetService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetAsync(cancellationToken)))
            .WithName("GetWidgets")
            .Produces<IReadOnlyList<Widget>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("…")
            .WithDescription("…");
    }
}
```

Register it in `Program.cs` next to the others: `builder.Services.AddTransient<IApi, WidgetsEndpoints>();`.

## Routes

* Base path: `/api/nhsn-app-bff/<resource>`. Resource names are **plural**, **lowercase** and **hyphenated** nouns.
* Show hierarchy with sub-paths (`/reports/{reportId}/patients`). Use query parameters for filtering and paging.
* Don't add `/v1`. Don't add routes or groups outside `/api/nhsn-app-bff`.
* **No `{facilityId}` in new routes.** The facility always comes from the token through `INhsnUserContext.RequireFacilityId()` in the service.

## Group and Route Metadata

* `.WithTags("<PascalResource>")`: one tag per endpoint class, never a generic service-wide tag, never shared across endpoint classes.
* `.RequireAuthorization("AuthenticatedUser")` on every facility-scoped group.
* Every route has:
  * `.WithName("<Verb><Resource>")`, unique and PascalCase;
  * `.Produces<T>(status)` for each success shape, plus `.ProducesProblem(401)`;
  * `.ProducesValidationProblem()` when the route validates input;
  * `.ProducesProblem(404/409/502)` when those can happen;
  * `.WithSummary(...)`, and `.WithDescription(...)` covering semantics a caller could get wrong ("Replaces the whole set — not an append", "status is always Pending here"). Do not use `WithOpenApi`.

## Handlers

* Handlers are inline lambdas. They inject **the Application service** and `CancellationToken`, and nothing else from Infrastructure or Persistence. Never inject a gateway or `NhsnAppDbContext` (NB3).
* No business logic. A handler binds input, does cheap shape validation, calls the service once, and maps the result to a status code.
* **No `try/catch`.** Domain exceptions are translated by `IExceptionHandler`s (see `errors-logging.md`).
* Pass string query and route values through `HtmlInputSanitizer.Sanitize()` or `SanitizeAndRemove()` before they reach the service.
* An endpoint class matches one service; do not put a second feature area in it.

## Status Codes

| Operation | Result |
|---|---|
| GET one | `Results.Ok(x)`; `Results.NotFound()` when the service returns `null` |
| GET list or search | `Results.Ok(list)` or `Results.Ok(Paged<T>)`; **200 with an empty list** when nothing matches, never 204 or `null` |
| PUT (update or replace) | `Results.Accepted()` or `Results.Accepted(value: x)` |
| POST that creates an addressable resource | `Results.Created(location, safeRepresentation)` |
| POST that is processing only | `Results.Ok(result)` or `Results.NoContent()` |
| DELETE | `Results.NoContent()` |
| Invalid input | `Results.ValidationProblem(errors)` where `errors` is a `Dictionary<string, string[]>` keyed by camelCase field name |
| Service returns a status enum | a `switch` expression mapping each value to `Results.*`, ending with `_ => Results.Problem(statusCode: 500)` |
| Downstream Link failure | automatic **502** through `LinkServiceExceptionHandler`; don't map it yourself |

Error bodies are ProblemDetails (`Results.Problem` / `Results.ValidationProblem`), never `new { message = … }` and never `ex.Message` (NB13).

## Validation at the Endpoint

* Use a `private static Dictionary<string, string[]> Validate(TRequest request)` in the endpoint class for shape and range checks (required fields, counts, list caps).
* Numeric caps and patterns come from `FieldValidationRules`, or from a named constant in the endpoint's constants class for endpoint-only limits (NB14).
* Rules that depend on state belong in the service (see `services-models.md`, Validation).
* Validation errors are keyed by camelCase field name. Do not redefine a cap or pattern locally.

## Paging

* The query parameters are `page` (default 1) and `pageSize` (default 10). Clamp them at the endpoint: `page < 1 ? 1 : page` and `Math.Clamp(pageSize, 1, <maximum page size constant>)`.
* BFF list responses use `Application/Models/Paged<T>`: `{ items, page, pageSize, totalCount }`. Do not mix it with the repository-wide `records` + `metadata` shape inside the BFF; the UI depends on the BFF shape.

## Files

* Uploads take an `IFormFile`. Return 400 when it's missing, and check type and size before parsing.
* Downloads use `Results.File(stream, contentType, fileName)`. Contents come only from allow-listed assets or Link, never from a path the client supplies. Stream large files rather than buffering them fully in memory.
