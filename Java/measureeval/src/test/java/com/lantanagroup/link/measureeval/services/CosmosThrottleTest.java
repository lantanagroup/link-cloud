package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.configs.RetentionSettings;
import com.lantanagroup.link.measureeval.exceptions.DatabaseThrottledException;
import com.mongodb.MongoBulkWriteException;
import com.mongodb.MongoCommandException;
import com.mongodb.MongoException;
import com.mongodb.MongoExecutionTimeoutException;
import com.mongodb.MongoWriteException;
import com.mongodb.ServerAddress;
import com.mongodb.WriteError;
import com.mongodb.bulk.BulkWriteError;
import com.mongodb.bulk.BulkWriteResult;
import org.bson.BsonDocument;
import org.bson.BsonInt32;
import org.bson.BsonString;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.MethodSource;
import org.springframework.data.mongodb.UncategorizedMongoDbException;

import java.time.Duration;
import java.util.ArrayList;
import java.util.List;
import java.util.Set;
import java.util.concurrent.CancellationException;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.function.Supplier;
import java.util.stream.Stream;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

class CosmosThrottleTest {
    private static final ServerAddress SERVER = new ServerAddress();
    private static final String MESSAGE = "Error=16500, RetryAfterMs=%d, Details='Response status code does not indicate "
            + "success: TooManyRequests (429)'";

    private final List<Long> sleeps = new ArrayList<>();
    private final AtomicInteger calls = new AtomicInteger();

    @AfterEach
    void clearInterrupt() {
        Thread.interrupted();
    }

    private CosmosThrottle throttle(int maxAttempts, Duration maxBackoff) {
        return new CosmosThrottle(new RetentionSettings(500, 100, maxAttempts, maxBackoff), sleeps::add);
    }

    /** Fails with the exception the first {@code times} calls, then returns "done". */
    private Supplier<String> failing(int times, RuntimeException failure) {
        return () -> {
            if (calls.incrementAndGet() <= times) {
                throw failure;
            }
            return "done";
        };
    }

    private static MongoCommandException commandFailure(int code, String message) {
        return new MongoCommandException(new BsonDocument("ok", new BsonInt32(0))
                .append("code", new BsonInt32(code))
                .append("errmsg", new BsonString(message)), SERVER);
    }

    private static MongoException throttled(int retryAfterMs) {
        return commandFailure(16500, MESSAGE.formatted(retryAfterMs));
    }

    @Test
    void callThatIsNotThrottled_runsOnce() {
        assertEquals("done", throttle(10, Duration.ofSeconds(30)).run(failing(0, null)));
        assertEquals(1, calls.get());
        assertEquals(List.of(), sleeps);
    }

    @Test
    void throttledCall_isRetriedAfterAtLeastTheTimeTheDatabaseAskedFor() {
        assertEquals("done", throttle(10, Duration.ofSeconds(30)).run(failing(2, throttled(5000))));

        assertEquals(3, calls.get());
        assertEquals(List.of(5000L, 5000L), sleeps, "longer than the backoff at this point, so it wins");
    }

    @Test
    void throttledCall_withNoTimeToWait_backsOffLongerEachTime_upToTheMaximum() {
        throttle(10, Duration.ofMillis(1000)).run(failing(6, commandFailure(16500, "Request rate is large")));

        long[] full = {100, 200, 400, 800, 1000, 1000};
        assertEquals(full.length, sleeps.size());
        for (int i = 0; i < full.length; i++) {
            assertTrue(sleeps.get(i) >= full[i] / 2 && sleeps.get(i) <= full[i], "wait " + i + " was " + sleeps.get(i));
        }
    }

    @Test
    void waitTheDatabaseAsksFor_isCappedToo() {
        throttle(10, Duration.ofMillis(1000)).run(failing(1, throttled(60_000)));

        assertEquals(List.of(1000L), sleeps);
    }

    @Test
    void callStillThrottledOnTheLastTry_failsAsThrottled() {
        MongoException failure = throttled(1);

        DatabaseThrottledException thrown = assertThrows(DatabaseThrottledException.class,
                () -> throttle(3, Duration.ofSeconds(30)).run(failing(99, failure)));

        assertSame(failure, thrown.getCause());
        assertEquals(3, calls.get());
        assertEquals(2, sleeps.size());
    }

    private static Stream<RuntimeException> everyShapeOfThrottling() {
        WriteError writeError = new WriteError(16500, MESSAGE.formatted(1), new BsonDocument());
        return Stream.of(
                throttled(1),
                new MongoWriteException(writeError, SERVER, Set.of()),
                new MongoBulkWriteException(BulkWriteResult.unacknowledged(),
                        List.of(new BulkWriteError(16500, MESSAGE.formatted(1), new BsonDocument(), 0)),
                        null, SERVER, Set.of()),
                // What Server Side Retry reports when its own retries run out.
                new MongoExecutionTimeoutException(50, "Request timed out. Retries due to rate limiting: True."),
                new UncategorizedMongoDbException("translated by Spring", throttled(1)));
    }

    @ParameterizedTest
    @MethodSource("everyShapeOfThrottling")
    void throttling_isRecognizedHoweverItArrives(RuntimeException throttled) {
        assertEquals("done", throttle(10, Duration.ofSeconds(30)).run(failing(1, throttled)));
        assertEquals(2, calls.get());
    }

    @Test
    void otherFailure_isThrownAtOnce() {
        MongoException failure = commandFailure(11000, "duplicate key");

        assertSame(failure, assertThrows(MongoException.class,
                () -> throttle(10, Duration.ofSeconds(30)).run(failing(99, failure))));
        assertEquals(1, calls.get());
    }

    @Test
    void interruptedThread_doesNotWait() {
        Thread.currentThread().interrupt();

        assertThrows(CancellationException.class,
                () -> throttle(10, Duration.ofSeconds(30)).run(failing(99, throttled(1))));
        assertEquals(1, calls.get());
        assertEquals(List.of(), sleeps);
    }

    @Test
    void interruptWhileWaiting_stops_andKeepsTheInterrupt() {
        CosmosThrottle throttle = new CosmosThrottle(
                new RetentionSettings(500, 100, 10, Duration.ofSeconds(30)),
                millis -> {
                    throw new InterruptedException();
                });

        assertThrows(CancellationException.class, () -> throttle.run(failing(99, throttled(1))));
        assertTrue(Thread.currentThread().isInterrupted());
    }
}
