# Patched Firely CQL SDK

MeasureEvalFirely uses its own build of the Firely CQL SDK, because release 2.20.0 cannot run the ACH Monthly measure.
`firely-cql-sdk-2.20.0.patch` fixes three defects, with tests in Firely's own suite:

- **`time from` does not compile.** The compiler has no entry for the ELM node `TimeFrom`, although the operator exists
  (`ICqlOperators.TimeComponent`).
- **Comparing two `CodeableConcept`s throws unless each has exactly one coding.** The measure removes duplicate
  dosages, whose timing often has only text, so `SDE Medication Request` failed for every patient. Such concepts are
  now compared element by element. Concepts with exactly one coding are compared by code, as before.
- **Copying a list from an element that is missing throws.** The measure copies `meta.extension`, `code.coding` and
  others into the resources it returns. One resource without a `meta` made the whole patient's evaluation fail.

`build-packages.ps1` downloads the source, applies the patch and packs it into `packages/`, which is git-ignored. It
needs git, the .NET 10 SDK and access to GitHub and nuget.org.

The version is `2.20.1-link.2`, not `2.20.0-link.2`, because NuGet orders `2.20.0-link.2` before `2.20.0`: if one
package were missing from the feed, the unpatched 2.20.0 would be used in its place without an error.

The first two defects were still on Firely's `develop` branch in December 2026; the third was not checked there. Stop
using this build once a release fixes all of them.
