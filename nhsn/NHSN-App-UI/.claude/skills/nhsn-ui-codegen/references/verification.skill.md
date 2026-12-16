# Verification and design comparison

Detail file of the `nhsn-ui-codegen` skill. Read it when you run checks or compare a screen with the design. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Verification

Run from `nhsn/NHSN-App-UI-New`:

```bash
npm run verify         # typecheck + lint + vitest (includes styles.test.ts)
npm run test:boundary  # when imports, styles or the embed entry changed
```

For UI changes, also run `npm start` (port 4300, mock mode) and use the feature in a browser: the happy path, an error, an empty state, keyboard only, and a narrow viewport.

`npm install` needs `packages/nhsn-react-core-2.4.1.tgz` (gitignored). If it is missing, say so instead of working around it.

If you could not run a check, say so. Do not claim it passed.

## Design Comparison

For a screen or component built to the design, compare it with the design before reporting done. Passing the checks above does not show it matches.

1. Open the v4 prototype in the browser (it needs `support.js` beside it) and go to the same screen and state. Use its Tweaks panel to reach error and partial states.
2. Open the built screen in the shell at the same state.
3. Compare both at 1440px wide, then at a narrow width (about 768px), with screenshots side by side. Check layout and alignment, sizes and spacing, type, colours, borders and radii, icons, copy, and every state the screen has (hover, focus, error, disabled, empty, loading).
4. Where a number matters, read it rather than eyeballing: the README value, or the computed style of the element in both pages.
5. Fix each difference, or list it under Open Items with the reason (accessibility rule, embed rule, step model, open design question).

If the prototype could not be rendered, say the comparison was static and from the markup only.
