# Running two measure evaluation services side by side

This branch compares MeasureEval (Java) with a .NET service built on the Firely CQL SDK. Both run at the same time
and each evaluates its own facilities, so a facility's data is never evaluated twice.

## How the work is split

`ResourcesNormalized` has two partitions, and each service reads one:

| Partition | Service | Consumer group |
|---|---|---|
| 0 | MeasureEval | `measureeval-events-ResourcesNormalized-0` |
| 1 | MeasureEvalFirely | `measureeval-firely` |

The message key is the facility id alone, so all of a facility's messages land on one partition. The patient id is in
the value (`PatientId`). Normalization produces with the `Murmur2Random` partitioner, which is the Java client's, so a
facility's partition can be worked out from its id: `(murmur2(facilityId) & 0x7fffffff) % 2`.

MeasureEval reads every partition unless `link.resources-normalized.partition` is set.
`docker-compose.measureeval-side-by-side.yml` sets it to 0. **A facility on a partition that nobody reads is never
evaluated**, and nothing reports that, so set it only when the other service is running.

## MeasureEvalFirely

It follows MeasureEval's workflow for a facility's initial and supplemental messages, writes the same `.mr` file and
sends the same events. The differences:

- **Measures are compiled at startup**, from the ELM in its SQL Server database (`link-measureeval-firely`), before it
  starts to consume. It does not start without an imported measure, and reads a changed one only after a restart.
- **A failed message is tried again in place**, `MeasureEvalFirely:MaxAttempts` times with `RetryDelay` between them,
  and then goes to `ResourcesNormalized-Error`. The partition waits meanwhile. If the error topic cannot be reached,
  the service stops without committing the message.
- **Patients' resources are not stored in the database**, only the state between the two phases.
- **There is no report regeneration.** `EvaluationRequested` is handled by MeasureEval alone.

It is not part of `link-cloud.sln`, because restoring it needs a patched build of the Firely SDK that is not on
nuget.org (`DotNet/MeasureEvalFirely/FirelySdk/README.md`). Use `DotNet/MeasureEvalFirely/MeasureEvalFirely.slnx`.

## Starting both services

1. Build the Firely packages: `DotNet/MeasureEvalFirely/FirelySdk/build-packages.ps1`.
2. Import the measure from MeasureEval's MongoDB with `dotnet run --project DotNet/MeasureEvalFirely.MeasureImport`. It
   takes the SQL Server connection from `ConnectionStrings__DatabaseConnection` or `--sql`, and translates the CQL with
   the translator version MeasureEval uses. `--verify` checks that both databases hold the same measure.
3. On a stack that existed before, prepare the topic: see [below](#setting-up-an-existing-local-stack).
4. Start with the override:

```bash
docker compose -f docker-compose.yml -f docker-compose.measureeval-side-by-side.yml up -d --build
```

## Measuring evaluations

Both services can log one record per evaluation, off by default. It is switched on for both with environment variables
before `docker compose up`:

| Variable | Meaning |
|---|---|
| `EVALUATION_MEASUREMENT` | `true` switches it on |
| `EVALUATION_MEASUREMENT_RUN` | A name for the run, written to every record |
| `EVALUATION_MEASUREMENT_WARMUP` | How many evaluations after the start are marked as warm-up |

A record is a log line with `EVALUATION_MEASUREMENT` followed by JSON. The fields are the same in both services
(`DotNet/ServiceTests/Resources/Contracts/evaluation-measurement.json`). **It contains the patient id**, so switch it
on for test data only.

- `durationMicros` and `allocatedBytes` cover preparing the parsed resources for the engine, running the CQL and
  building the `MeasureReport`. Kafka, the caches, the databases, blob storage and compiling the measure are outside.
- `allocatedBytes` counts what the evaluating thread allocated. Neither engine uses other threads; a test in each
  service checks that.
- `parseMicros` is the time to parse the resources from JSON, which is not part of the duration. With several report
  types in one message it is repeated on each record.
- A message that is tried again writes a record for each evaluation that finished.

## Comparing the two services

`Scripts/docker-compose.measureeval-benchmark.py` lets both services evaluate the same patients under equal conditions
(`docker-compose.measureeval-benchmark.yml`: 4 cores and 4 GB each, a heap limit of 75% of that, no debug logging).
It needs two facilities with the same configuration, one per partition, and a file with patient ids. For each round it
recreates both services, sends warm-up patients, requests both reports at once and saves the records, the `.mr` files
and the memory use. The services swap cores after every round.

`Scripts/measureeval-benchmark-compare.py <output folder>` checks that the run is valid and prints the comparison. A
run is valid when every patient was evaluated once per phase in both services and is in the initial population, both
services had the same input and stored the same resources, they worked at the same time, and no message was retried.

- **Facilities that a Link.UI run used do not work.** Link.UI marks them as aborted when it cleans up, and Report then
  skips their report requests with only an information message.
- **Do not change the cores of the SQL Server container while it runs.** It aborted and restarted two minutes after
  that. The script limits only Validation and the FHIR server.
- MeasureEvalFirely serves `/api/measureeval-firely/heap` while the measurement is on. It forces a full collection.

## Things that are easy to get wrong

- **The pinned listener has its own consumer group.** Kafka refuses offset commits from a consumer with a fixed
  partition while its group has subscribed members, and MeasureEval's other listeners are subscribed members of
  `measureeval-events`.
- **The -Retry listener is not pinned.** It reads every partition. This is why the partition is set in
  `PinnedPartitionContainerFactory` and not with `@TopicPartition` on the listener, which Spring copies to the
  -Retry listener. MeasureEvalFirely must not produce to `ResourcesNormalized-Retry`: MeasureEval would evaluate
  the message.
- **Messages in the old schema have no patient id in the value.** MeasureEval sends them to
  `ResourcesNormalized-Error`.

## Setting up an existing local stack

`create-topics-rest.sh` does not change a topic that exists. With MeasureEval and Normalization stopped, run
`Scripts/docker-compose.resources-normalized-partitions.ps1`. It adds the second partition and puts both new consumer
groups at the end of the topic, so that they do not read old messages.

## Going back to one service

Remove the override. MeasureEval then reads as `measureeval-events` again, which still stands where it was before the
split, so it would evaluate everything produced since. Move that group to the end of the topic first:

```bash
kafka-consumer-groups.sh --bootstrap-server localhost:9092 --command-config /etc/kafka-client.properties \
  --group measureeval-events --topic ResourcesNormalized --reset-offsets --to-latest --execute
```

The command works only while MeasureEval is stopped.
