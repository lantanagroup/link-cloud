# Testing

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Testing

Where tests go:

* Next to the code: `foo.ts` and `foo.test.ts`, `Foo.tsx` and `Foo.test.tsx`.
* Framework: vitest with `jsdom` (globals off, so import `describe`, `it`, `expect` and `vi`); Testing Library for components (`@testing-library/react`, `user-event`).

Write tests for:

* Every rule in a `validate.ts` and each edge case (whitespace, case, duplicates, empty).
* Route, guard or flow changes, next to the routing code they change.
* A shared component's states and keyboard behaviour.
* A rebuilt step: its rendering, its main interactions, and its navigation.
* Accessibility behaviour: role and name queries, keyboard paths, `aria-invalid` and `aria-describedby` wiring.

How:

* Query by role and accessible name, not by class or implementation detail. A class selector needs a one-line reason in the test.
* Drive interaction with `userEvent.setup()`; await the result (`findBy...`, `waitFor`) instead of sleeping.
* Inject `MockApiClient` through the `ApiClient` context instead of mocking `fetch`. Spy on one method (`vi.spyOn(client, '...')`) to control a single response.
* Keep tests deterministic: no real timers or network. Use fake timers for debounce and retry logic.
* Do not write tests that only restate the implementation.

## How to render

`src/test-setup.ts` runs before every test file. It registers Testing Library's cleanup (needed because globals are off) and initialises i18next with a short inline resource list instead of the HTTP backend. A key missing from that list renders as the key itself. To assert on real copy, load the bundled copy in `beforeAll`: `i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true)` with the JSON from `core/localization/bundled/`. Otherwise assert on the key or add it to the setup list.

Pure functions (rules, validators) need no setup: import and assert.

**A screen or component in isolation.** Render it directly. Stub only what it reads from outside with `vi.mock` (for a step, the router's `useRouter`), and use `vi.fn()` callbacks for props. A `core/fields` component needs no mocks at all.

**A component that needs the app's providers.** Wrap it in the providers `AppRoot` supplies: a fresh `QueryClient` (`retry: false`), `ApiClientProvider` with a `MockApiClient`, and `NotificationProvider`. A router-dependent test also needs `RouterProvider` with a memory history from `routing/history.ts`.

**Through the app root.** Render `<AppRoot client={new MockApiClient()} routing="memory" />` to exercise the whole composition (session check, router, route switch). It already provides the query, API client and notification providers, so do not hand-build them. `routing="memory"` keeps the test off `window.location`. The mock stores its data in `localStorage`, so call `window.localStorage.clear()` in `beforeEach`.

**Hooks.** Use `renderHook` with the providers the hook reads in a `wrapper`, and fake timers when the hook debounces (the task form and auto-save tests show this).
