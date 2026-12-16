# Architecture and components

Detail file of the `nhsn-ui-codegen` skill. Read it when you add files, import across folders, or structure a component. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Architecture and Dependency Direction

```text
src/core/onboarding/steps/*   (screens: Step + Page)
         ↓
src/core/onboarding/*         (flow, provider, tasks/)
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

* Do not create circular imports. Shared draft types live in `onboarding/types.ts` for that reason.
* A step does not import another step. Share through `fields/`, `api/`, `shared/` or `onboarding/`.
* Only `core/routing/` reads or writes `window.location` / `window.history` or listens for `popstate`. Move with `goTo(stepId)`, `useRouter().navigate` or `RouteLink`; a task screen registers its leave check with `useLeaveGuard` (`useTaskScreen` already does).
* Do not turn a shared folder into a dumping ground. A helper used by one step stays in that step's folder.

---

# Components

A component renders UI, handles UI events, coordinates hooks and holds local UI state.

Do:

* Use function components and hooks. No class components.
* Name the component file after the component (`WelcomeStep.tsx`).
* Export a named component. Add `export default` only to a step, which may be lazy-loaded.
* Declare a `Props` interface next to the component and export it when other files need it.
* Keep a component to one responsibility. Extract a child component or a hook when a second responsibility appears.
* Keep components small and dumb. A component takes values and callbacks as props, renders them, and raises events. Only a step (screen) reads `useOnboarding()` and its task (`useTaskScreen`) and wires that data into its children, as props; the pieces it renders stay presentational and do not read either.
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
* Use `dangerouslySetInnerHTML`. Adding one needs an explicit sanitisation reason.

Presentational components in `core/fields/` take values and callbacks as props and never call `useOnboarding()` or `ApiClient`. They wrap `nhsn-react-core` components where one matches (see "Wrap nhsn-react-core" in `shared-components.skill.md`).
