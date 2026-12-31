package com.lantanagroup.link.validation.hapi;

import java.util.Collections;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.regex.Pattern;
import java.util.regex.PatternSyntaxException;

/**
 * The faster ways of doing two things HAPI's validator does for every value or entry. {@link HapiSpeedups} makes HAPI
 * call these methods; each one either gives HAPI's own answer or says that HAPI's own code has to run. They are used
 * only on threads that opt in, so the legacy engine is unaffected.
 *
 * <p>Public because HAPI's classes call it.
 */
public final class HapiFastPath {

    /** Patterns come from FHIR types and loaded profiles, a few dozen in practice; the cap is a safety net. */
    private static final int MAX_CACHED_PATTERNS = 1_000;
    private static final Map<String, Pattern> PATTERNS = new ConcurrentHashMap<>();

    private static final ThreadLocal<Boolean> ENABLED = new ThreadLocal<>();

    private static volatile Map<Object, Object> oidRegistry;

    private HapiFastPath() {
    }

    /** Opts the calling thread in. Does nothing where {@link HapiSpeedups} left HAPI as it is. */
    public static void enableOnThisThread() {
        ENABLED.set(Boolean.TRUE);
    }

    private static boolean enabled() {
        return Boolean.TRUE.equals(ENABLED.get());
    }

    /**
     * {@code RegexTimeout.matches} on the calling thread, where HAPI starts a new thread for each call. Keeps the time
     * limit, which guards against regular expressions that backtrack without end.
     *
     * @return whether the text matches, or null when HAPI's own code has to decide: the thread did not opt in, the
     *         regex does not compile, or matching needs more stack than the thread has left
     */
    public static Boolean matches(CharSequence text, String regex, long timeoutMillis) throws TimeoutException {
        if (!enabled() || text == null || regex == null) {
            return null;
        }
        try {
            Pattern pattern = PATTERNS.get(regex);
            if (pattern == null) {
                pattern = Pattern.compile(regex);
                if (PATTERNS.size() < MAX_CACHED_PATTERNS) {
                    PATTERNS.put(regex, pattern);
                }
            }
            long deadline = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(timeoutMillis);
            return pattern.matcher(new DeadlineCharSequence(text, deadline)).matches();
        } catch (DeadlineExceededException e) {
            throw new TimeoutException("Regex evaluation timed out after " + timeoutMillis + " ms");
        } catch (PatternSyntaxException | StackOverflowError e) {
            return null;
        }
    }

    /** The registry an earlier {@code OIDUtilities} parsed from HAPI's file, or null when HAPI has to parse it. */
    public static Map<Object, Object> oidRegistry() {
        return enabled() ? oidRegistry : null;
    }

    /** Keeps a registry HAPI has just parsed, for the instances that follow. HAPI only reads it after this. */
    public static void rememberOidRegistry(Map<Object, Object> parsed) {
        if (enabled() && !parsed.isEmpty()) {
            oidRegistry = Collections.unmodifiableMap(parsed);
        }
    }

    private static final class DeadlineExceededException extends RuntimeException {
        DeadlineExceededException() {
            super(null, null, false, false);
        }
    }

    /** Gives up once the deadline passes or the thread is interrupted, looking every CHECK_INTERVAL characters read. */
    private static final class DeadlineCharSequence implements CharSequence {
        private static final int CHECK_INTERVAL = 1_024;

        private final CharSequence inner;
        private final long deadline;
        private int reads;

        DeadlineCharSequence(CharSequence inner, long deadline) {
            this.inner = inner;
            this.deadline = deadline;
        }

        @Override
        public char charAt(int index) {
            if (++reads >= CHECK_INTERVAL) {
                reads = 0;
                if (Thread.interrupted()) {
                    throw new RuntimeException(new InterruptedException());
                }
                if (System.nanoTime() - deadline > 0) {
                    throw new DeadlineExceededException();
                }
            }
            return inner.charAt(index);
        }

        @Override
        public int length() {
            return inner.length();
        }

        @Override
        public CharSequence subSequence(int start, int end) {
            return new DeadlineCharSequence(inner.subSequence(start, end), deadline);
        }

        @Override
        public String toString() {
            return inner.toString();
        }
    }
}
