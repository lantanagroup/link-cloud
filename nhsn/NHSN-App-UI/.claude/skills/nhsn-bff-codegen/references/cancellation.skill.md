# Cancellation

Detail file of the `nhsn-bff-codegen` skill. Read it when you write async code reachable from an endpoint. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Cancellation

* Async methods reachable from endpoints accept a `CancellationToken` and forward it to every call with an overload (LinkSdk, EF async LINQ, `SaveChangesAsync`, streams, `Task.Delay`).
* Never pass `CancellationToken.None` or `default` while a token is in scope.
* A timeout-only `CancellationTokenSource` must be linked to the caller's token with `CreateLinkedTokenSource`.
* Long per-row loops call `ThrowIfCancellationRequested()` on each iteration when the inner call has no token overload.
