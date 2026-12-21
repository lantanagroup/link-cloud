# Verification and design comparison

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Verification

Run from the UI project folder (`nhsn/NHSN-App-UI`):

```bash
npm run verify         # typecheck + lint + vitest (includes the styles test)
npm run test:boundary  # when imports, styles or the embed entry changed
```

For UI changes, also run `npm start` (mock mode) and use the feature in a browser: the happy path, an error, an empty state, keyboard only, and a narrow width.

`npm install` needs the design-system package tarball in `packages/` (gitignored, supplied separately). If it is missing, say so instead of working around it.

If a script fails to start because its config or script file is missing, that is a check you could not run: say so. Do not claim it passed, and do not replace it with a weaker check without saying that you did.

## Design Comparison

For a screen or component built to the design, compare it with the wireframe before reporting done. Passing the checks above does not show it matches.

1. Open the wireframe (`nhsn/NHSN-Onboarding-Wireframes/`, see `design-reference.md`) in a browser and reach the same screen and state through its own navigation, including error, empty, locked and complete states.
2. Open the built screen in the shell at the same state.
3. Compare both at the wireframe's desktop width, then at a narrow width below the wireframe's smallest breakpoint, with screenshots side by side. Check layout and alignment, sizes and spacing, type, colours, borders and radii, icons, copy, and every state the screen has (hover, focus, error, disabled, empty, loading).
4. Where a number matters, read it rather than eyeballing: compare the computed style of the same element in both pages.
5. The component is embedded in a host page, so a viewport width is not the width it gets. For a layout that changes with width, also check the built screen inside a narrow container in the embed build (see `embed.md`).
6. Fix each difference, or list it under Open Items with the reason (accessibility rule, embed rule, open design question).

If the wireframe could not be opened, say the comparison was static and from the markup only.
