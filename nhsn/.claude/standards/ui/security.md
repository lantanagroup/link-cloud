# Security and sensitive data

UI standard. Applies to writing and reviewing code in `nhsn/NHSN-App-UI`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Secrets and sensitive data

* No keys, tokens or credentials in source, in `process.env` reads, in the bundle, in task values, in `localStorage` or `sessionStorage`, in URLs or in logs.
* Credentials the user types go to the BFF through a dedicated `ApiClient` call. They are never stored in task values (those are persisted and exported), logged, or read back.
* No patient data or identifiers in logs, error messages, URLs, analytics or browser storage. A task whose values can hold patient identifiers sets `backup: false` in its registry entry so its unsaved values are not kept in `sessionStorage`.
* Only `shell/auth` imports `jose` or handles the token. The component never touches the token.
* A client-side check is never authorization. The BFF is the authority; the UI only decides what to show.

# Untrusted input and output

* Do not use `dangerouslySetInnerHTML` or other unsafe HTML rendering. A new use needs an explicit sanitisation reason.
* Validate any URL that comes from data before using it as an `href` or `src`, and allow only the schemes the screen needs. An external link carries `rel="noopener noreferrer"`.
* Validate untrusted file content (spreadsheet or CSV uploads) before using it: type, size and shape.
* An export that writes untrusted text into spreadsheet cells neutralises a leading `=`, `+`, `-` or `@`.
