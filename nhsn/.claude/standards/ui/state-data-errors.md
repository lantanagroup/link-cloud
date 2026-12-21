# State, API access and error handling

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# State

Classify the state before choosing where it lives.

| Kind | Where it goes |
|---|---|
| Local UI (open, hovered, focused tab) | `useState` in the component |
| Onboarding task values (saved) | the task's values, through `useTaskForm` (`onboarding/tasks/`), which auto-saves them to the BFF (`forms-i18n.md`) |
| Form text outside a task | local state, committed on a defined event |
| Server reference data (timezones, vendors, codes) | `useQuery` from `@tanstack/react-query` |
| Task statuses | the BFF's task list, read with `useQuery` and refreshed from each save's `onSaved` result |
| Derived values | computed in render or `useMemo` |
| Secrets | never in task values (they are persisted and exported); use a dedicated API call (`security.md`) |

Rules:

* One source of truth per fact. Do not mirror server data into context or local state.
* Fields are controlled and call `onChange`; the task form (`useTaskForm`) is the single writer of a task's values.
* Task values are not held in a draft. The whole-facility draft model (`FacilityDraft`, `migrateDraft` in `onboarding/types.ts`) is older: no screen loads or saves it, and only the mock client uses it. Do not add new uses.
* A flag that records a result (a tested connection, a sign-off) is reset when the inputs it depends on change.
* Do not add a second `QueryClient`. The provider is created in `AppRoot`.
* Do not add global state libraries or new Context providers without a reason that existing state cannot meet.

---

# API Access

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
* Express new calls in domain terms on the `ApiClient` interface: no token, no URL, no status code, no facility argument (the facility comes from the claim).
* Add a new call in every place that implements the port together: `api/ApiClient.ts`, `api/contracts.ts`, `api/BffApiClient.ts`, `shell/mocks/MockApiClient.ts`, and the delegating client in `shell/auth/TestAuthApiClient.ts`.
* Confirm the BFF endpoint exists in `nhsn/NHSN-App-BFF` before calling it. Do not invent one; if the backend lacks it, say so.
* Fetch reference data with `useQuery`, and with `staleTime: Infinity` when it is static.
* Cache a query for a task result or sign-off that a vendor change resets under a key listed in `VENDOR_CHANGE_QUERY_KEYS` (`shared/appConstants.ts`), and keep that list in step with the BFF's vendor-dependent tasks.
* Treat long-running calls as `Operation<T>`. Polling (`pollOperation` in `api/http.ts`) is done inside `BffApiClient`, so a component awaits the call and does not poll itself.
* Recognise the BFF's failure shapes through the helpers in `api/http.ts` (`isValidationFailed` for 422 field errors, `isPreconditionFailed` for 412 when another save came first, `isRefused` for 403 and 409), not by comparing status numbers in a component.
* Where a port method resolves `null` for "not found", treat `null` as an empty state, not an error.

Do NOT:

* Hard-code a URL, path or service name in a component.
* Put credentials, tokens or patient data in logs, URLs or browser storage (`security.md`).

---

# Error Handling

Do:

* Decide for each error whether it is handled, transformed, logged, recovered from or propagated.
* Show a message the user can act on, from an i18n key.
* Give every data view a loading, an empty and an error state, and give an error a way to retry (`refetch`).
* Keep partial-failure states visible (for example "some IDs were not found") instead of collapsing them into a generic error.
* Disable the action while a request is in flight and show a loading state.
* Report load and save failures to the user. `useNotifications().notifyError` shows a transient toast, so use it for failures the user can simply retry. For a failure that blocks the step or needs a decision, also show a persistent inline message that stays until resolved: the field error, or `<Alert tone="danger" title={...} />` from `core/fields` (`role="alert"` for `danger` and `warning`, `role="status"` otherwise). Never rely on the toast alone for those.

Do NOT:

* Swallow errors with an empty `catch` or a bare `console.log`. A `catch` that deliberately ignores an error says why in one line.
* Show raw server messages or stack traces to users.

Check for an existing React Error Boundary before claiming one exists. Add one only when asked, at the application root or a step boundary.
