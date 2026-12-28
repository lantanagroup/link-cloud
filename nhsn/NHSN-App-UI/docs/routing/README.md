# Routing and Landing Flow

How the NHSN App UI chooses which screen to show. The screens and journey follow `link-cloud/nhsn/Lantana_onboarding 4.html`:

1. Welcome landing page;
2. Onboarding Dashboard;
3. tasks in three steps;
4. Configuration summary.

The landing screen depends on the onboarding progress the BFF stores for the facility.

Code: `src/core/routing/`, wired up in `src/core/NHSNLink.tsx`.

---

## 1. Behaviour

| # | Rule |
|---|---|
| R1 | **First visit.** If the facility has no saved progress (`onboardingStatus = NotStarted`), the user lands on **Welcome**. |
| R2 | **Returning visit.** For any other status (`InProgress`, `Complete`, `Committing`, `CommitFailed`), the user lands on the **Dashboard**. |
| R3 | **Status changes never move the user.** When the status becomes `Committing` or `CommitFailed`, the user stays on the screen they are on. A refresh keeps them there too, because the screen is in the URL. The last screen is not remembered across logins. |
| R4 | **Welcome after starting.** Nothing in the UI links to Welcome once onboarding has started. Typing `/onboarding/welcome` in the address bar still opens it. |
| R5 | **Get Started.** Get Started only navigates to the Dashboard and saves nothing. The facility counts as started at its first save, which is the EHR choice on the Dashboard (`PUT /onboarding/vendor` sets `InProgress`). |
| R6 | **New facility opening the Dashboard.** If the facility has no saved progress and the component is opened on `/onboarding` (first load, refresh or a host link), the user lands on **Welcome**. Get Started inside the component still opens the Dashboard. |

"Lands on" applies only when the URL names no screen: after login, at the app root, or at the host page with no `#/…`. A URL that names a screen is honoured, subject to the task guards (section 4) and R6.

Side effect of R5: a first-time user who clicks Get Started and leaves without choosing an EHR sees Welcome again on their next visit.

---

## 2. Route map

| Path | Route id | Screen | Kind |
|---|---|---|---|
| `/` | `root` | No screen; redirects (section 3) | redirect |
| `/onboarding/welcome` | `welcome` | `WelcomeStep` | page |
| `/onboarding` | `dashboard` | `DashboardStep` | page |
| `/onboarding/stage/:n` | `stage` | First open task of step `n`, else the Dashboard | redirect |
| `/onboarding/facility` | `facility` | Facility Details | task |
| `/onboarding/server` | `server` | Set Up Server Connection | task |
| `/onboarding/hsloc` | `hsloc` | Map Location Codes (HSLOC) | task |
| `/onboarding/encounter` | `encounter` | Map Encounter Codes | task |
| `/onboarding/summary` | `summary` | Configuration summary | page |
| anything else | — | Treated as `/` | — |

Paths are relative to the base URL. In the embed's default hash mode they live in the fragment (`…/page.action#/onboarding`), and the host's pathname and query string are never touched.

The tasks without a screen yet (`poi`, `identity`, `mrn`, `test`, `status`) are opened from the Dashboard once their routes are added. Adding a screen means one entry in `ROUTES` (`routes.ts`) and one `case` in `RouteScreen` (`NHSNLink.tsx`).

The Phase 1 routes `/home` and `/configuration` and their screens (`Home.tsx`, `ConfigurationScreen.tsx`) have been removed. The design has one Dashboard before and after completion.

---

## 3. Landing

`rootRedirect` in `routes.ts`, using `hasStartedOnboarding`:

| `onboardingStatus` | Lands on |
|---|---|
| `NotStarted` | `/onboarding/welcome` |
| `InProgress`, `Complete`, `Committing`, `CommitFailed` | `/onboarding` (Dashboard) |
| missing (an older BFF) | Dashboard if an EHR is saved or the Facility task is started, else Welcome |

The facility comes from the token's `facility` claim on the BFF. The client never sends a Facility ID.

---

## 4. Guard pipeline

Every navigation goes through `RouterProvider.navigate()` → `resolve()` in `guards.ts`. That includes first load, refresh, Back/Forward, links and host calls.

| Guard | Rule | Redirects to |
|---|---|---|
| G1 `sessionGuard` | User info loading or failed, missing role, missing facility | Blocking state, before any route |
| G2 `lifecycleGuard` | A task route with no EHR chosen | Dashboard |
| G2b `welcomeGuard` | The Dashboard, opened by first load, refresh or the host, for a facility with no saved progress | Welcome |
| G3 `availabilityGuard` | A task the Dashboard shows as locked | Dashboard, plus that task's "Requires…" notice |
| G4 `paramsGuard` | A route parameter that does not resolve (e.g. `/onboarding/stage/9`) | The route's parent |
| redirect routes | `/` and `/onboarding/stage/:n` | Section 3 / first open task |

History rules (`historyAction.ts`):
- a click pushes a history entry;
- a redirect and the first resolution replace the current entry, so Back never bounces;
- Back/Forward write nothing.

No guard reads `onboardingStatus`. Only `/` does, through `rootRedirect`. That is what keeps R3 true: the cached user info is refetched after the EHR choice and after submission, but a refetch never re-resolves the current route.

---

## 5. Standalone harness

`MockApiClient.getUserInfo()` mirrors the BFF:
- `NotStarted` until an EHR is chosen, then `InProgress`;
- a new facility profile opens on Welcome;
- once an EHR is chosen, the profile opens on the Dashboard.

---

## 6. Tests

| File | Covers |
|---|---|
| `routing/guards.test.ts` | Landing for every status; where each route lands in each state; Welcome by URL; task locks; `hasStartedOnboarding` fallback |
| `routing/paths.test.ts` | Parsing and building every path, in path and hash modes |
| `routing/routes.test.ts` | Route table integrity |
| `routing/RouterProvider.test.tsx` | History behaviour, leave guards, host navigation |

Component tests need jsdom, which needs **Node ≥ 20.19** (`html-encoding-sniffer` loads an ES module with `require()`). On older Node, `npx vitest run --environment node src/core/routing/*.test.ts` runs the pure routing tests.

---

## 7. Open points

- **After `Complete`:** the Dashboard stays the landing screen (R2). Decide whether tasks become read-only or stay editable with re-submission. The `onboardingRevisit` capability no longer affects routing.
- **Census / patient lists:** the design mentions "nine tasks". Add a route when its screen and step are confirmed.
