# State, API access and error handling

Detail file of the `nhsn-ui-codegen` skill. Read it when you touch state, the draft, API calls, queries or error handling. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# State

Classify the state before choosing where it lives.

| Kind | Where it goes |
|---|---|
| Local UI (open, hovered, focused tab) | `useState` in the component |
| Form field text before it is committed | local state, committed to the draft on a defined event |
| Onboarding data that is saved | the task's values, through `useTaskScreen` (`onboarding/tasks/`), which auto-saves them to the BFF |
| Server reference data (timezones, vendors, codes) | `useQuery` from `@tanstack/react-query` |
| Derived values | computed in render or `useMemo` |
| Secrets | never in task values (they are persisted and exported); use a dedicated API call |

Rules:

* One source of truth per fact. Do not mirror server data into context or local state.
* Fields are controlled and call `onChange`; the task form (`useTaskForm`) is the single writer of a task's values.
* Do not add a second `QueryClient`. The provider is in `AppRoot.tsx`.
* Do not add global state libraries or new Context providers without a reason that existing state cannot meet.

---

# API Access

Preferred:

```text
Component
   ↓
useApiClient()  →  ApiClient (port)
   ↓
BffApiClient / MockApiClient
   ↓
HttpClient
```

Do:

* Get the client with `useApiClient()` and call its methods.
* Express new calls in draft terms on the `ApiClient` interface: no token, no URL, no status code, no facility argument (the facility comes from the claim).
* Add a new call in four places together: `api/ApiClient.ts`, `api/contracts.ts`, `api/BffApiClient.ts`, `shell/mocks/MockApiClient.ts`.
* Fetch reference data with `useQuery` and `staleTime: Infinity` when it is static.
* Treat long-running calls as `Operation<T>`. Polling (`pollOperation` in `api/http.ts`) is done inside `BffApiClient`, so a component awaits the call and does not poll itself.
* Report load and save failures to the user. `useNotifications().notifyError` shows a transient toast, so use it for failures the user can simply retry. For a failure that blocks the step or needs a decision, also show a persistent inline message that stays until resolved: the field error, or `<Alert tone="danger" title={...} />` from `core/fields`, which is `role="alert"` for `danger` and `warning` and `role="status"` otherwise. Never rely on the toast alone for those.

Do NOT:

* Hard-code a URL, path or service name in a component.
* Invent a BFF endpoint. If the backend lacks it, say so.
* Put credentials, tokens or PHI in logs, URLs, the draft or `localStorage`.

---

# Error Handling

Do:

* Decide for each error whether it is handled, transformed, logged, recovered from or propagated.
* Show a message the user can act on, from an i18n key.
* Keep partial-failure states visible (for example "some IDs were not found") instead of collapsing them into a generic error.
* Disable the action while a request is in flight and show a loading state.

Do NOT:

* Swallow errors with an empty `catch` or a bare `console.log`. A `catch` that deliberately ignores an error says why in one line, as the existing ones in `OnboardingProvider.tsx` do.
* Show raw server messages or stack traces to users.

Note: check for an existing React Error Boundary before claiming one exists. Add one only when asked, at the application root or a step boundary.
