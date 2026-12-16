# Styling

Detail file of the `nhsn-ui-codegen` skill. Read it when you write CSS. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Styling

The CSS scoping rules are in `embed.skill.md` and the token rules under the design system. In addition:

* Shared classes live in `src/core/NHSNLink.css`; a step's own classes live in its `steps/<screen>/<Screen>Step.css`. `src/core/styles.test.ts` fails unless every `nhsn-link__*` string used in a `.tsx` has a `.nhsn-link__*` rule in one of those.
* Reuse existing `--kendo-*` variables (still used in `NHSNLink.css`) and design tokens. No new hard-coded hex colors; add a token instead.
* Icons come from `react-icons`. Decorative icons are `aria-hidden`; meaningful ones have an accessible name.
