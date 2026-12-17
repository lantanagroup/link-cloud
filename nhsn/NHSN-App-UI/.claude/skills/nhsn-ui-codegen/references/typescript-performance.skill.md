# TypeScript and performance

Detail file of the `nhsn-ui-codegen` skill. Read it when you write types or care about performance. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# TypeScript

Do:

* Keep `strict` clean. Type props, return values of exported functions and API shapes.
* Prefer `interface` for object shapes and union types for finite sets (`StepId`, `LocationMethod`).
* Narrow with type guards (`isStepId`) instead of casting.
* Type API data at the boundary in `api/contracts.ts` and do not redeclare it elsewhere.
* Prefix intentionally unused parameters with `_` (the lint rule allows it).

Do NOT:

* Introduce `any` (the lint rule warns).
* Duplicate an interface that already exists in `contracts.ts` or `onboarding/types.ts`.

---

# Performance

* Do not memoise by default. Add `useMemo`, `useCallback` or `React.memo` where there is a measured or evident reason.
* Check how `flow.ts` loads steps (direct imports, or a `lazyStep` helper). For a heavy new step, lazy loading is the way to keep it out of the first load; if the helper is missing or commented out, say so in Open Items rather than deciding silently.
* Paginate or virtualise large lists; the report patient list can be large.
* Avoid request waterfalls: start independent queries together.
* Import named members from large libraries (`xlsx`, `react-icons/<set>`) rather than whole packages, and keep heavy code out of the first load.
