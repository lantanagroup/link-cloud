package com.lantanagroup.link.validation.utils;

import java.time.Clock;
import java.time.OffsetDateTime;
import java.time.ZoneOffset;
import java.time.temporal.ChronoUnit;

/**
 * The time to stamp on a row, in UTC. It is cut to microseconds, the most the database keeps, so a time returned from a
 * save is exactly the one a later read shows.
 */
public final class DateTimeUtils {

    private static final Clock UTC_CLOCK = Clock.systemUTC();

    private DateTimeUtils() {
    }

    public static OffsetDateTime now() {
        return now(UTC_CLOCK);
    }

    /** The same stamp read from the given clock, so a test can fix the time. */
    public static OffsetDateTime now(Clock clock) {
        return OffsetDateTime.now(clock).withOffsetSameInstant(ZoneOffset.UTC).truncatedTo(ChronoUnit.MICROS);
    }
}
