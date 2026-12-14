package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.configs.RetentionSettings;
import com.lantanagroup.link.measureeval.exceptions.DatabaseThrottledException;
import com.mongodb.MongoBulkWriteException;
import com.mongodb.MongoException;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.stereotype.Component;

import java.util.Set;
import java.util.concurrent.CancellationException;
import java.util.concurrent.ThreadLocalRandom;
import java.util.function.Supplier;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Runs a database call, and runs it again after a wait while Cosmos DB for MongoDB throttles it. The call must be
 * safe to repeat: a throttled write can have been partly applied.
 */
@Component
public class CosmosThrottle {
    private static final Logger logger = LoggerFactory.getLogger(CosmosThrottle.class);

    /**
     * 16500 is Cosmos DB's "request rate is large". With the account's Server Side Retry feature on, Cosmos DB
     * retries those itself and reports 50 (ExceededTimeLimit) when its 60 seconds run out.
     */
    private static final Set<Integer> THROTTLED_CODES = Set.of(16500, 50);

    // Microsoft does not document this part of the message, so a message without it falls back to the backoff.
    private static final Pattern RETRY_AFTER = Pattern.compile("RetryAfterMs=(\\d{1,9})");

    private static final long FIRST_BACKOFF_MS = 100;

    @FunctionalInterface
    interface Sleeper {
        void sleep(long millis) throws InterruptedException;
    }

    private final int maxAttempts;
    private final long maxBackoffMs;
    private final Sleeper sleeper;

    @Autowired
    public CosmosThrottle(RetentionSettings settings) {
        this(settings, Thread::sleep);
    }

    CosmosThrottle(RetentionSettings settings, Sleeper sleeper) {
        this.maxAttempts = settings.throttleMaxAttempts();
        this.maxBackoffMs = settings.throttleMaxBackoff().toMillis();
        this.sleeper = sleeper;
    }

    /**
     * @throws DatabaseThrottledException when the call is still throttled on the last try
     * @throws CancellationException      when the thread is interrupted instead of waiting, as on shutdown
     */
    public <T> T run(Supplier<T> call) {
        for (int attempt = 1; ; attempt++) {
            try {
                return call.get();
            } catch (RuntimeException e) {
                MongoException throttled = findThrottled(e);
                if (throttled == null) {
                    throw e;
                }
                if (attempt >= maxAttempts) {
                    throw new DatabaseThrottledException(attempt, e);
                }
                long delay = Math.min(maxBackoffMs, Math.max(retryAfterMs(throttled), backoffMs(attempt)));
                logger.debug("Database call throttled; retrying after {} ms (attempt {} of {})",
                        delay, attempt, maxAttempts);
                pause(delay);
            }
        }
    }

    private void pause(long millis) {
        if (Thread.currentThread().isInterrupted()) {
            throw new CancellationException("Interrupted while the database was throttling");
        }
        try {
            sleeper.sleep(millis);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            throw new CancellationException("Interrupted while the database was throttling");
        }
    }

    /** Doubles from 100 ms up to the maximum, then takes a random half off so that instances do not retry in step. */
    private long backoffMs(int attempt) {
        long full = Math.min(maxBackoffMs, FIRST_BACKOFF_MS << Math.min(attempt - 1, 20));
        return full / 2 + ThreadLocalRandom.current().nextLong(full / 2 + 1);
    }

    private static MongoException findThrottled(Throwable failure) {
        for (Throwable cause = failure; cause != null; cause = cause.getCause()) {
            if (cause instanceof MongoException mongo && isThrottled(mongo)) {
                return mongo;
            }
        }
        return null;
    }

    private static boolean isThrottled(MongoException failure) {
        // A bulk write has a code per write and none of its own.
        return THROTTLED_CODES.contains(failure.getCode())
                || failure instanceof MongoBulkWriteException bulk
                && bulk.getWriteErrors().stream().anyMatch(error -> THROTTLED_CODES.contains(error.getCode()));
    }

    private static long retryAfterMs(MongoException throttled) {
        Matcher matcher = RETRY_AFTER.matcher(String.valueOf(throttled.getMessage()));
        return matcher.find() ? Long.parseLong(matcher.group(1)) : 0;
    }
}
