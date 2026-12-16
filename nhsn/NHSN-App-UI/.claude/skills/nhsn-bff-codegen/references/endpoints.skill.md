# Endpoints

Detail file of the `nhsn-bff-codegen` skill. Read it when you add or change a route, its metadata, a handler or a status code. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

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
            .WithOpenApi(operation =>
            {
                operation.Summary = "…";
                operation.Description = "…";
                return operation;
            });
    }
}
```

Register it in `Program.cs` next to the others: `builder.Services.AddTransient<IApi, WidgetsEndpoints>();`.

## Routes

* Base path: `/api/nhsn-app-bff/<resource>`. Resource names are **plural**, **lowercase** and **hyphenated** nouns (`encounter-mappings`, `patients-of-interest`).
* Show hierarchy with sub-paths (`/reports/{reportId}/patients`). Use query parameters for filtering and paging.
* Don't add `/v1`. Don't add new groups outside `/api/nhsn-app-bff`.
* **No `{facilityId}` in new routes.** The facility always comes from the token through `INhsnUserContext.RequireFacilityId()` in the service.

## Group and Route Metadata

* `.WithTags("<PascalResource>")`. Use one tag per endpoint class, never the generic `"NHSN App BFF"`.
* `.RequireAuthorization("AuthenticatedUser")` on every group, except `/userinfo` and localization, which are already set up.
* Every route has:
  * `.WithName("<Verb><Resource>")`, unique and PascalCase (`GetHslocMappings`, `SaveHslocMappings`, `RequestReport`);
  * `.Produces<T>(status)` for each success shape, plus `.ProducesProblem(401)`;
  * `.ProducesValidationProblem()` when the route validates input;
  * `.ProducesProblem(404/409/502)` when those can happen;
  * `.WithOpenApi(...)` with a `Summary`, and a `Description` covering semantics a caller could get wrong ("Replaces the whole set — not an append", "status is always Pending here").

## Handlers

* Handlers are inline lambdas. They inject **the Application service** and `CancellationToken`, and nothing else from Infrastructure or Persistence. Never inject a gateway or `NhsnAppDbContext`.
* No business logic. A handler binds input, does cheap shape validation, calls the service once, and maps the result to a status code.
* **No `try/catch`.** Domain exceptions are translated by `IExceptionHandler`s (see Error Handling).
* Pass string query and route values through `HtmlInputSanitizer.Sanitize()` or `SanitizeAndRemove()` before they reach the service.

## Status Codes

| Operation | Result |
|---|---|
| GET one | `Results.Ok(x)`; `Results.NotFound()` when the service returns `null` |
| GET list or search | `Results.Ok(list)` or `Results.Ok(Paged<T>)`; **200 with an empty list** when nothing matches, never 204 |
| PUT (update or replace) | `Results.Accepted()` or `Results.Accepted(value: x)` |
| POST that creates an addressable resource | `Results.Created(location, safeRepresentation)` |
| POST that is processing only | `Results.Ok(result)` or `Results.NoContent()` |
| DELETE | `Results.NoContent()` |
| Invalid input | `Results.ValidationProblem(errors)` where `errors` is a `Dictionary<string, string[]>` keyed by camelCase field name |
| Service returns a status enum | a `switch` expression mapping each value to `Results.*`, ending with `_ => Results.Problem(statusCode: 500)` |
| Downstream Link failure | automatic **502** through `LinkServiceExceptionHandler`; don't map it yourself |

Prefer ProblemDetails (`Results.Problem` / `ValidationProblem`) over `new { message = … }` in new code (D5).

## Validation at the Endpoint

* Use a `private static Dictionary<string, string[]> Validate(TRequest request)` in the endpoint class for shape and range checks (required fields, counts, list caps), as in `ReportsEndpoints`.
* Numeric caps and patterns come from `Application/Services/Onboarding/FieldValidationRules.cs`, or from a `private const` in the endpoint for endpoint-only limits (`MaxPatientIds`, `MaxPageSize`).
* Rules that depend on state belong in the service (see Validation).

## Paging

* The query parameters are `page` (default 1) and `pageSize` (default 10). Clamp them at the endpoint: `page < 1 ? 1 : page`, `Math.Clamp(pageSize, 1, MaxPageSize)` with `MaxPageSize = 100`.
* Return `Application/Models/Paged<T>`: `{ items, page, pageSize, totalCount }`. Don't mix it with the `records` + `metadata` shape in the BFF (D4).

## Files

* Uploads take an `IFormFile`. Return 400 when it's missing, and check type and size before parsing.
* Downloads use `Results.File(stream, contentType, fileName)`. Contents come only from allow-listed assets or Link, never from a path the client supplies.
