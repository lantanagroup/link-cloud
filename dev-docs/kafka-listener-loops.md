# Kafka listener loops

Every .NET Kafka listener is a `BackgroundService` whose `ExecuteAsync` runs one consume loop. If that loop
returns while the service keeps running, nothing consumes the topic any more, nothing says so, and the pod
stays Ready. This page sets out the rule every loop follows so that this can't happen, and the shared
types that implement it:

- `KafkaListenerService<TKey, TValue>` (`DotNet/Shared/Application/Listeners/KafkaListenerService.cs`), the
  base class every single-topic listener derives from. It owns the consume loop. `BaseListener` derives from
  it too, and keeps its own per-message template inside it. The shared `RetryListener`, which subscribes to
  several topics, is the one listener that keeps a loop of its own.
- `MissingTopicWaiter` (`DotNet/Shared/Application/Listeners/MissingTopicWaiter.cs`), which the loop uses
  when the topic does not exist.

## The rule

A listener loop ends only when the host asks it to. Every other way out is one of two things:

| Situation | What the loop does | Why |
|-----------|--------------------|-----|
| The topic does not exist (`ErrorCode.UnknownTopicOrPart`) | Logs one Error naming the topic, waits, and consumes again on the same consumer | Restarting the service would not create the topic. It would also take down the service's API and every other listener with it, and keep doing so until someone creates the topic. |
| A failure the loop can't recover from | Logs at Critical and lets the exception leave `ExecuteAsync` | .NET's default `BackgroundServiceExceptionBehavior.StopHost` then stops the service, and Kubernetes restarts the pod. A stopped service is visible; a quiet loop is not. |

