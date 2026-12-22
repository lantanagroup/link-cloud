# Styling

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Styling

Scoping rules are in `embed.md`. Token, focus, icon and font rules are in `shared-components.md`. How to turn wireframe values and breakpoints into CSS is in `design-reference.md`. In addition:

* **Where rules live.** Classes shared across screens go in the global component stylesheet. A screen's own classes go in that screen's stylesheet, next to its component and imported by it. Do not put one screen's rules in the global file.
* **Every class has a rule.** The styles test fails unless every `nhsn-link__*` class used in a `.tsx` has a matching rule in a stylesheet under `core`. Run it after adding or renaming a class, and delete a class's rule when you delete its last use (N7).
* **Tokens only (N9).** No hex colours and no `!important`. Use a token for every colour, size, space, radius and shadow it covers, and add a token when none matches. Where the stylesheet already bridges the design-system package's theme variables, reuse them instead of hard-coding.
* **Specificity, not force.** If a rule loses to a package or element rule, raise its specificity under an `nhsn-link__` parent. Do not use `!important`.
* **Width.** Do not size a component from the viewport. Follow the responsive rules in `design-reference.md`.
* **Icons.** Decorative icons are `aria-hidden`; a meaningful icon, or an icon-only control, has an accessible name (see `accessibility.md`).
