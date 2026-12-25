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

## Task pages

Every onboarding task screen shares one frame, so a new task looks like the others without screen CSS. The values come from the wireframe's task page, read as computed styles at desktop width.

* **Frame.** `TaskLayout` draws the app header, the task rail and the footer. A task screen renders only its own content inside it. Do not give the screen root its own padding, scroll container (`height: 100%`, `overflow`), page background or negative margins; the task layout scrolls the whole page.
* **Stack.** Wrap the screen's heading and sections in one element with the shared `nhsn-link__task-page` class. It stacks its children `--nhsn-task-stack-gap` (28px) apart and caps the width at `--nhsn-task-page-max`. Do not set another gap or max width on the screen.
* **Heading.** Use `PageHeader` for the step heading, title, status chip, description, experts and "What finishes this task". Build the step heading with `taskOverline(t, taskId)` from `onboarding/taskSteps.ts`; never assemble "Step N · Title" by hand. `PageHeader` owns the spacing: the step heading sits 28px above the title (worksheet actions do not push it down), the description 10px below the title, and the meta row 24px below and 32px above the first section.
* **Sections.** Put each group of fields in `Section`. Do not restyle its padding, gap, border or radius per screen.
* **Footer.** Declare the footer with `useTaskFooter` (labels, counts, done text, handlers). `TaskLayout` renders it in the content column, sticky at the bottom. Do not build a footer in the screen; if a screen needs something the footer lacks, add an optional field to `TaskFooterSnapshot`.
* **Header spacing.** The app header's shadow and bottom margin, and the gap between the header and the rail, belong to `AppHeader` and `TaskLayout`. Do not adjust them from a screen.
