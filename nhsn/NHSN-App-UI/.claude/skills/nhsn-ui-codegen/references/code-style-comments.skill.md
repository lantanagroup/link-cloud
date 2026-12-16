# Code style and comments

Detail file of the `nhsn-ui-codegen` skill. Read it when you format code or write comments. The Non-negotiables (N1 to N11) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Code Style

Match the file you are editing. In this project:

* 2-space indentation, single quotes, semicolons.
* Braces in imports and objects are written without inner spaces in most files (`{useState}`), but a few files differ. Follow the file.
* Trailing commas are used inconsistently; follow the file.
* The root `.editorconfig` only sets the charset for TypeScript files, so there is no formatter config to rely on; the file you are editing is the rule.
* Do not reformat lines you did not change.

---

# Comments

Keep comments lean and meaningful. Good names and small functions do most of the explaining.

Write a comment only when it adds something the code cannot say:

* **Why** a non-obvious choice was made (a workaround, a browser or screen-reader quirk, an embed or host constraint, a backend behaviour).
* A constraint or invariant a future editor could break (for example "must match `OnboardingTaskGraph` in the BFF").
* A short doc comment on an exported function, hook or prop when its contract is not clear from the signature.

Style:

* One line where possible; two or three at most. If it needs a paragraph, the code probably needs restructuring, or the explanation belongs in documentation.
* State the point directly. No filler, no restating the next line, no narration of the steps.
* Keep them current. Change or delete a comment when you change the code it describes.

Do NOT write:

* Comments that repeat the code (`// set loading to true`, `// loop over rows`).
* Section banners, decorative separators or large header blocks on a file or function.
* Commented-out code. Delete it; git keeps the history. (`flow.ts` and `layout.tsx` keep commented-out steps and components on purpose for now; do not add to them.)
* `TODO` or `FIXME` without a reason and an owner or ticket, and not at all for work you could do now.
* Comments that talk about the conversation, the task or how the code was produced ("added as requested", "new implementation", "fixed bug").
* Long explanations of the design in code. Put those in the PR description or project docs.

Existing comments: leave them alone unless the change makes them wrong. Do not rewrite or trim comments in lines you did not otherwise change. New code should be leaner than the existing long explanatory comments on hard-won quirks.