Everything else (a message that can't be deserialized, a handler failure, a failed commit) stays inside the
loop, as before, and the loop moves on. The listener sends the message to its `-Retry` or `-Error` topic; a
failed commit is logged. A consume error that arrives before the loop's first message is handled the same
way. It is not a reason to stop.

An exception that escapes a listener's own handling of a message is different, for example its retry,
dead-letter or audit producer failing. The record was received but neither committed nor routed anywhere. If
the loop moved on, the next commit on that partition would pass it and the record would be lost. So unless
the listener's `HandleLoopErrorAsync` deals with it, the loop stops the service, and after the restart the
record is read again. Only a Kafka client error, which leaves no record behind, is logged and consumed past.
The Census and Report listeners and `BaseListener` keep the handling they had before the shared loop: they
log such an error and consume again.

## Waiting for the retry or dead-letter publish

A listener must not commit a record until its copy is on `-Retry` or `-Error`. The shared handlers offer two
ways to publish that copy:

| Methods | When the delivery fails |
|---------|-------------------------|
| `HandleException`, `HandleConsumeException` | The listener is not told, so it commits and the record is lost. |
| `HandleExceptionAsync`, `HandleConsumeExceptionAsync` | They wait for the broker's acknowledgement and throw. They also stop waiting when the service shuts down. |

Use the async methods in new listeners. Do not commit when one throws: seek back to the record and wait before
consuming again, as `RetentionCheckRequestedListener` does, or let the exception stop the service. Only
`RetentionCheckRequestedListener` uses them so far. Both kinds publish the same message and headers.

## Using the base class 

The base class owns the loop. A listener supplies these:

| Member | What the listener puts there |
|--------|------------------------------|
| `CreateConsumer()` | Build a new consumer (config, deserializers). The base class subscribes it to the topic and closes and disposes it when the loop ends. |
| `ConsumeOnceAsync(consumer, token)` | One consume call and the handling of that message: its per-message catch blocks, its commit, and its routing to `-Retry` or `-Error`. |
| `StartConsuming(consumer)` (optional) | How the consumer gets its partitions. The default subscribes to the topic. MeasureEvalFirely assigns one fixed partition; see [measureeval-side-by-side.md](measureeval-side-by-side.md). |
| `HandleLoopErrorAsync(consumer, exception, token)` (optional) | What to do with an exception that escaped `ConsumeOnceAsync`, such as dead-lettering a record that couldn't be deserialized and committing past it. The default logs a Kafka client error at Error and consumes again, and stops the service on anything else. |

```csharp
public class MyListener : KafkaListenerService<string, MyValue>
{
    public MyListener(ILogger<MyListener> logger /* , ... */)
        : base(logger, nameof(KafkaTopic.MyTopic))
    {
    }

    protected override IConsumer<string, MyValue> CreateConsumer()
    {
        return _consumerFactory.CreateConsumer(new ConsumerConfig
        {
            GroupId = ...,
            EnableAutoCommit = false
        });
    }

    protected override Task ConsumeOnceAsync(IConsumer<string, MyValue> consumer, CancellationToken token)
    {
        return consumer.ConsumeWithInstrumentation(async (result, consumeToken) =>
        {
            // handle one message, route failures, commit
        }, token);
    }

    protected override Task HandleLoopErrorAsync(IConsumer<string, MyValue> consumer,
                                                 Exception exception,
                                                 CancellationToken token)
    {
        // for example, dead-letter a ConsumeException's record, then
        // consumer.SafeCommitPastUnreadable(consumeException, _logger)
    }
}
```

What the loop does with each exception that leaves `ConsumeOnceAsync`:

| Exception | Loop |
|-----------|------|
| `OperationCanceledException` while the host is stopping | Ends. Logged at Information. |
| Any other exception while the host is stopping, a missing topic included | Ends. Logged at Warning: it is most likely work cut off by shutdown, such as a disposed scope. |
| `ConsumeException` with `UnknownTopicOrPart` | Logs one Error naming the topic (Debug after that), waits `MissingTopicRetryDelay`, consumes again on the same consumer. The client reports a missing topic once per consumer, so after the first wait the consumer simply waits in `Consume` until the topic appears. |
| `KafkaException` with `Error.IsFatal`, or `ObjectDisposedException` | Ends. The consumer can't be used again, so retrying in place would only spin. |
| Anything else | Passed to `HandleLoopErrorAsync`. The default logs a `KafkaException` at Error and consumes again. It throws anything else, a failed produce (`ProduceException`) included, which ends the loop. |

When the loop ends for any reason other than the host stopping, including an exception thrown from
`HandleLoopErrorAsync`, the base class logs at Critical and throws from `ExecuteAsync`, which it seals. The
host then logs its own line about the failed `BackgroundService` and stops, and Kubernetes restarts the pod.
A failure to close the consumer is logged at Warning and doesn't hide why the loop ended.

`MissingTopicRetryDelay` is an `init` property, so a test can set it to `TimeSpan.Zero`. The default is
`MissingTopicWaiter.DefaultRetryDelay`, 30 seconds.

To run a listener in a test, call `StartAsync` and await `ExecuteTask`; no reflection is needed.

## Committing past a record that can't be read

Kafka treats a committed offset as the next record to read. After a listener sends an unreadable record to
its `-Error` topic, it has to commit that record's offset **plus one**. Committing the record's own offset
makes every restart and rebalance read it again and send another copy to `-Error`, until a good record
arrives on the partition.

Use `consumer.SafeCommitPastUnreadable(consumeException, logger)` (`KafkaConsumerCommitExtensions`) for this
rather than building the offset in the listener. It looks at the error code, because a `ConsumeException`
does not always mean a bad record:

| Error | What the attached offset is | What is committed |
|-------|-----------------------------|-------------------|
| `Local_KeyDeserialization`, `Local_ValueDeserialization` | The unreadable record | Offset + 1 |
| Anything else, such as a lost topic permission or a message too large to fetch | Usually the next record to read, which may be good | The offset unchanged |

Checking that the exception has a record or a message does not tell the two apart: Confluent.Kafka attaches
both to broker and fetch errors too.

QueryDispatch's `PatientEventListener` calls `SafeCommit()` with no offset instead. That also moves past the
record, because the client stores offset + 1 before it deserializes.

## How a waiting loop picks up a new topic

Measured on 12-02-2026 against a local Kafka 3.4 broker with topic auto-creation off, using Confluent.Kafka
2.14.2:

- **A consumer whose only topic is missing starts consuming about 6 seconds after the topic is created.**
  That holds whether the topic appeared after 30 seconds or after 4 minutes. Calling `Subscribe` again
  changed nothing. Disposing the consumer and creating a new one each time was slower (about 19 seconds),
  because it only looks again once per wait.
- **A consumer that also holds a topic that exists waits for the metadata refresh.** librdkafka only
  rechecks the missing topic every `topic.metadata.refresh.interval.ms`, 5 minutes by default (272 seconds
  in the test). Setting `TopicMetadataRefreshIntervalMs = 30000` brought that down to 33 seconds. The shared
  `RetryListener` subscribes to several topics, so this applies to it. The listener loops covered here each
  subscribe to one topic.
- **The missing-topic error is raised once per consumer**, not on every `Consume` call. "Log once at Error"
  matches what the client does; the wait guards against the error recurring.
- **The consumer does not take part in its group while it waits.** Keep the delay well under
  `max.poll.interval.ms` (5 minutes by default), or the broker drops the consumer from the group.

## Messages produced before the listener picks the topic up

Most listeners set no `AutoOffsetReset`, so a consumer group that has no committed offset on a topic starts
at the latest offset. A newly created topic has no committed offset, so anything produced between the
topic's creation and the listener's pickup is never consumed. For a single-topic loop that window is the 3
to 6 seconds above, but only once the listener is consuming again. A consumer takes up a new topic's
partitions on its next `Consume`, so a topic created while the listener is waiting out its retry delay is
picked up when that wait ends: anything produced in the meantime, up to 30 seconds, is skipped.

Create a new topic before deploying the service that consumes it, and before anything produces to it.
Topics come from `topics.txt`.

## Liveness: catching a stuck listener

A loop that ends stops its service, so Kubernetes restarts the container without a probe. What the rule
above cannot catch is a loop that is still running but never comes back from one message: a handler waiting
on a call with no timeout, or a producer flush that never finishes. The base class reports what each loop is
doing, and a health check turns that into a liveness signal.

**What the loop reports.** `KafkaListenerService` hands its listener a wrapped consumer
(`StatusTrackingConsumer`), so every `Consume` call updates the listener's `KafkaListenerStatus`:

| State | When | Liveness |
|-------|------|----------|
| `Starting` | Before the loop first asks for a message | Healthy |
| `Waiting` | Inside `Consume`, waiting for a message | Healthy, however long it waits |
| `WaitingForTopic` | The topic does not exist and the loop is waiting to consume again | Healthy: a restart would not create the topic |
| `Busy` | From the moment `Consume` returns a message until the loop asks for the next one, and while `HandleLoopErrorAsync` runs | Healthy until `KafkaListenerHealth:MaxBusyTime`, then Unhealthy |
| `Stopped` | The loop ended because the service is stopping | Healthy |
| `Failed` | The loop ended on a failure it could not recover from | Unhealthy |

An idle loop blocks inside `Consume` until a message arrives, so there is no "last polled" time to check.
That is why only the busy time has a limit.

**The check.** `KafkaListenersHealthCheck` finds the running listeners among the service's hosted services
(every `KafkaListenerService` implements `IKafkaListenerStatusSource`), so a listener needs no extra
registration. It names each listener that has failed or has been busy past the limit, and its `data` lists
every listener's state. `MaxBusyTime` defaults to 10 minutes, twice Kafka's default `max.poll.interval.ms`:
a handler busy longer than that has already been dropped from its consumer group. Set it per service
under `KafkaListenerHealth:MaxBusyTime`, an ISO 8601 duration (for example `"PT15M"`), for a service whose
messages legitimately take longer. Keep it above the `MaxPollIntervalMs` of every listener in the service, or the
probe restarts a listener that Kafka still considers healthy. Report sets `PT30M`, because
`RetentionCheckRequestedListener` raises its poll interval to 15 minutes.

**Two endpoints.** A service registers the check with `AddKafkaListenersHealthCheck(configuration)` on its
`AddHealthChecks()` chain and maps `MapLivenessHealthChecks(...)` next to its `/health`:

- `/health` runs every check: SQL Server, Kafka and the listeners. The Admin UI reads it, and it suits a
  readiness probe.
- `/health/live` runs only checks tagged `live` (`HealthCheckTags.Liveness`), which today is the listener
  check alone. Point a Kubernetes liveness probe here, never at `/health`: a liveness probe on `/health`
  would restart every pod whenever the database or broker is unreachable, and a restart fixes neither.

Only a check that a restart can fix belongs under the `live` tag.

The shared `RetryListener` is not on the base class, so it reports no status and the check does not cover it.
