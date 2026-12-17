# Testing

Detail file of the `nhsn-ui-codegen` skill. Read it when you write or change tests. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Testing

Where tests go:

* Next to the code: `foo.ts` and `foo.test.ts`, `Foo.tsx` and `Foo.test.tsx`.
* Framework: vitest with `jsdom`; Testing Library for components (`@testing-library/react`, `user-event`).

Write tests for:

* Every rule in a `validate.ts` and each edge case (whitespace, case, duplicates, empty).
* Route, guard or flow changes (`routing/guards.test.ts`, `routing/RouterProvider.test.tsx`, `onboarding/flow.test.ts`, `walking-skeleton.test.tsx`).
* A shared component's states and keyboard behavior.
* Reducer or migration changes, including reading an older draft shape.

How:

* Query by role and accessible name, not by class or implementation detail.
* Inject `MockApiClient` through the `ApiClient` context instead of mocking `fetch`.
* Keep tests deterministic: no real timers or network.
* Do not write tests that only restate the implementation.

## Test Setup Template

Pure functions (`validate.ts`, `shared/duration.ts`) need no setup: import and assert, as `shared/duration.test.ts` does.

For anything rendered through the flow, copy `src/core/onboarding/walking-skeleton.test.tsx`:

* Render through the real composition root, `<AppRoot client={new MockApiClient()} baseUrl="/" />`. It already provides `QueryClientProvider`, `ApiClientProvider` and `NotificationProvider`, so do not hand-build providers. To render a single component in isolation, wrap it in those same three providers with a fresh `QueryClient`.
* `beforeEach`: `await ensureI18nInitialized()`, `window.localStorage.clear()` (the mock persists the draft there) and `window.history.pushState({}, '', '/onboarding/<step>')`.
* Use `userEvent.setup()`; wait for the initial load to settle (`await waitFor(...)`, `await screen.findByRole(...)`) before interacting.
* `src/test-setup.ts` initializes i18n with a short inline resource list and sets up cleanup (vitest globals are off). If your test asserts on a new translated string, either add the key to that list or assert on the key; a missing key renders as the key itself.
* Where the walking skeleton resorts to class names (the rail renders repeated headings and lists), prefer roles; use class selectors only for the same reason and say why in one line.

A rebuilt step is tested on its own, as `onboarding/steps/welcome/WelcomeStep.test.tsx` does: `vi.mock` the context hooks it reads (`useOnboarding`, `useStepChrome`, `useNotifications`) with small stubs, render it with a `vi.fn()` `onNext`, load the real copy with `i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true)` in `beforeAll`, and query by role and name. A `core/fields` component (none has a test yet) is tested the same way, with `vi.fn()` callbacks and no mocks.
