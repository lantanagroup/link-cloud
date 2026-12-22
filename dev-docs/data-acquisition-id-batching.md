# Data Acquisition: id batching and search failures

This page explains how Data Acquisition puts lists of ids into FHIR search requests, and how it handles a search that the EHR rejects. Read it before you change `FhirSearchLimits`, `FhirApiService.ExecuteSearch`, or the 404 handling in `PatientDataService.RecordFhirOutcomeAsync`.

## Where long id lists come from

Two kinds of query send a list of ids in one search parameter:

- A reference query fetches the resources that other resources point to, for example the Medication of a MedicationRequest. It sends `_id=a,b,c`.
- A parameter query with a `ResourceIds` parameter sends a list such as `encounter=Encounter/a,Encounter/b`.

FHIR treats a comma-separated value as OR, so a list split into several requests gives the same resources as one request.

## The two limits

If a list breaks either limit, `ExecuteSearch` splits it:

| Limit | Applies to | Where it comes from |
| --- | --- | --- |
| Count | All searches | The query's `Paged` for a reference query. `FhirSearchLimits.MaxIdsPerParameter` (100) for a parameter query. |
| Length | GET searches only | `FhirSearch:MaxQueryStringLength`, default 1900 |

The length is the query string after URL encoding, the way the FHIR client sends it. The client encodes each value, so a comma between ids costs three characters (`%2C`). The `_count` parameter that `ExecuteSearch` adds is counted too.

A POST search (`SearchPost`) sends its parameters in the request body, so only the count limit applies.

## Why there is a length limit

Many web servers in front of an EHR reject a query string longer than 2,048 characters. Epic ids are 45 characters, so at most 42 of them fit in one GET request. When the request is too long, the server can answer 404 with an HTML page, not a FHIR response. The default of 1900 leaves a safety margin below that limit.

`FhirSearchLimits.ChunkByEncodedLength` fills each batch until the next id breaks a limit. An id that is longer than the limit by itself goes in a batch of its own, because it cannot be split.

For a parameter query, `SplitOversizedIdParameters` first applies the count limit. If a batch is still too long, it splits the longest comma-separated parameter of that batch. It repeats this until every batch fits or nothing is left to split.

When the length limit makes a GET search use more requests than the count limit alone, `FhirApiService` adds a note to the acquisition log and logs a warning. Both say to use `SearchPost` for the query. FHIR R4 and US Core require a server that supports search to accept POST searches, but EHR support varies by vendor and version. The split keeps a GET search working when POST is not an option. It is a safety net, not the normal path.

Some parameters are never split, because the parts would not find the same resources as the whole. They are sent as they are, even when the query is too long:

- A parameter that starts with `_`, except `_id`. For example, the values of `_sort` and `_elements` are not alternatives.
- A parameter with a `:not` modifier. Each part would return the resources that the other parts exclude.
- A value with a backslash. FHIR uses `\,` for a comma that is part of the value.

## 404 and 410 on a search

A search that matches nothing answers 200 with an empty bundle. So a 404 or 410 on a search means that the request failed, not that the resources do not exist.

- `FhirApiService.ExecutePagingSearch` marks the `OpOutcomeException` it throws with `IsSearch`. This includes a failure on a next page.
- `PatientDataService.RecordFhirOutcomeAsync` completes the log on 404 or 410 only for a read. A search with 404 or 410 ends the log at once as `MaxRetriesReached`, with a note that names the status and the resource types. It is not retried, because the same request gets the same answer.

`MaxRetriesReached` is a terminal status, like `Completed`. The checks that decide whether a patient's acquisition is finished use the terminal set, so the patient goes on with the data that was acquired. The difference is that the failure is visible on the log.

The FHIR R4 specification is the source for this rule. In section 3.1.0.9 of `http.html`, a search that succeeds returns 200 with "zero or more resources", and a search that fails "SHALL be a status code 4xx or 5xx". The only meaning it gives a 404 on a search is "resource type not supported, or not a FHIR end-point". The `search.html` page adds: "An empty search result is not a failure."

## Data acquired before a failure

A search can send several requests, and a later one can fail after earlier ones succeeded. `FhirApiService` adds the ids of each page to `log.ResourceAcquiredIds`, one resource type at a time, after the resources of that type are in the resource cache. If the log ends for good (any terminal status), `PatientDataService.HandOverPartialResultsAsync` hands over what it acquired, in this order:

1. It saves the references that the log discovered, so that reference logs fetch them. This comes before the status, because a new reference log must exist before the patient's acquisition can count as finished.
2. It waits until the cached resources are in durable storage. See [resource-cache.md](resource-cache.md).
3. It returns the ids, which are saved with the final status. `TryCompleteTailAsync` builds the cache keys for Normalization from these ids.

If step 1 or step 2 fails, the log still gets its final status, and a note says what was lost. If step 2 fails, the ids are not saved, because a cache key must not be announced before its data is durable.

A log that will be retried hands over nothing. The retry acquires everything again. A Location reference log can run before the other logs finish, so an early hand-over could let it complete before the retry discovers more ids for it.

One limit remains. A log that is not a reference log hands over only what its last attempt acquired, not what earlier attempts acquired. A reference log does not have this limit, because its resources are also in the `ReferenceResources` table.

## Notes on a failed execution

`ExecuteLogRequest` gives each execution an empty `log.Notes` list. The FHIR calls and the reference preparation add notes to it, for example "HTTP NotFound returned for Search operation". The success handler and all three failure handlers save these notes, followed by the note that records the outcome. So the HTTP status of a failed search is on the log in the database, and not only in the application logs.
