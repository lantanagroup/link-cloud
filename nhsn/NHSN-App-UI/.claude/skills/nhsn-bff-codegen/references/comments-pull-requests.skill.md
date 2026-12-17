# Comments and pull requests

Detail file of the `nhsn-bff-codegen` skill. Read it when you write comments or prepare a pull request. The Non-negotiables (NB1 to NB15) in `SKILL.md` always apply. Section names mentioned below may live in other files in this folder; the Reading map in `SKILL.md` says where.

---

# Comments

* Comments go on **descriptions only**: a class, interface, endpoint, method, property, or a group of constants. They say what it is for and why it is shaped that way (NB15).
* `///` XML docs on ports (interfaces), with `<remarks>` for idempotency, concurrency and surprising Link behavior.
* A `//` header on adapters (the Link routes covered), services (the hazards handled), endpoint classes (the UI screen served), settings classes and handlers (why this status).
* `//` above a non-obvious default, constant or `JsonIgnore` saying *why*. A `#region` name is enough for a plain group of constants.
* **No comments inside a method body or between statements.** If a line needs explaining, put the reason in the method's description, or give the code a clearer name.
* No comments that repeat the code, no commented-out code, and no `TODO` without a ticket.

---

# Pull Requests

* The title starts with `LEGLINK-XXX: `: an uppercase key, a colon, then a **space**. Use `TECH_DEBT:` only for changes that don't alter behavior, and `DOCS:` for documentation only.
* The description uses the `AGENTS.md` template: Description of Changes / Testing Performed / Unit Testing / Documentation Updated, and says what you ran.
* If the BFF's contract, configuration or setup changed, update `nhsn/NHSN-App-BFF/README.md`.
