# Hooks

Detail file of the `nhsn-ui-codegen` skill. Read it when you write useEffect, useMemo, useCallback or async work in a component. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Hooks

Do:

* Name hooks `useX`, one responsibility each.
* Keep effect dependency arrays honest. **Check `eslint.config.js` for `react-hooks` and `jsx-a11y` rules.** If they are absent, nothing catches a stale closure or a missing dependency, and you are the check; use the self-check below. Never add an inline `eslint-disable`.
* Clean up every subscription, timer, listener and in-flight request in the effect's return.
* Use `useStableCallback` (in `onboarding/StepChrome.ts`) when a handler recreated each render must have a stable identity, for example in `useMemo` dependency lists.
* Use `useMemo` and `useCallback` where an identity matters (dependency lists, memoised children), not everywhere.

Do NOT:

* Use `useEffect` to compute derived data or to copy props into state.
* Fire a business process from a `useEffect(() => {...}, [])` to compensate for poor state design.
* Put API calls inside a generic hook that is also used for presentation.

## Async Work in Components

* **StrictMode:** the app renders under `React.StrictMode`, so every effect runs mount, cleanup, mount in development. An effect that saves, posts or advances the flow must not double-fire. Capture "initial" values in a `useRef` at mount rather than flipping a boolean flag.
* **Server reads:** use `useQuery` rather than `useEffect` plus `useState`. The `QueryClient` in `AppRoot.tsx` sets `retry: false` and `refetchOnWindowFocus: false`, so an error is final until the user retries; surface it and give a way to retry (`refetch`).
* **Query keys:** a short stable array such as `['vendorProfiles']`. Add the argument when the query depends on one (`['report', reportId]`). Reuse an existing key when you want the cache entry shared, and `invalidateQueries` after a mutation that changes it. Do not build keys from objects that change identity each render.
* **No AbortSignal on the port:** `ApiClient` methods and the existing `queryFn`s take no signal, so a component cannot cancel a request. Protect against stale results instead: for a call fired from an effect or handler, ignore the result if the component unmounted or the input changed (an `ignore` flag set in the cleanup, or a request counter in a ref). Do not set state after unmount. If a call genuinely needs cancelling, adding an optional `signal` to the `ApiClient` method, `BffApiClient` (`api/http.ts` already accepts one) and `MockApiClient` is the way; say so rather than working around it.
* **Mutations:** check whether `useMutation` is already used in the codebase. If it is not, use an async handler that sets an in-flight flag, awaits the `ApiClient` call in `try`/`catch`/`finally`, reports failure and re-enables the control. Do not introduce `useMutation` without a reason.
* **Dependency note:** `@tanstack/react-query` is used throughout but is not listed in `package.json`; it arrives through the design-system package. Keep importing it as the code does, and do not add or pin it without asking.

## Hooks Self-Check

Before finishing, re-read every `useEffect`, `useMemo`, `useCallback` and `useStableCallback` you wrote and confirm:

* Every reactive value read inside is in the dependency array, or is read through a ref or `useStableCallback` on purpose.
* The effect returns a cleanup for anything it starts (listener, timer, observer, request with an `AbortSignal`).
* The effect is safe to run twice under StrictMode.
* No hook is called conditionally, in a loop, or after an early `return`.
* The effect is not just deriving a value or copying props into state.

If the team wants this enforced, suggest adding `eslint-plugin-react-hooks` and `eslint-plugin-jsx-a11y`; do not add them without asking, as it is a new dependency.
