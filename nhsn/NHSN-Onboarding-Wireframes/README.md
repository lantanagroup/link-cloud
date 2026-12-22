# NHSN-Onboarding-Wireframes

Client-approved wireframes for the NHSN onboarding UI (Phase 2). This folder is the source of truth for screens, flow, copy and visual design (tokens, type, spacing, states). It supersedes the earlier `NHSN-Onboarding-POC` for the Phase 2 UI.

| | |
|---|---|
| File | `NHSN-Onboarding-Feedback-Blend-V2.html` |
| Added | 2026-12-21 |
| Fidelity | Pixel-accurate |

## Open it

It is one self-contained HTML file. Open it in a browser; no server or build is needed. It loads Public Sans from Google Fonts, and falls back to the system font offline.

## What is in it

- An onboarding dashboard and four groups: Facility Details and Connections, Mapping and Configuration, Test and Validate, Instructions and Technical Worksheets.
- Its own design tokens in `:root` blocks. A later block overrides some values, so take a token's value from the browser's computed style, not from the first declaration.
- An embedded instructions PDF and sample data (fictional facilities, `example-hospital.test` hosts).

## Notes

- The links to a `claude.ai/artifact/...` page inside the file point at an external copy of the prototype. Use this file instead.
- Do not edit the file by hand. When the design changes, replace it with the new approved version in one commit, together with any tokens or screens derived from it.
