# Comments and pull requests

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Comments

* Comments go on **descriptions only**: a class, interface, endpoint, method, property, or a group of constants. They say what it is for and why it is shaped that way (NB15).
* `///` XML docs on every port (interface) method, with `<remarks>` for idempotency, concurrency and surprising Link behavior.
* A `//` header on adapters (the Link routes covered), services (the hazards handled), endpoint classes (the UI screen served), settings classes and exception handlers (why this status).
* `//` above a non-obvious default, constant or `JsonIgnore` saying *why*. A `#region` name is enough for a plain group of constants.
* **No comments inside a method body or between statements.** If a line needs explaining, put the reason in the method's description, or give the code a clearer name.
* No comments that repeat the code, no commented-out code, and no `TODO` without a ticket.
* When you change code, fix any comment your change made wrong.
* Do not use primary constructors or `ArgumentNullException` guards in BFF classes; the house style is explicit constructors with `private readonly` fields and no null guards.

---

# Pull Requests

* The title starts with `LEGLINK-XXX: `: an uppercase key, a colon, then a **space**. Use `TECH_DEBT:` only for changes that don't alter behavior, and `DOCS:` for documentation only.
* The description uses the `AGENTS.md` template: Description of Changes / Testing Performed / Unit Testing / Documentation Updated, and says what you ran.
* If the BFF's contract, configuration or setup changed, update `nhsn/NHSN-App-BFF/README.md`.
* A breaking UI contract change says so in the description and ships with the UI change.
