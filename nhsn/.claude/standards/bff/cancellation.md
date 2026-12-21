# Cancellation

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Cancellation

* Async methods reachable from endpoints accept a `CancellationToken` and forward it to every call with an overload (LinkSdk, EF async LINQ, `SaveChangesAsync`, streams, `Task.Delay`).
* Never pass `CancellationToken.None` or `default` while a token is in scope.
* A timeout-only `CancellationTokenSource` must be linked to the caller's token with `CreateLinkedTokenSource`.
* Long per-row loops call `ThrowIfCancellationRequested()` on each iteration when the inner call has no token overload.
* Never block on a task (`.Result`, `.Wait()`, `GetAwaiter().GetResult()`) and never use `async void` on a request path (NB12).
