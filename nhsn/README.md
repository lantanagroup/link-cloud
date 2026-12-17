# NHSN — Developer Guide for New Screen Development

Read this **before** you start a new screen in `NHSN-App-UI`, and keep it open while you work.

Not everything in the code is final. This guide lists what to check before you develop: what you can
rely on, what is temporary, and what is still missing.

> Reviewed: 2026-12-17, against the working tree of `NHSN-App-UI`, `NHSN-App-UI-Phase1`, `NHSN-App-BFF`
> and the skills in `NHSN-App-UI/.claude/skills/`. If you change anything listed here,
> update this file in the same change.

### Status legend

| Mark | Meaning |
|---|---|
| ✅ **Implemented** | Works and is covered by tests. Reuse it. |
| ⚠️ **Temporary** | A workaround or stopgap. Do not copy it; expect it to change. |
| ⏳ **Pending** | Not built yet, or only partly built. |
| 🔍 **Verify** | Exists, but check it before you reuse it: it may be stale, inconsistent or wrong. |

---

## Contents

1. [Read this first (top 10)](#1-read-this-first-top-10)
2. [Repository map](#2-repository-map)
3. [Getting it running](#3-getting-it-running)
4. [Temporary code and broken tooling](#4-temporary-code-and-broken-tooling)
5. [State architecture](#5-state-architecture)
6. [Routing](#6-routing)
7. [API / BFF integration, validation and error handling](#7-api--bff-integration-validation-and-error-handling)
8. [Shared components](#8-shared-components)
9. [Development guidelines](#9-development-guidelines)
10. [Building a new screen: step by step](#10-building-a-new-screen-step-by-step)
11. [Pending tasks and known issues](#11-pending-tasks-and-known-issues)
12. [Verify before you reuse: checklist](#12-verify-before-you-reuse-checklist)
13. [References](#13-references)

---

## 1. Read this first (top 10)

1. **The active app is `NHSN-App-UI`.** `NHSN-App-UI-Phase1` is the previous UI, kept as a reference. Do not add features there.
2. **No onboarding screens exist yet.** Every onboarding route (`/welcome`, `/onboarding`, `/onboarding/facility`, …) renders a *placeholder*. You are building on a foundation (routing, task auto-save, shared components), not editing finished screens.
3. **In BFF mode, task APIs are stubbed.** `BffApiClient` rejects 11 calls (all task, vendor and facility-name calls, measures, worksheets) with `BffEndpointUnavailableError`, **but the BFF in this repo does serve most of them** (see [§7.2](#72-bff-endpoint-status)). Mock mode works; BFF mode does not. This must be resolved before task screens can work end-to-end.
4. **`TaskPage` / `useTaskScreen` do not exist.** The ESLint rules, the skills and code comments all point to them. Until they are built, use `useTaskForm` directly (see [§10](#10-building-a-new-screen-step-by-step)).
5. **The embed uses hash routing** (`…/showX.action#/onboarding/facility`), as Phase 1 did. The NHSN host page has a per-module path prefix (`/ps1500/…`), so the component must never change the pathname. Navigate only through the router ([§6.4](#64-embed-routing-mode)). One question for the host team is still open.
6. **Unit tests need Node ≥ 20.19** (or ≥ 22.13). On Node 20.12 every test file fails to load with `ERR_REQUIRE_ESM` (jsdom 29). On Node 22, **149 tests in 2 files fail** (`styles.test.ts`, `useTaskForm.test.tsx`); they were broken before the routing work (task **P1-6**).
7. **Three npm scripts are broken**: `test:boundary`, `check:skill` and `new:task` point to files that are not in this project. The e2e suite is a Phase 1 copy and has no npm scripts or Playwright dependency.
8. **Import UI only from `core/fields`.** Never import `@nhsn/nhsn-react-core` or `@progress/*` in a screen.
9. **Check shared component defaults**: `Button` defaults to size `md` and `Link` defaults to variant `learn-more` (not `inline`). Pass `size` and `variant` explicitly.
10. **The skills in `.claude/skills/` are the coding standard, but parts of them are out of date** (they refer to `NHSN-App-UI-New`, `flow.ts`, `OnboardingProvider`, `kendoTheme.ts` and more). Follow their *rules*; check every *file reference* against the code ([§9.4](#94-skill-files-what-is-out-of-date)).

---

## 2. Repository map

```
link-cloud/nhsn/
├── NHSN-App-UI/                  ← ACTIVE UI (React 18 + TS, webpack, vitest). Build new screens here.
├── NHSN-App-UI-Phase1/           ← Previous UI. Reference only (old step screens, old fields, e2e).
├── NHSN-App-BFF/                 ← .NET backend-for-frontend. All UI calls go here.
├── NHSN-Onboarding-POC/          ← Early static click-through prototype (node server.js). Reference only.
└── README.md                     ← This file.
```

Inside `NHSN-App-UI/src`:

| Folder | Holds | Ships in embed? | Status |
|---|---|---|---|
| `core/routing/` | Route table, guards, `RouterProvider`, host bridge, path/memory history | Yes | ✅ |
| `core/onboarding/tasks/` | Task foundation: `useTaskForm`, `useTaskAutosave`, `registry`, `rules`, `taskCheck` | Yes | ✅ (no screen uses it yet) |
| `core/onboarding/steps/dashboard/` | Dashboard task rules (`tasks.ts`): availability and status | Yes | ✅ logic only, no UI |
| `core/onboarding/steps/<screen>/` | Screens | Yes | ⏳ none exist |
| `core/fields/` | Shared design-system components (wrappers over the `.tgz`) | Yes | ✅ / 🔍 see §8 |
| `core/api/` | `ApiClient` port, `BffApiClient`, `http.ts`, `contracts.ts` | Yes | ✅ / ⚠️ stubs |
| `core/shared/appConstants.ts` | Constants, query keys, CSS class maps | Yes | 🔍 holds Phase 1 leftovers |
| `core/localization/` | i18n setup and bundled en-US fallback | Yes | ✅ |
| `shell/` | Dev harness: test JWT signing, `MockApiClient`, facility harness | **Never** | ✅ |
| `embed/register.tsx` | `<nhsn-link>` custom element (embed entry point); defaults to hash routing | Entry | ✅ |
| `app/main.tsx` | Standalone shell entry point | No | ✅ |

**Hard boundary:** `core/` must never import `shell/`. The shell handles private keys; anything `core`
imports ends up inside the CDC NHSN App. ESLint enforces this, and `tests/bundle-boundary.test.ts`
checks the built bundle (but see [§4.3](#43-broken-or-stale-tooling): its npm script is broken).

---

## 3. Getting it running

### Prerequisites

| What | Why |
|---|---|
| **Node ≥ 20.19 or ≥ 22.13** | `jsdom@29` (unit tests) needs it. Node 20.12 fails every test with `ERR_REQUIRE_ESM`. |
| `NHSN-App-UI/packages/nhsn-react-core-2.4.1.tgz` | `package.json` depends on `file:packages/…`. The folder is gitignored, so get the tarball from the team. Nothing installs without it. |
| BFF on `:8079` (only for BFF mode) | See `NHSN-App-BFF/README.md`. |

```bash
cd link-cloud/nhsn/NHSN-App-UI
npm install
npm start               # standalone shell on http://localhost:4300 (not 127.0.0.1)
```

### Command status

| Command | Status | Notes |
|---|---|---|
| `npm start` | ✅ | Standalone shell with the facility harness. |
| `npm run typecheck` | ✅ | Passes. |
| `npm run lint` | ✅ | Passes. |
| `npm test` | ⚠️ on Node ≥ 20.19 | 22 test files: 20 pass; `styles.test.ts` (144 failures, classes missing from the stylesheets) and `useTaskForm.test.tsx` (5 failures, expects Server rules the registry doesn't have yet) fail. Fails to load on older Node. |
| `npm run build:embed` | ✅ | Produces one file, `dist/embed/nhsn-link.js` (~1.34 MiB). |
| `npm run verify` | ⚠️ | typecheck + lint + test. Typecheck and lint pass; the test step fails until P1-6 is fixed. Run before every push and say which failures were already there. |
| `npm run test:boundary` | ⚠️ **broken** | `vitest.boundary.config.ts` is missing (Phase 1 has one). |
| `npm run check:skill` | ⚠️ **broken** | `scripts/skill-check.mjs` is missing. A BFF version exists at `NHSN-App-BFF/scripts/skill-check.mjs` (C# only). |
| `npm run new:task` | ⚠️ **broken** | `scripts/new-task.mjs` is missing. |
| e2e (`playwright`) | ⚠️ **not runnable** | No `e2e*` scripts and no `@playwright/test` in `package.json`; the specs test Phase 1 screens. |

### Harness modes

The shell sidebar has a **Harness Mode** selector:

| Mode | Uses | Good for |
|---|---|---|
| **Mock (offline)** | `MockApiClient`: in-memory fixtures and `localStorage` | Screen development. Task APIs work here. |
| **NHSN-App-BFF** | `TestAuthApiClient(BffApiClient)`, which signs a real test JWT | Integration. Task APIs are **stubbed** (see §7.2). |

🔍 The harness **defaults to BFF mode** (`useState("bff")` in `FacilityHarness.tsx`), although the old
README says mock is the default. Switch to Mock for screen work.

---

## 4. Existing patches, fixes and workarounds

### 4.1 The foundation patch

`nhsn-ui-new-foundation.patch` adds **90 new files** under `nhsn/NHSN-App-UI/` (it modifies or deletes
nothing). It contains:

- **Build and tooling**: `package.json`, `package-lock.json`, `tsconfig.json`, `vitest.config.ts`, `eslint.config.js`, `.gitignore`, `.dockerignore`.
- **API layer**: `core/api/*` (`ApiClient`, `BffApiClient`, `contracts`, `http`, `referenceCache`).
- **Design-system components**: `core/fields/*` (25 components plus `layout.tsx` and `fieldProps.ts`).
- **Routing**: `core/routing/*` (routes, guards, history, host bridge, `RouterProvider`), with tests.
- **Task foundation**: `core/onboarding/tasks/*`, `taskProgress.ts`, `steps/dashboard/tasks.ts`, with tests.
- **Localization**: `core/localization/*` and bundled en-US JSON.
- **Shell**: `shell/auth/*`, `shell/mocks/*`, `shell/localization/*`.

Everything **not** in that list (webpack configs, `server/`, `e2e/`, `tests/`, `Dockerfile`, entry
points, `AppRoot`, `NHSNLink`, `Home`, `ConfigurationScreen`, `FacilityHarness`, `styles.scss`, `README.md`)
was **copied from `NHSN-App-UI-Phase1`**. Most of it is unchanged; a few files were adapted (see 4.3).

### 4.2 Changes made after applying the patch

These are the differences between the patch and the current tree. They are the "fixes" that got the
build working, plus a few later additions.

| File | What changed | Type | Action for developers |
|---|---|---|---|
| `core/api/BffApiClient.ts` | 11 methods replaced with `unavailable()` stubs that reject with `BffEndpointUnavailableError`: `getOnboardingTasks`, `getOnboardingTask`, `saveOnboardingTask`, `testServerConnection`, `pullCensus`, `reviewCensus`, `completeOnboardingTask`, `selectVendor`, `renameFacility`, `getMeasures`, `getEncounterWorksheet`, `getHslocWorksheet`. The `If-Match`, `keepalive` and slow-timeout helpers were deleted with them. | ⚠️ Temporary | **Do not build on the stubs.** The BFF serves 10 of these 11 routes (§7.2). Restoring them is task **P1-1**. The original implementations are in the patch file; search for `async getOnboardingTasks`. |
| `core/fields/Button.tsx` | Default size **`lg` → `md`**. New `tertiary` variant. Icons can be a design icon name (`'arrowRight'`) or a `react-icons` component. New `ariaHasPopup`. The wrapper `<div>` now renders only when there is a `hint` or `fullWidth`. Imports `nhsn-tokens.css`. | ✅ Change | Pass `size` explicitly where the design specifies it. |
| `core/fields/Link.tsx` | Default variant **`inline` → `learn-more`** (a chip that opens the Help drawer, `aria-haspopup="dialog"`). Icon size is now one constant (16). | ✅ Change | Pass `variant="inline"` for ordinary text links. |
| `core/fields/Drawer.tsx` | Footer link sets `variant="inline"`, to keep its old look after the `Link` default changed. | ✅ Fix | None. |
| `core/fields/StepCard.tsx` | Imports `TaskStatus` from the new `taskStatus.ts`. | ✅ Refactor | Import `TaskStatus` from `core/fields`. |
| `core/fields/index.ts` | Exports the new `Accordion`, `Dialog`, `Icon`, `IconName`, `TaskStatus` and `StatusIconStatus`. | ✅ | — |
| `core/shared/appConstants.ts` | Button and Link class maps moved to `fields/fieldConstants.ts`. Added `BUTTON_VARIANT.TERTIARY`, `ARIA_HAS_POPUP`, `DIALOG_PLACEMENT` and `KEYBOARD_KEY`. | ✅ Refactor | — |
| `package.json` | Trailing whitespace only, on two lines. | Cosmetic | — |
| **New files**: `fields/Accordion.tsx`, `Dialog.tsx`, `Icon.tsx`, `icons.tsx`, `fieldConstants.ts`, `taskStatus.ts`, `core/nhsn-tokens.css` (with tests for `Accordion`, `Dialog` and `Link`) | Added after the patch for the "Blend V3.2" welcome and help design. | ✅ / 🔍 | `Dialog` overlaps `Modal` and `Drawer` (§8.4). |

### 4.3 Files adapted from Phase 1

| File | What was done | Status |
|---|---|---|
| `core/NHSNLink.tsx` | Rewritten from 523 lines to 156: a minimal shell over the new router. Onboarding routes render `Placeholder`. | ⚠️ Temporary shell: replace `Placeholder` routes with real screens |
| `embed/register.tsx` | Uses the host bridge (`navigate()` and `canLeave()` methods; route and dirty events). The adaptation first dropped hash routing (default `path`, base `/nhsnlink`); hash routing was then **restored as the default**, with base `/` (§6.4). | ✅ |
| `core/NHSNLink.css` | About 235 lines changed from Phase 1 (2,944 lines now). Still holds Phase 1 step styles. | 🔍 228 hex colours and 4 `!important` (legacy; rule N9 forbids new ones) |
| `core/styles.test.ts`, `fields/Button.test.tsx` | Updated for the new components. | ✅ |

### 4.4 Broken or stale tooling

| Item | Problem | Impact |
|---|---|---|
| `NHSN-App-UI/README.md` | Copied unchanged from Phase 1. It describes `reducer`, `flow.ts`, `StepHost`, `COMPLETION_PENDING_STORY` and "thirteen step directories", none of which exist in the new app. (Its hash-routing description is accurate again; see §6.4.) Its harness-server configuration section **is** still accurate. | Misleading. Use this guide for architecture. |
| `test:boundary` script | `vitest.boundary.config.ts` is missing. | The bundle-boundary check (the real guard against shell code leaking into the embed) **cannot run**. Copy it from Phase 1 (**P1-4**). |
| `check:skill`, `new:task` scripts | `scripts/` folder is missing. | The skill's Done check cannot be automated; do it by reading the diff. |
| `e2e/` | Phase 1 specs (`fhir-step`, `census-step`, …) and `FacilityDraft` fixtures. No npm scripts, no Playwright dependency. | Not runnable and tests screens that don't exist. Rewrite per screen. |
| `eslint.config.js` messages | Mention `<TaskPage>` and `onboarding/tasks/README.md`. Neither exists. | The rules are still correct; only the messages point at missing things. |
| `.claude/skills/nhsn-ui-*` | Written for a project called `NHSN-App-UI-New` and refer to files that don't exist here. | See §9.4. |
| `NHSN-App-BFF/Documents/` | Only a README; the PDFs it lists are absent. (`StaticAssets/` does hold vendor PDFs.) | `GET /documents/{key}` returns 404 until the files are added. |
| `documentation/`, `Design/` | Gitignored, and not present in this working copy. Several docs and skills link to them. | Ask the team for the design handoff (v4 prototype, `COMPONENTS.md`, `CORRECTIONS.md`). |

---

## 5. State architecture

### 5.1 The layers

```
<nhsn-link> (embed/register.tsx)           or   FacilityHarness (shell)
        │  creates BffApiClient                       │  creates MockApiClient / TestAuthApiClient
        ▼                                              ▼
AppRoot ── QueryClientProvider (the only QueryClient; retry:false, no refetch on focus)
        ── ApiClientProvider      (useApiClient())
        ── NotificationProvider   (useNotifications(): toasts)
        ▼
NHSNLink ── useQuery(userInfo) ── sessionGuard (G1) ── blocked screens
        ▼
RouterProvider ── useQuery(onboardingTasks) ── guards G2–G4 ── route state, history, leave guard
        ▼
RouteOutlet ── Home | ConfigurationScreen | Placeholder (⏳ screens go here)
        ▼
Task screen (⏳) ── useTaskForm ── useTaskAutosave ── ApiClient.saveOnboardingTask
```

### 5.2 Where each kind of state lives

| Kind of state | Where it lives | Status |
|---|---|---|
| User / session (`/userinfo`) | `useQuery([QUERY_KEYS.USER_INFO])` in `NHSNLink`, `staleTime: Infinity` | ✅ |
| Every task's status (dashboard, guards) | React Query cache `ONBOARDING_TASKS_QUERY_KEY`. Loaded by `RouterProvider`; **updated from every save's response** (`TaskSaved.tasks`) | ✅ wiring / ⚠️ stubbed in BFF mode |
| One task's values + `rowVersion` | `getOnboardingTask(key)` → `onboardingTaskQueryKey(key)` → passed into `useTaskForm` | ⏳ no loader (`TaskPage`) yet |
| Values being edited | `useTaskForm` local state; the single writer of a task's values | ✅ |
| Unsaved edits across reload | `sessionStorage` key `nhsn-autosave:{facilityId}:{task}` (off for `Mrn`, which can hold patient ids) | ✅ |
| Reference data (vendors, timezones, codes) | `useQuery`, `staleTime: Infinity`; some also cached at module level (`api/referenceCache.ts`) | ✅ |
| Route, dirty flag, leave guard | `RouterProvider` | ✅ |
| Local UI (open, hover, tab) | `useState` in the component | ✅ |
| Secrets (sFTP credentials) | Never stored. Dedicated write-only API call. | ✅ rule |
| Phase 1 draft (`FacilityDraft`, `migrateDraft`) | `core/onboarding/types.ts` | 🔍 **Legacy.** Not used by the new routing or task flow; `MockApiClient` still keeps it in `localStorage`. Do not build on it. |

**Rules** (from the `nhsn-ui-codegen` skill):

- One source of truth per fact. Do not copy server data into Context or `useState`.
- Do not add a second `QueryClient`, a global state library or a new Context provider without a strong reason.
- Task statuses come **from the BFF**; the UI keeps no unlock rules of its own except to *mirror* them for display (below).

### 5.3 Task foundation (auto-save) ✅

`core/onboarding/tasks/` is the one way a task screen holds and saves its values.

| Module | What it does |
|---|---|
| `registry.ts` | One entry per task: `titleKey`, optional `validate`, and `backup` (sessionStorage on or off). TypeScript rejects a task with no entry. |
| `useTaskForm.ts` | Holds the values, runs `validate` on every change, shows errors after blur or a leave attempt, gives `field(name)` bindings, `update(path, fn)` for rows, `leave()` and `discard()`. |
| `useTaskAutosave.ts` | Saves 1.5 s after the last edit (at most 10 s after the first), one queue per task, sends `rowVersion`, retries with backoff (2 s → 30 s), flushes with `keepalive` on `pagehide`/`visibilitychange`/unmount, and restores the sessionStorage backup. |
| `taskCheck.ts` | `TaskChecker` helper and error codes (`TASK_ERROR`, plus the UI-only `required` and `invalidCharacters`). |
| `rules.ts` | Field rules that mirror the BFF's `FieldValidationRules` (lengths, ranges, FHIR id, URL, ISO durations, pull times). |
| `constants.ts` | Timings, status kinds, `taskErrorKey(code)` → `onboarding:tasks.errors.<code>`. |

Save outcomes, as `autosave.status.kind`:

| Kind | Meaning | What the screen should do |
|---|---|---|
| `saved` / `pending` / `saving` | Normal | Show the auto-save label (`AUTOSAVE_STATUS_LABEL_KEYS`). |
| `invalid` | Client format error, or BFF 422 with field errors | Errors show on the fields; nothing was saved. |
| `retrying` | Network or 5xx error | Label only; it retries by itself. |
| `conflict` | 412: another tab or person saved first | Stop editing; offer a reload (remount the form with fresh task data). |
| `blocked` | 403 or 409 (`errorCode` says why) | Show a persistent message; no retry can help. |

Saving **incomplete** values is normal: the BFF stores them as a draft and keeps the task *In Progress*.
Complete values are written to Link and the task becomes *Complete* in the same save.

### 5.4 Task status for display ✅

`steps/dashboard/tasks.ts` and `taskProgress.ts` turn the BFF's `OnboardingTaskState[]` into the
design's statuses (`na` · `ready` · `progress` · `attention` · `complete`):

- Step 1 is ordered: Facility (needs an EHR vendor), then Server.
- Step 2 tasks (Hsloc, Encounter, Poi, Identity, Mrn) open when Step 1 is complete.
- Step 3 is ordered: Test (needs all of Step 2), then Status.

The router uses the same function (`routeTaskStatus`), so **a URL can never open a task the dashboard shows as locked**.

🔍 These rules duplicate the BFF's prerequisite graph (`OnboardingTaskGraph.cs`). If you change one, change both.

### 5.5 Pending work and known limitations

| # | Item | Status |
|---|---|---|
| S1 | No `TaskPage` (loads the task, shows loading and error states, mounts `useTaskForm`, registers `useLeaveGuard`). ESLint already **forbids screens from calling `getOnboardingTask`/`saveOnboardingTask` directly**, so this component is needed before the first task screen. | ⏳ |
| S2 | No task screen supplies `validate` yet; every registry entry has none, so only the BFF validates. | ⏳ per screen |
| S3 | In BFF mode, `getOnboardingTasks()` rejects; `RouterProvider` then runs guards with `tasks = undefined`, which **allows every task route**. The error is never shown to the user. | ⚠️ |
| S4 | Vendor change: `VENDOR_CHANGE_QUERY_KEYS` lists the caches to invalidate, but nothing calls it yet (`selectVendor` is stubbed). | ⏳ |
| S5 | `types.ts` still holds the Phase 1 draft model; `StepChrome.ts` still exports `useStepChrome`, which needs a `StepHost` that no longer exists. Only `useStableCallback` from that file is live. | 🔍 legacy |
| S6 | `onOnboardingComplete` (host event `nhsn-link:onboarding-complete`) exists in the host bridge but is never called. | ⏳ |

---

## 6. Routing

### 6.1 How it works ✅

- `core/routing/` is the **only** code that may read or write `window.location` / `history`.
- Routes live in **one table**, `routes.ts` (`ROUTES`), with ids and paths in `constants.ts`.
- `navigate()` resolves the guards, runs the current screen's leave guard, then commits (push for a click, replace for a redirect, nothing for Back/Forward), announces the new title to screen readers and notifies the host.

| Route id | Path | Kind | Renders today |
|---|---|---|---|
| `root` | `/` | redirect | → `home` if onboarded, `dashboard` if the Facility task has started, otherwise `welcome` |
| `welcome` | `/welcome` | page | Placeholder ⏳ |
| `dashboard` | `/onboarding` | page | Placeholder with links ⏳ |
| `stage` | `/onboarding/stage/:n` | redirect | → first open task of step *n*, or `dashboard` |
| `facility` · `server` · `hsloc` · `encounter` | `/onboarding/<name>` | task | Placeholder ⏳ |
| `home` | `/home` | page (app) | `Home` (debug view of the user context) 🔍 |
| `configuration` | `/configuration` | page (app) | `ConfigurationScreen` (title only) ⏳ |

Poi, Identity, Mrn, Test and Status have **no routes yet**.

### 6.2 Guards ✅

| Guard | Rule |
|---|---|
| G1 `sessionGuard` | No user, `MissingRequiredRole` or `MissingFacility` → blocked screen. Runs before the router mounts. |
| G2 `lifecycleGuard` | App routes need `isOnboarded`. Onboarding routes are closed after onboarding unless `capabilities.onboardingRevisit`. Task routes need a vendor. |
| G3 `availabilityGuard` | A task the dashboard shows as `na` redirects to the dashboard with a "Requires…" notice. |
| G4 `paramsGuard` | An invalid route param falls back to the parent route. |

### 6.3 Adding a route (example)

```ts
// 1. routing/constants.ts
export const ROUTE_ID = { /* … */ POI: 'poi' } as const;
export const ROUTE_PATH = { /* … */ POI: '/onboarding/poi' } as const;

// 2. routing/routes.ts: add to ROUTES
{
  id: ROUTE_ID.POI,
  path: ROUTE_PATH.POI,
  kind: ROUTE_KIND.TASK,
  area: ROUTE_AREA.ONBOARDING,
  parent: ROUTE_ID.DASHBOARD,
  titleKey: 'onboarding:steps.census',   // check the key exists in BOTH locale sources (§9.3)
  task: TASK_KEY.POI
}

// 3. NHSNLink.tsx: render the screen in RouteOutlet (lazy-load it)
case ROUTE_ID.POI:
  return <PoiStep />;

// 4. Navigate with the router, never with window.location
const {navigate} = useRouter();
void navigate({to: {id: ROUTE_ID.POI}});
// or in JSX:
<RouteLink to={{id: ROUTE_ID.POI}}>{t('…')}</RouteLink>
```

Add a test to `routes.test.ts` / `guards.test.ts` for any new redirect or guard behaviour.

🔍 `STEP_ID`, `STEP_IDS` and `taskStepId()` are a second, older way to name screens (the comment says
"screens still navigate by step id"). Prefer route ids for new code, and keep the two in step if you
add a screen.

### 6.4 Embed routing mode

**Decision (2026-12-17): the embed uses hash routing by default, as Phase 1 did.**

```
https://nhsn-host/ps1500/showNHSNLinkAppExternalLink.action?…#/onboarding/facility
                  └────────── host's: never changed ─────────┘ └──── ours ─────┘
```

| `routing` attribute | Mode | Default base | Use |
|---|---|---|---|
| absent, `hash` or anything unrecognised | **hash** (`createHashHistory`) | `/` | The NHSN host page. |
| `path` | path (`createPathHistory`) | `/nhsnlink` | Only for a host that serves every `{baseurl}/…` path itself. |
| `memory` | memory | `/nhsnlink` | The URL never changes (no reload restore, no deep links). |

Why: the NHSN host serves the page under a per-module prefix (`/ps1500/…` and others) that we can't
know in advance. It resolves its own relative links against the pathname and sends the pathname to its
server on reload. Writing our route into the pathname broke all three in Phase 1 (commit `8f9f9b741`,
PR #2141). The host server cannot serve sub-paths under the page (so `path` mode is out), and we
want reload, bookmarks and Back/Forward to keep the user's screen (so `memory` mode is out). Hash mode
is the only mode that meets both.

What hash mode does:

- Reads and writes only the part after `#`; the host's pathname and query string are kept exactly as served.
- Reload, bookmarks and shared links reopen the same screen (the fragment is never sent to the server), subject to the guards.
- Back/Forward between our screens works. A host anchor such as `#main` (a fragment not starting with `/`) is ignored.
- `RouteLink` renders a fragment-only `href` (`#/onboarding/facility`), so "open in new tab" opens the host page at that screen.
- The shell keeps `path` mode with base `/` (it owns its own page).

**Open question for the host team (P1-3):** does the NHSN host page use the URL fragment (`#…`) for
its own routing or state? Plain in-page anchors are fine. If the host has its own `#/…` router, the
two would clash, and we would need to agree on a fragment prefix or fall back to `memory`.

Rules for developers: never read or write `window.location` or `history` outside `core/routing/`,
build links with `RouteLink` or `useRouter().href()`, and never hard-code a path that starts with `/nhsnlink`.

Host contract (unchanged): `apibaseurl` (default `/api`; the client appends `/nhsn-app-bff/…`),
`locale`, `routing`, `baseurl`. The component never sets an `Authorization` header and never sends a
facility id: the gateway injects the JWT, and the BFF resolves the facility from its claim.
The element also exposes `navigate(path)` and `canLeave()`, and emits `nhsn-link:route-change` and
`nhsn-link:dirty-change`.

---

## 7. API / BFF integration, validation and error handling

### 7.1 The `ApiClient` port ✅

```
Screen → useApiClient() → ApiClient (interface) → BffApiClient | MockApiClient → HttpClient (fetch)
```

- Screens never call `fetch`, never build URLs and never send tokens or facility ids.
- **A new API call is added in four places, in the same change:**
  1. `core/api/ApiClient.ts`: method signature, written in screen terms (no status codes, no URLs).
  2. `core/api/contracts.ts`: request and response types, matching the BFF models.
  3. `core/api/BffApiClient.ts`: the HTTP call.
  4. `shell/mocks/MockApiClient.ts`: an offline version. Mark anything invented `simulated: true`, with obviously fake values.
- **Do not invent a BFF endpoint.** If the BFF lacks it, say so in the PR, and add it to the BFF following the `nhsn-bff-codegen` skill.
- Long-running calls return `Operation<T>`; polling lives in `http.ts` (`pollOperation`), never in a component.
- 🔍 `HttpClient` has `get`, `post` and `put` only. Add `delete` there if you need it, not in a screen.

```ts
// Reading reference data in a screen
const api = useApiClient();
const timezones = useQuery({
  queryKey: [QUERY_KEYS.TIMEZONES],
  queryFn: () => api.getTimezones(),
  staleTime: Infinity
});
if (timezones.isPending) return <NHSNLoadingIndicator />;
if (timezones.isError) return <Alert tone="danger" title={t('…loadFailed')} />;
```

### 7.2 BFF endpoint status

The UI's stubs say "NHSN-App-BFF does not serve these routes yet". **For this repo that is wrong for most
of them.** The BFF registers these endpoint classes in `Program.cs`:

| `ApiClient` method | BFF route | UI (BFF mode) | BFF in this repo |
|---|---|---|---|
| `getOnboardingTasks` | `GET /onboarding/tasks` | ⚠️ stub | ✅ `OnboardingTasksEndpoints` |
| `getOnboardingTask` | `GET /onboarding/tasks/{task}` | ⚠️ stub | ✅ |
| `saveOnboardingTask` | `PUT /onboarding/tasks/{task}` (`If-Match: rowVersion`; 202/412/422/409/403) | ⚠️ stub | ✅ |
| `testServerConnection` | `POST /onboarding/tasks/server/test-connection` | ⚠️ stub | ✅ |
| `pullCensus` / `reviewCensus` | `POST /onboarding/tasks/poi/census-pull` · `/census-review` | ⚠️ stub | ✅ |
| `completeOnboardingTask` | `POST /onboarding/tasks/{task}/completion` | ⚠️ stub | ✅ |
| `selectVendor` | `PUT /onboarding/vendor` | ⚠️ stub | ✅ `OnboardingVendorEndpoints` |
| `renameFacility` | `PUT /onboarding/facility-name` | ⚠️ stub | ✅ `OnboardingFacilityNameEndpoints` |
| `getEncounterWorksheet` / `getHslocWorksheet` | `GET /worksheets/encounter-mappings` · `/hsloc-mappings` | ⚠️ stub | ✅ `WorksheetEndpoints` |
| `getMeasures` | `GET /reference/measures` | ⚠️ stub | ❌ **not served**. The BFF has `GET /reporting-plan/measures` (`getAvailableMeasures`). Decide which one the UI needs. |
| Everything else (`userinfo`, reference data, import/export/completion, FHIR, patients of interest, mappings, MRN intake, reports, reporting plan, static PDFs, localization) | various | ✅ real calls | ✅ |

**Before you restore a stub**, confirm the BFF *deployed to your target environment* matches this repo
(the stubs may have been added because a deployed BFF lagged behind). Then restore the method from the
patch, including the `If-Match`, `keepalive` (≤ 60 KB body) and 60 s census-pull timeout handling.

### 7.3 Error handling

`http.ts` turns every non-2xx response into an `HttpError` that carries the parsed ProblemDetails:

| Helper / field | Status | Meaning |
|---|---|---|
| `isValidationFailed(e)` + `e.fieldErrors` | 422 | Bad format; nothing saved; `{path: [codes]}` |
| `isPreconditionFailed(e)` | 412 | Stale `rowVersion` (someone else saved) |
| `isRefused(e)` + `e.errorCode` | 403 / 409 | Not allowed, or the task's state refuses it |
| `e.downstreamTraceId` | 502 | A Link service failed; quote this id in bug reports |
| `e.listKey` | 424 | Which census list failed |
| `TimeoutError` | — | Request exceeded its timeout (default 30 s) |
| `BffEndpointUnavailableError` | — | ⚠️ A stubbed call. **Nothing handles it today.** |

How to show errors:

- **Retryable, non-blocking** failure → `useNotifications().notifyError(t('…'))` (toast, auto-dismisses after 5 s).
- **Blocking** failure or one needing a decision → a persistent inline message too: the field error, or `<Alert tone="danger">` from `core/fields` (`role="alert"`). Never rely on the toast alone.
- Always show translated text from an i18n key. **Never** show `error.message`, raw server text or stack traces.
- No empty `catch`. A `catch` that deliberately ignores an error says why in one line.
- Disable the action and show a loading state while a request is in flight (`Button loading`).
- Keep partial failures visible ("some IDs were not found"); don't collapse them into a generic error.
- 🔍 There is **no React error boundary** yet. Add one only when asked, at the root or a step boundary.

### 7.4 Validation

- **The BFF is the authority.** It validates every save. Client rules exist only for faster feedback.
- Client rules live **once**, in `onboarding/tasks/rules.ts` (generic) and in the screen's `validate.ts` (task-specific), registered as `validate` in `registry.ts`.
- A `validate` function returns `{errors, missing}`:
  - `errors`: bad format. The task is **not saved** while any exist.
  - `missing`: required but empty. The task **is** saved as a draft and stays In Progress.
  - Empty values must give **no** `errors`.
- Field paths match the BFF's: `timeZone`, `mappings[3].hslocCode`. Use `rowField('mappings', i, 'hslocCode')`.
- Error codes match `OnboardingTaskErrorCodes.cs`; the message key is `onboarding:tasks.errors.<code>`.
- Errors show **on blur** (rows: on row blur) or after a leave attempt, and clear when fixed. The screen decides the timing; components only receive the error string.

```ts
// steps/server/validate.ts (example)
import {TaskChecker, TASK_ERROR, type TaskCheck} from '../../tasks/taskCheck';
import {isValidFhirServerUrl} from '../../tasks/rules';
import type {ServerTaskValues} from '../../../api/contracts';

export function validateServer(values: ServerTaskValues): TaskCheck {
  const check = new TaskChecker();
  const url = check.requireText('fhirServerBaseUrl', values.fhirServerBaseUrl);
  if (url && !isValidFhirServerUrl(url)) {
    check.error('fhirServerBaseUrl', TASK_ERROR.invalidUrl);
  }
  return check.result();
}

// tasks/registry.ts
Server: {titleKey: 'onboarding:tasks.titles.Server', validate: validateServer, backup: true},
```

If a client rule and the BFF rule drift apart, the user only sees the error later, but **keep them in step**,
and test the client rule against the same cases as the BFF.

---

## 8. Shared components

### 8.1 Rules

1. **Compose screens from `core/fields` only.** No raw `<button>`, `<input>`, `<select>`, `<textarea>` or `<table>` outside `core/fields` (rule N3).
2. **Import from `core/fields`**, never from `@nhsn/nhsn-react-core` or `@progress/*` (N4, enforced by ESLint).
3. If a component exists but doesn't match the design, **extend it for every caller**. Don't fork a near-copy.
4. Create a **new** shared component only if the design system defines it, or three or more screens need it. Otherwise keep a small local component in the screen's folder.
5. Components are **controlled** (`value` + `onChange`), take **already-translated** strings (no English defaults) and never call `useApiClient()` or the router.

### 8.2 When to wrap the `.tgz` and when to build custom

The design-system package is `packages/nhsn-react-core-2.4.1.tgz` (Kendo-based).

| Situation | Do this | Example |
|---|---|---|
| The package has a matching component | **Wrap it** and keep our own props. Drive its `Form*` renderers through `fieldProps.ts` (`toRenderProps`, `valueOf`) and render them as JSX. | `TextField` → `FormInput`/`FormTextArea`; `Select` → `FormDropDownList`; `Checkbox` → `FormCheckbox`; `YesNo`/`Segmented` → `FormRadioGroup`; `Badge` → `Badge`; `Alert`/`Banner` → `MessageContainer`; `DataTable` → `DataGrid2` |
| No package component, but a Kendo control fits | **Wrap the Kendo control** with `NO_KENDO_THEME` (in `fieldProps.ts`), so design classes set the look. | `Button` (Kendo `Button`); `NumberStepper` |
| Package or Kendo would break an embed rule (portals to `document.body`, globals) or nothing fits | **Build it** in `core/fields/`. | `Modal`, `Drawer`, `Dialog`, `Link`, `Pill`, `StepCard`, `SubNav`, `SupportIcon`, `SupportTag`, `TimelineNode`, `Toast`, `PieChart`, `Accordion`, `Icon` |

When you wrap, **fill in what the package drops**: the package `Badge` is `aria-hidden` (repeat the label
in a visually-hidden span); `MessageContainer` has no live-region role; `DataGrid2` pages at 10 rows
and has an English empty state; Kendo popups open in `document.body` unless you set
`popupSettings.appendTo` (see `Select`).

🔍 `@progress/*` and `@tanstack/react-query` are **not** in `package.json`. They are installed only as
transitive dependencies of the `.tgz`. Code imports them directly (`Button`, `fieldProps`, `AppRoot`).
If the tarball changes its dependencies, the build breaks. Ask before adding them as direct
dependencies (task **P2-5**).

### 8.3 Inventory

| Component | Notes |
|---|---|
| `Button` | `kind`: `'text'` (default), `'icon'` (needs a `label` that names the row), `'status'` (non-interactive). Variants: `primary`, `tertiary`, `outline`, `subtle`, `danger`. **Default size `md`**. `loading`, `loadingLabel`, `hint`, `fullWidth`. |
| `Link` | **Default `learn-more`** (opens the Help drawer). Use `variant="inline" \| "chip" \| "chip-lg"` for text links. |
| `TextField` | 🔍 `required` **defaults to `true`**. Pass `required={false}` for optional fields. `type="textarea"`, `maxLength` + `showCount`, `info`, `hint`, `success`. |
| `Select`, `Checkbox`, `YesNo`, `Segmented`, `NumberStepper` | Kendo-backed; keyboard behaviour comes from Kendo. |
| `Alert`, `Banner` | `tone`: `success`, `warning`, `danger`, `info`, `pause`. `danger`/`warning` are `role="alert"`. |
| `Modal`, `Drawer`, `Dialog` | Rendered inline (not portalled). See 8.4. |
| `DataTable` | Wraps `DataGrid2` in local mode. |
| `StepCard`, `SubNav`, `TimelineNode`, `SupportIcon`, `SupportTag`, `Pill`, `Badge`, `PieChart`, `UploadCard`, `InfoTip`, `Toast`, `Accordion`, `Icon` | Design-system pieces. Read each file for props. |
| `layout.tsx` helpers | `StepActions`, `InlineSpinner`, `RequiredAsterisk`, `NewTabAnnouncement`, `AcronymText`/`acronymLabel` (screen readers spell out HSLOC, POI, EHR), `HeadingPause`, `SidePanel(Layout)`, plus re-exports `NHSNLoadingIndicator`, `MessageContainer`, `FormSection`, `PageHeader`, `NoData`, `RequiredFieldNotice`. Use these only where no design-system component covers the need. |
| Toasts | Always through `useNotifications()` (`notifySuccess`, `notifyError`, `notifyInfo`). Never build another toast stack. |

### 8.4 Overlaps to resolve — 🔍

- **`Dialog` vs `Modal` vs `Drawer`.** `Dialog` (added after the patch, `placement: 'center' | 'side'`) covers both a centred modal and a side panel. `Modal` and `Drawer` came with the patch. All three implement their own focus handling. Until the team picks one, use **`Modal`** for centred confirmations and **`Drawer`** for the Help panel, unless the design names `Dialog`. Don't add a fourth.
- **Icons**: there are two icon sources, `react-icons/lu` and the design's own SVGs in `icons.tsx` (`Icon name="arrowRight"`). `Button` and `Link` accept both. Use `icons.tsx` only for the design's own glyphs.
- **Styling**: `nhsn-tokens.css` holds only a few "Blend V3.2" tokens (primary, ink, surface, radii and so on), not the full token set the skill describes. Several components import it directly. `styles.scss` imports the package CSS **without** a cascade layer, although the skill says it should be in `layer(nhsn-core)`. Check how the result looks in the embed build before relying on CSS overrides.

---

## 9. Development guidelines

### 9.1 Non-negotiables (summary of `nhsn-ui-codegen`)

| # | Rule |
|---|---|
| N1 | **Reuse before creating.** Search `core/fields`, `core/onboarding`, `core/shared`, `core/api` and the other screens first. |
| N2 | **Extract on the second use.** A block of 10+ lines that already exists elsewhere gets extracted, not pasted. |
| N3 / N4 | Shared components only; import them from `core/fields` only. |
| N5 | One rule, one place: validation in `rules.ts`/`validate.ts`, query keys in `QUERY_KEYS`. |
| N6 / N7 | Delete, never comment out. Remove what you orphan (CSS, constants, types, i18n keys, tests). |
| N8 | Tests ship with the code. New logic in `src/core` comes with its test. |
| N9 | Tokens only: no hex colours, no `!important` in new CSS. |
| N10 | Files stay under about 350 lines. Don't grow a file that is already over it (`NHSNLink.css`, `MockApiClient.ts`, `contracts.ts`, `BffApiClient.ts`, `appConstants.ts`, `useTaskAutosave.ts`). |
| N11 | No made-up results in `core/`: no sample data, fake ids or simulated success. A button that can't work yet is disabled with a visible reason. |
| N12 | Comments only where they say *why*, on declarations. No narrating comments. |
| N13 | No string or number literals in logic: put them in a `constants.ts` next to the feature (or `core/shared/`). Types go in `types.ts`. i18n keys and CSS class names stay literal so they can be searched. |

### 9.2 Embed safety

- No `:root`, `html`, `body` or global `@keyframes` in CSS; scope everything under `.nhsn-link` (the embed build also scopes CSS through `postcss.embed.js`).
- No portals to `document.body`; no `window` globals; avoid reading `document` (🔍 `Dialog.tsx` and `useTaskForm` use `document.activeElement` / `querySelector` within their own subtree; don't extend that pattern to host-page access).
- Listen on `window`, not `document`, when you must (see `useTaskAutosave`).
- No tokens, PHI or credentials in logs, URLs, `localStorage` or task values.
- New CSS classes: `nhsn-link__*` for screens, `nhsn-link__ds-*` for shared components.

### 9.3 i18n

- Every visible string comes from a key. Namespaces: `common`, `onboarding`, `configuration`.
- **Add each key in two places**: `NHSN-App-BFF/Localization/en-US/<ns>.json` (served at runtime, the source of truth) **and** `NHSN-App-UI/src/core/localization/bundled/<ns>.json` (offline fallback shipped in the bundle). Add `es` in the BFF where you can.
- Tests use the inline resources in `src/test-setup.ts`; add the keys your assertions need there.
- 🔍 `appConstants.ts` has English-only `MONTH_NAMES` and `PREVIEW_MEASURE_NAME`. Don't render them directly; format dates with `Intl` and the active locale.

### 9.4 Skill files: what is out of date

The skills in `NHSN-App-UI/.claude/skills/` (`nhsn-ui-codegen`, `nhsn-ui-review`, `nhsn-bff-codegen`,
`nhsn-bff-review`) are the coding standard. Their **rules** apply. These **references** in them do not match this repo:

| Skill says | Reality here |
|---|---|
| Project `nhsn/NHSN-App-UI-New` | It is `nhsn/NHSN-App-UI`. |
| "the old UI's fields (`nhsn/NHSN-App-UI/src/core/fields/`)" as wrapping reference | The old UI is now `nhsn/NHSN-App-UI-Phase1/src/core/fields/`. |
| `onboarding/flow.ts` / `STEPS`, `OnboardingProvider`, `useOnboarding()`, `StepHost` | Do not exist. Use `routing/routes.ts` and `RouterProvider`. |
| `useTaskScreen`, `TaskPage` | Do not exist yet (S1). |
| `fields/kendoTheme.ts` | `NO_KENDO_THEME` lives in `fields/fieldProps.ts`. |
| `HelpRail` component | Does not exist. |
| `npm run check:skill`, `npm run test:boundary` | Broken (§4.4). |
| `styles.scss` imports the package CSS into `layer(nhsn-core)` | It doesn't; a plain `@import`. |
| Full token set (`--fs-*`, `--s-*`, `--shadow-*`, Inter) in `nhsn-tokens.css` | Only a small subset; the font stack starts with `Public Sans`. |
| `../Design/claude-design-export/` | Not in this working copy; get it from the team. |

### 9.5 Don't copy these patterns

| Pattern | Where | Why |
|---|---|---|
| `unavailable()` stubs | `BffApiClient.ts` | Temporary; hides real endpoints. |
| `Placeholder` route rendering | `NHSNLink.tsx` | Temporary shell. |
| `FacilityDraft` / `migrateDraft` / `DRAFT_SCHEMA_VERSION` | `onboarding/types.ts` | Phase 1 draft model. |
| `useStepChrome` / `StepChromeContext` | `onboarding/StepChrome.ts` | Needs `StepHost`, which no longer exists. |
| Hard-coded sample data in `core` (`HSLOC_REFERENCE`, `MOCK_APPLIED_TASKS`, `PREVIEW_MEASURE_NAME`) | `appConstants.ts` | Breaks N11; fixtures belong in `shell/mocks`. |
| Hex colours, `!important` | `NHSNLink.css` | Legacy; breaks N9. |
| `Home` showing groups and access state | `Home.tsx` | A debug view, not a product screen. |
| `key={index}` | `fields/layout.tsx` (`AcronymText`) | Fine there (the list never reorders); use data keys elsewhere. |
| Literal `5000` toast timeout | `NotificationProvider.tsx` | Breaks N13; move to a constant when you touch it. |

---

## 10. Building a new screen: step by step

1. **Check the design.** Get the v4 prototype, `COMPONENTS.md` and `CORRECTIONS.md` from the team. Don't copy the prototype's markup, timers or sample data.
2. **Check the BFF.** Find the endpoint(s) the screen needs in `NHSN-App-BFF/Presentation/Endpoints/`. For a task screen, check whether its `BffApiClient` methods are still stubs (§7.2).
3. **Reuse check.** Search `core/fields`, `core/onboarding/tasks`, `core/shared`, `core/api` and Phase 1's equivalent screen (for behaviour only, not for code style).
4. **Create the folder** `src/core/onboarding/steps/<screen>/` with `<Screen>Step.tsx` (default export, so it can be lazy-loaded), and `constants.ts`, `types.ts`, `validate.ts` and tests as needed. A step never imports another step.
5. **Add the route** (§6.3) and render it in `RouteOutlet`.
6. **For a task screen**, wire the task foundation:
   - Until `TaskPage` exists, write a thin loader that fetches the task, shows loading and error states, then mounts the form. Better: build `TaskPage` once in `core/onboarding/tasks/` and reuse it (S1), because ESLint forbids calling `getOnboardingTask` from a step.
   - Register `validate` in `registry.ts`.
   - Register the leave guard: `useLeaveGuard(form.leave, isUnsaved(form.autosave.status.kind))`.
   - Write each save's `tasks` back to the cache: `queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, tasks)`.
7. **Strings**: add keys to the BFF locale files and the bundled copy (§9.3).
8. **Tests**: unit-test `validate.ts` and any pure logic; component-test with `MockApiClient` injected.
9. **Done check**: `npm run verify` (Node ≥ 20.19), a manual run in **Mock** and **BFF** harness modes, a keyboard-only pass, and a review against the `nhsn-ui-review` skill.

Illustrative task form body. It assumes a `TaskPage`-style parent has already loaded `detail` and passes it in;
**that parent does not exist yet**:

```tsx
// steps/server/ServerForm.tsx (illustrative)
import {useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import type {OnboardingTaskDetail} from '../../../api/contracts';
import {TextField} from '../../../fields';
import {useLeaveGuard} from '../../../routing/RouterProvider';
import {ONBOARDING_TASKS_QUERY_KEY} from '../../../shared/appConstants';
import {isUnsaved} from '../../tasks/constants';
import {useTaskForm} from '../../tasks/useTaskForm';

interface Props {
  facilityId: string;
  detail: OnboardingTaskDetail<'Server'>;
}

export function ServerForm({facilityId, detail}: Props) {
  const {t} = useTranslation('onboarding');
  const queryClient = useQueryClient();
  const form = useTaskForm({
    facilityId,
    task: 'Server',
    initialValues: detail.values,
    rowVersion: detail.rowVersion,
    onSaved: tasks => queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, tasks)
  });
  useLeaveGuard(form.leave, isUnsaved(form.autosave.status.kind));

  const url = form.field('fhirServerBaseUrl');
  return (
    <section ref={form.rootRef}>
      <TextField
        label={t('…fhirServerBaseUrl.label')}
        value={url.value ?? ''}
        onChange={url.onChange}
        onBlur={url.onBlur}
        error={url.error}
      />
    </section>
  );
}
```

---

## 11. Pending tasks and known issues

Priority: **P1** blocks real screens or release · **P2** should be done soon · **P3** cleanup.

| ID | Item | Area | Priority |
|---|---|---|---|
| P1-1 | Restore the 10 stubbed `BffApiClient` methods the BFF serves (tasks, vendor, facility name, worksheets), including `If-Match`, `keepalive` and the census timeout. Decide what replaces `getMeasures`. Confirm against the deployed BFF first. | API | P1 |
| P1-2 | Build `TaskPage` / `useTaskScreen` (load task, loading/error/conflict states, mount `useTaskForm`, leave guard, cache write-back). Fix the ESLint messages and skills to match. | State | P1 |
| P1-3 | Embed routing. **Decided: hash routing restored as the embed default** (§6.4). **Still open:** confirm with the host team that the NHSN page does not use the URL fragment for its own routing. | Routing | P1 (one open question) |
| P1-4 | Restore `vitest.boundary.config.ts` so `npm run test:boundary` runs, and run it in CI. | Security | P1 |
| P1-5 | Document or enforce the Node version (`engines` field or `.nvmrc`, ≥ 20.19). | Tooling | P1 |
| P1-6 | Fix the 149 failing tests: `styles.test.ts` expects `nhsn-link__ds-*` classes the stylesheets don't define (144); `useTaskForm.test.tsx` expects Server validation the registry doesn't have yet (5). | Tests | P1 |
| P2-1 | Surface `getOnboardingTasks` failures instead of silently allowing every route (S3). | Routing | P2 |
| P2-2 | Build the screens: Welcome, Dashboard, Facility, Server, Hsloc, Encounter; add routes and screens for Poi, Identity, Mrn, Test and Status. | Screens | P2 |
| P2-3 | Wire the vendor change: `selectVendor` → invalidate `VENDOR_CHANGE_QUERY_KEYS`. | State | P2 |
| P2-4 | Choose between `Dialog`, `Modal` and `Drawer` (§8.4). | Components | P2 |
| P2-5 | Add `@tanstack/react-query` and the `@progress/*` packages used directly as explicit dependencies, or confirm they must come from the tarball. | Build | P2 |
| P2-6 | Add the e2e scripts and `@playwright/test` back, and rewrite the specs for the new screens. | Tests | P2 |
| P2-7 | Restore `scripts/skill-check.mjs` (UI) and `scripts/new-task.mjs`, or remove the npm scripts. | Tooling | P2 |
| P2-8 | Call `onOnboardingComplete` when onboarding finishes (S6). | Host | P2 |
| P2-9 | Rewrite `NHSN-App-UI/README.md` (still describes Phase 1) and update the skills' paths (§9.4). | Docs | P2 |
| P3-1 | Remove Phase 1 leftovers once nothing uses them: `FacilityDraft`/`migrateDraft`, `useStepChrome`, Phase 1 constants in `appConstants.ts`, Phase 1 styles in `NHSNLink.css`, the draft in `MockApiClient`. | Cleanup | P3 |
| P3-2 | Move sample data out of `core/shared/appConstants.ts` into `shell/mocks`. | Cleanup | P3 |
| P3-3 | Put the package CSS in a cascade layer as the skill describes, or update the skill. | Styling | P3 |
| P3-4 | Replace `Home`'s debug view with the real post-onboarding home. Build `ConfigurationScreen`. | Screens | P3 |
| P3-5 | Add the vendor PDFs to `NHSN-App-BFF/Documents/` or point `DocumentProvider` at `StaticAssets/`. | BFF | P3 |
| P3-6 | Harness: default to Mock mode, or update the docs. | Shell | P3 |

---

## 12. Verify before you reuse: checklist

Before you copy or call existing code, ask:

- [ ] Is it **implemented**, or a stub or placeholder? (`BffApiClient` stubs, `Placeholder`, `Home`, `ConfigurationScreen`)
- [ ] Does it belong to the **Phase 1 model**? (`FacilityDraft`, `StepHost`, `useStepChrome`, `STEP_ID`-based navigation, Phase 1 CSS and constants)
- [ ] Does the **BFF route really exist**, in this repo *and* in the deployed environment?
- [ ] Does it **work in both harness modes**? Mock can hide a missing BFF route.
- [ ] Are you relying on a **component default** that changed? (`Button` size, `Link` variant, `TextField required`)
- [ ] Does the **skill or comment** you're following point to a file that exists?
- [ ] Is the client **validation rule** the same as the BFF's (`FieldValidationRules.cs`, `OnboardingTaskErrorCodes.cs`)?
- [ ] Is the **dashboard rule** the same as the BFF's (`OnboardingTaskGraph.cs`)?
- [ ] Is every string **translated** and present in both the BFF locale files and the bundled copy?
- [ ] Is anything you add **embed-safe**: no globals, no portals, no host `document` access, no secrets in storage?
- [ ] Did you run `npm run verify` on Node ≥ 20.19, and say in the PR that `test:boundary` could not run?

---

## 13. References

| What | Where |
|---|---|
| UI coding standard | `NHSN-App-UI/.claude/skills/nhsn-ui-codegen/SKILL.md` and `references/*.skill.md` |
| UI review checklist | `NHSN-App-UI/.claude/skills/nhsn-ui-review/SKILL.md` |
| BFF coding standard and open team decisions (D1–D6) | `NHSN-App-UI/.claude/skills/nhsn-bff-codegen/` (`references/team-decisions.skill.md`) |
| BFF overview | `NHSN-App-BFF/README.md` |
| BFF endpoints | `NHSN-App-BFF/Presentation/Endpoints/*.cs` (registered in `Program.cs`) |
| BFF task rules | `NHSN-App-BFF/Application/Services/Onboarding/Tasks/` (`OnboardingTaskGraph`, `TaskValidation`, `OnboardingTaskErrorCodes`) and `Services/Onboarding/FieldValidationRules.cs` |
| BFF localization (source of truth) | `NHSN-App-BFF/Localization/{en-US,es}/` |
| Harness server configuration (still accurate) | `NHSN-App-UI/README.md` → "Test harness server configuration" |
| Original patch | `nhsn-ui-new-foundation.patch` (search it to recover the original stubbed methods) |
| Previous UI (behaviour reference) | `NHSN-App-UI-Phase1/` |
| Design handoff (v4 prototype, `COMPONENTS.md`, `CORRECTIONS.md`) | `nhsn/Design/claude-design-export/` (gitignored; ask the team) |
