# NHSN UI standards

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. Every rule lives once, in the file below that covers its area. Workflows (code generation, review) cite a rule by file and, for the Non-negotiables, by number. Read `non-negotiables.md` first; it always applies. Paths in these files are relative to `nhsn/NHSN-App-UI/` unless stated otherwise.

## Where each rule lives

| You are working on | Read |
|---|---|
| Any change (always) | `non-negotiables.md` |
| A screen, component, button, field, table or modal; using the design system | `shared-components.md` |
| A screen built to the design; the folder shape of a step | `design-reference.md` |
| Styles, imports, DOM access or anything that could leak into the host page | `embed.md` |
| New files, imports between folders, how a component is structured | `architecture-components.md` |
| `useEffect`, `useMemo`, `useCallback`, async work in a component | `hooks.md` |
| State, API calls, queries, error handling | `state-data-errors.md` |
| Forms, validation, task screens, translated text | `forms-i18n.md` |
| CSS | `styling.md` |
| Any interactive element, labels, focus, announcements | `accessibility.md` |
| Secrets, sensitive data, untrusted input, unsafe HTML or URLs | `security.md` |
| Types, performance | `typescript-performance.md` |
| Tests | `testing.md` |
| Code style, comments | `code-style-comments.md` |
| Running checks, comparing a screen with the design | `verification.md` |

A section name mentioned inside one file may live in another; use this table to find it.

## Precedence: standards over neighbouring code

* Copy naming, structure, imports and idiom from neighbouring code. Never copy a defect.
* Where a neighbour breaks a rule in these standards, follow the standard, not the neighbour.
* Inside an oversized file, do not grow it (N10): put new logic in a new child component or hook file next to it and import it.
* Do not fix existing violations as part of an unrelated change. Report them in Open Items.

## Project facts

* React 18, TypeScript with `strict: true`, webpack, vitest, i18next.
* One codebase, two outputs: an embeddable web component loaded by a host application, and a standalone shell used only for development.
* The component is embedded in a host page, so it must not leak styles, globals or secrets (`embed.md`).
* Data access goes through an `ApiClient` port with a real `BffApiClient` and an offline `MockApiClient`.
* Shared components live in `core/fields`; it is the only place the design-system package may be reached.
