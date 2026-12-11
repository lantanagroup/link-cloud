# MeasureEval: empty entries in repeating elements

MeasureEval removes empty entries from a patient's repeating primitive elements before it evaluates a
measure. Without that, a patient whose data has, for example, a blank given name or a blank address
line fails evaluation on every attempt with a `NullPointerException`, and gets no MeasureReport.

## What fails

- The NHSN measures' CQL rebuilds each supplemental data element resource and copies lists straight
  across, for example `given: n.given` and `line: a.line`. The minimal Patient element runs for every
  patient.
- The CQL engine (5.8.0) turns a primitive with no value, no id and no extension into `null`. HAPI
  treats an empty or whitespace-only string as no value. So `["Jane", " "]`, `["Jane", ""]` and
  `["Jane", null]` all become a list with a `null` item.
- cqf-fhir (4.17.0) converts each supplemental data value back to FHIR. `CqlFhirParametersConverter`
  does `toFhirValue(item!!, ...)` for each list item, which throws on the `null`. The stack names
  `StratumValueWrapper` because cqf-fhir wraps supplemental data values in it, not because the measure
  has stratifiers.

Link 0.8.1 (cqf-fhir 4.5.1) did not convert these values back, so it was not affected.

## What MeasureEval does

`MeasureEvaluator.buildRepository` runs `EmptyListEntryRemover` over each resource in the evaluation
data. The remover walks every element, including backbone elements, choice elements, extensions and
contained resources. It does not go into the extensions of a primitive element, such as an extension
on `birthDate`: the NHSN CQL copies no lists from there. In each element that can repeat, it removes
the primitive entries whose `isEmpty()` is true: no value (or only whitespace), no id and no
extension. These entries carry no information.

- An entry with an id or an extension is kept, as is a blank single-valued element such as a blank
  `family`. The engine does not turn those into a `null` list item.
- The resources are changed in place. The patient bundle is only used for evaluation, and the same
  bundle may be evaluated for several measures, which is safe because a second pass finds nothing.
- The MeasureReport's supplemental data resources come from the cleaned data, so they no longer carry
  the empty entries.

## Removing the workaround

The workaround can go once cqf-fhir skips `null` list items when it converts supplemental data values.
To check a new cqf-fhir version, disable the call in `buildRepository` and run
`MeasureEvaluatorNhsnBundleTests`: its empty-entry cases throw the `NullPointerException` until the
upstream fix is in.
