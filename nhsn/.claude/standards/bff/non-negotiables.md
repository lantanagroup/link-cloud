# Non-negotiables

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. These fifteen rules always apply, and each has a number so a Done check or a review can point at it. See `README.md` for where every other rule lives.

`node scripts/skill-check.mjs` (run from `nhsn/NHSN-App-BFF`) checks the rules a command can check, on the lines a change added.

| # | Rule | How it is checked |
|---|---|---|
| NB1 | **Reuse before creating.** Before you write a service, port, mapper, model, constant, rule or helper, search for one that already does the job and use it. If one almost fits, extend it for every caller. | Reuse check, in the report |
| NB2 | **Extract on the second use.** If the code you are about to write is a block of about 10 lines or more that already exists in another file (or twice in this one), extract it and use it from both places. Never paste it. Do not add an abstraction, wrapper, base class or generic helper without a second use. | `skill-check` NB2 |
| NB3 | **Endpoints inject only an Application service plus the token.** Never a gateway or `NhsnAppDbContext`. See [endpoints.md](endpoints.md), Handlers. | `skill-check` NB3 |
| NB4 | **The response boundary stays in `Infrastructure/Link`.** No `LinkServiceException`, `StatusCode` or `IsSuccessStatusCode` outside `Infrastructure/Link`. The only other places are the exception handlers in `Infrastructure/Errors` and the per-section import helper. See [link-gateways.md](link-gateways.md), Adapter. | `skill-check` NB4 |
| NB5 | **No LinkSdk or `Infrastructure.Link` import outside `Infrastructure/Link`.** The one exception is the registration call in `Program.cs`. See [architecture-layers.md](architecture-layers.md), Rules. | `skill-check` NB5 |
| NB6 | **One rule, one place.** Caps, ranges and regexes come from `FieldValidationRules`. Never add a second regex, parser or constant for the same thing, and never parse downstream error bodies yourself (`LinkResponseHandler.ProblemDetail`). See [services-models.md](services-models.md), Validation. | Read the code (reuse check) |
| NB7 | **Delete, never comment out.** Git keeps the history. See [comments-pull-requests.md](comments-pull-requests.md), Comments. | `skill-check` NB7 |
| NB8 | **Remove what you orphan.** When you delete or replace something, delete what only it used (Removal checklist below). | Removal checklist, in the report |
| NB9 | **Tests ship with the code.** New or changed logic in `Application/` or `Infrastructure/` comes with its test in `DotNet/ServiceTests/UnitTests/NhsnAppBff/` in the same change. If you think none is needed, say why in Open Items. See [testing.md](testing.md). | `skill-check` NB9 (flags new logic when no test file naming the class changed; it does not check what the test covers) |
| NB10 | **No unrelated edits.** Do not change constants or behaviour outside the feature. If you must, say so in Open Items. | Read the diff |
| NB11 | **Files stay small, but readability wins.** A new `.cs` file stays under about 400 lines. A file already over 400 may take a small addition (about 30 lines) that belongs with the method you are changing; do not move a few lines elsewhere just to keep the count flat. A bigger addition that is a self-contained unit goes in a new class next to it. Splitting an existing large file is its own refactor, never part of a fix. | `skill-check` NB11 (informational) |
| NB12 | **Async hygiene.** No `.Result`, `.Wait()`, `GetAwaiter().GetResult()` or `async void`, and no `CancellationToken.None` while a token is in scope. See [cancellation.md](cancellation.md). | `skill-check` NB12 (flags `.Result` only on a Task, and `CancellationToken.None` only when a token is in scope; other cases by reading) |
| NB13 | **Errors are ProblemDetails.** No `new { message }` bodies, and no `ex.Message` returned to the client. See [errors-logging.md](errors-logging.md), What May Reach the Browser. | `skill-check` NB13 |
| NB14 | **Strings and magic values live in named constants, by area.** A field name, route segment, header or claim name, error key, option value, format string or limit that code uses is defined once in a static constants class and referenced everywhere. Never declare it as a `private const string` (or a literal) inside a service, endpoint, handler, mapper or gateway, and never repeat the literal. Each area has its own constants class next to the code it serves, grouped by category (names, error codes, options, limits). A value used by more than one area goes in a shared constants class, not copied into each. Check for an existing constant first (NB1). Types, request and response models and enums stay in their own files, not above the code that uses them. Reuse the shared helper instead of rewriting a check: an enum-typed request body field is guarded with `TaskValidation.ThrowInvalidOptionException` before the write lock (the JSON enum converter binds numbers, so an out-of-range number would otherwise be stored). | Read the diff |
| NB15 | **Comments describe declarations, not working code.** Put comments only on the description of a class, interface, endpoint, method, property or constant group, saying what it is for and why. Write no comments inside a method body or between statements. See [comments-pull-requests.md](comments-pull-requests.md), Comments. | Read the diff |

---

# Removal checklist

When a change deletes or replaces an endpoint, service, port or feature, find what only it used and delete that in the same change:

1. The endpoint class, its `AddTransient<IApi, ...>()` registration and its OpenAPI tag.
2. The service and interface, and their DI registration (`Program.cs` or `LinkGatewayRegistration`).
3. Models, enums and wire types that nothing else uses. The UI may still read them: check the UI's API contract types first.
4. Settings classes, and their keys in `appsettings*.json` and `/app-config.yaml`.
5. Entities, configurations and the `DbSet`, with a new migration (never edit a merged one).
6. Localization keys in every locale folder.
7. Tests, fakes and test fixtures.
8. Statements in `nhsn/NHSN-App-BFF/README.md` that describe it.

Search the repository for each removed name. Anything still referenced stays. Anything unreferenced goes. Never leave code behind as a comment (NB7).

---

# Related working rules

* Do not add a NuGet package without asking.
* Do not invent a Link endpoint. If LinkSdk or the Link service lacks the operation, say so.
* Keep changes small and reviewable, and state what was assumed and what was not checked.
