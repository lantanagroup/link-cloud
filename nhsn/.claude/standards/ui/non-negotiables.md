# Non-negotiables

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. These rules always apply and are the most often broken. Each has a number (N1 to N13) so a workflow or a review can point at it. See `README.md` for where every other rule lives.

No script checks these rules. The author checks them while writing, and a reviewer checks them by reading the diff.

| # | Rule | How it is checked |
|---|---|---|
| N1 | **Reuse before creating.** Before you write a component, hook, query, validator, constant or style, search for one that already does the job and use it. If one almost fits, extend it for every caller. Do not fork a near-duplicate. | Reuse check, in your report |
| N2 | **Extract on the second use.** If the code you are about to write is a block of about 10 lines or more (JSX, a query, a validator, a CSS block) that already exists in another file, extract it and use it from both places. Never paste it. | By reading the diff |
| N3 | **Shared components only.** No raw `<button>`, `<input>`, `<select>`, `<textarea>` or `<table>` outside `core/fields`. Use the `fields` component, or extend it. | By reading the diff |
| N4 | **Import from `core/fields` only.** Never import `@nhsn/nhsn-react-core` or `@progress/*` outside `core/fields`. | By reading the diff |
| N5 | **One rule, one place.** A validation rule, a query key or a constant exists once, and every screen imports it. Task field rules live in the task rules module under `onboarding/tasks/`, and query keys in the shared query-key constants. | Reuse check, and by reading the diff |
| N6 | **Delete, never comment out.** Git keeps the history. | By reading the diff |
| N7 | **Remove what you orphan.** When you delete or replace something, delete what only it used: CSS classes, constants, types, i18n keys, exports and tests (checklist below). | Removal checklist, in your report |
| N8 | **Tests ship with the code.** New or changed logic in `src/core` comes with its test in the same change. If you think none is needed, say why in Open Items. | By reading the diff |
| N9 | **Tokens only.** No `!important` and no hex colours in CSS. Use the tokens in `nhsn-tokens.css`. | By reading the diff |
| N10 | **Files stay small.** A new file stays under about 350 lines. A file already over 350 lines does not grow: put the new logic in a new file next to it. | By reading the diff |
| N11 | **No made-up results.** No sample data, fake ids or simulated success in `core/`. A button that cannot work yet is disabled with a visible reason. It does not show a message that pretends it worked. | By reading the diff |
| N12 | **Comments only where they add something.** Do not write a comment that restates the code, narrates a step, or sits between statements inside a function, a component body or JSX. Keep a short comment only on a declaration (type, prop, exported function or constant group) where it says why or what a reader cannot see from the code. Delete such a comment you find in a file you touch for another reason only when you are already editing those lines. | By reading the diff |
| N13 | **No string or number literals in logic.** A field name, form path, route or storage key, query-key part, row-key prefix, file name, separator, delay or threshold that a feature uses is defined once, in a `constants.ts` next to the feature (or in `core/shared/` when two features use it), and imported at every site. Type aliases and prop interfaces go in a `types.ts` next to the feature, not above the component that uses them. Translation keys stay literal so they can be searched, and so do CSS class names. Check existing constants first (N1) before adding one. | By reading the diff |

## N7 removal checklist

When a change deletes or replaces a screen, component, hook, function or feature, find what only it used and delete that in the same change:

1. Its CSS classes and styles. A search for the class name under `src` returns nothing.
2. Its constants, types and exports. Nothing else imports them.
3. Its i18n keys, in every locale file.
4. Its tests and test fixtures.
5. Its imports. Do not leave code behind as a comment (N6).

Search for each name you removed. Anything still referenced stays. Anything unreferenced goes.
