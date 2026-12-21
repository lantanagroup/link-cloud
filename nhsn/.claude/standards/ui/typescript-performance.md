# TypeScript and performance

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# TypeScript

Do:

* Keep `strict` clean. Type props, return values of exported functions and API shapes.
* Prefer `interface` for object shapes and union types for finite sets.
* Narrow with type guards instead of casting.
* Type API data at the boundary in `api/contracts.ts` and do not redeclare it elsewhere.
* Prefix intentionally unused parameters with `_` (the lint rule allows it).

Do NOT:

* Introduce `any` (the lint rule only warns), `as` casts that silence the compiler, or non-null assertions without a reason.
* Duplicate an interface that already exists in `contracts.ts` or `onboarding/types.ts`.

---

# Performance

* Do not memoise by default. Add `useMemo`, `useCallback` or `React.memo` where there is a measured or evident reason.
* Do not do expensive work in render.
* Steps are imported eagerly by the route switch in `NHSNLink.tsx`; there is no lazy-loading helper. A heavy new step may be lazy-loaded to keep it out of the first load. State in Open Items whether you did or skipped it.
* Paginate or virtualise large lists; the report patient list can be large.
* Avoid request waterfalls: start independent queries together.
* Import named members from large libraries rather than whole packages, and keep heavy code out of the first load.
