# Architecture and components

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Architecture and Dependency Direction

```text
src/core/onboarding/steps/*   (screens)
         ↓
src/core/onboarding/*         (types, taskProgress, tasks/)
src/core/routing/*            (routes, guards, RouterProvider: the only code that reads or writes the URL)
         ↓
src/core/fields/*             (design-system components wrapping nhsn-react-core, layout helpers, re-exports)
src/core/api/*                (ApiClient port, BffApiClient, contracts)
         ↓
External libraries / BFF
```

```text
src/shell/*                   (development harness: auth, mocks)
```

Rules enforced by ESLint (`eslint.config.js`) and `tests/bundle-boundary.test.ts`:

* `core/` must **not** import from `shell/`. Anything `core` imports ships in the embed bundle.
* Nothing outside `shell/auth` may import `jose`. The component never touches the token.
* Nothing outside `core/fields/` may import `@nhsn/nhsn-react-core`, `@nhsn/nhsn-react-core/*` or `@progress/*`.
* Tests are exempt, so a core test may inject `MockApiClient`.

Also:

* Do not create circular imports. Shared onboarding types live in `onboarding/types.ts` for that reason. A type-only import is fine.
* A step does not import another step. Share through `fields/`, `api/`, `shared/` or `onboarding/`.
* Only `core/routing/` reads or writes `window.location` / `window.history` or listens for `popstate`. Move with `useRouter().navigate` or `RouteLink`; a task screen registers its leave check with `useLeaveGuard`.
* Do not turn a shared folder into a dumping ground. A helper used by one step stays in that step's folder.
* Do not add an abstraction, wrapper or generic helper before its second use; extract at the second use (N2). The exception is a shared component in `core/fields`, which follows `shared-components.md`.
* Do not add a dependency without asking. This includes pinning a package that arrives through the design-system package.

---

# Components

A component renders UI, handles UI events, coordinates hooks and holds local UI state.

Do:

* Use function components and hooks. No class components.
* Name the component file after the component (`Foo.tsx` for `Foo`).
* Export a named component. Steps are imported by name through the route switch in `NHSNLink.tsx`, so `export default` is not needed. Add one only when you lazy-load that component, and say so in Open Items.
* Declare a `Props` interface next to the component and export it when other files need it.
* Keep a component to one responsibility. Extract a child component or a hook when a second responsibility appears.
* Keep components small and dumb. A component takes values and callbacks as props, renders them, and raises events. Only a step (screen) reads `useRouter()` and its task (`useTaskForm`) and wires that data into its children, as props; the pieces it renders stay presentational and do not read either.
* Add only the props, variants and options the current screens use. Do not build flexibility for hypothetical callers.
* Extract a child component or a hook when a component grows past one screenful or mixes data wiring with markup, rather than adding another prop or branch.
* Keep JSX readable: early returns for loading and error states instead of deep ternaries.
* Give list items a stable `key` from the data, not the array index, unless the list is never reordered or edited.
* Derive values during render instead of copying them into state.

Do NOT:

* Call `fetch`, `axios` or `XMLHttpRequest` from a component.
* Put business rules or data transformation in JSX. Put them in a pure function.
* Use `any`, `as` casts to silence the compiler, or non-null assertions (`!`) without a reason.
* Mutate props or state.

Presentational components in `core/fields/` take values and callbacks as props and never call `useRouter()` or `ApiClient`. They wrap `nhsn-react-core` components where one matches (see "Wrap nhsn-react-core" in `shared-components.md`).
