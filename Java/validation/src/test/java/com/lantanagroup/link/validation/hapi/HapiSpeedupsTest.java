package com.lantanagroup.link.validation.hapi;

import net.bytebuddy.ByteBuddy;
import net.bytebuddy.description.modifier.Ownership;
import net.bytebuddy.description.modifier.Visibility;
import net.bytebuddy.implementation.FixedValue;
import org.hl7.fhir.utilities.regex.RegexTimeout;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.Timeout;
import org.junit.jupiter.api.io.TempDir;

import java.io.File;
import java.lang.reflect.Field;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.net.URL;
import java.net.URLClassLoader;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.Callable;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeoutException;

import static net.bytebuddy.matcher.ElementMatchers.named;
import static net.bytebuddy.matcher.ElementMatchers.takesArguments;
import static org.junit.jupiter.api.Assertions.*;
import static org.junit.jupiter.api.Assumptions.assumeTrue;

/**
 * What {@link HapiSpeedups} does when HAPI is the version it was tested against, a changed one, or gone. Each case
 * loads HAPI afresh in a class loader of its own, as a class can only be changed before it is first used.
 */
class HapiSpeedupsTest {

    private static final String REGEX_TIMEOUT = "org.hl7.fhir.utilities.regex.RegexTimeout";
    private static final String OID_UTILITIES = "org.hl7.fhir.utilities.OIDUtilities";
    /** Backtracks exponentially; the back-reference keeps the JDK from optimising that away. */
    private static final String RUNAWAY_REGEX = "(a|aa)+\\1b";
    private static final String BASE64_REGEX = "(\\s*([0-9a-zA-Z\\+/=]){4}\\s*)+";

    /** The service's classes and libraries, loaded separately from the test's own. */
    private static final class Service implements AutoCloseable {
        private final URLClassLoader loader;

        /** @param first put before the usual classpath; null for none */
        Service(Path first, boolean withHapi) throws Exception {
            List<URL> urls = new ArrayList<>();
            if (first != null) {
                urls.add(first.toUri().toURL());
            }
            for (String entry : System.getProperty("java.class.path").split(File.pathSeparator)) {
                if (withHapi || !new File(entry).getName().startsWith("org.hl7.fhir.utilities")) {
                    urls.add(new File(entry).toURI().toURL());
                }
            }
            loader = new URLClassLoader(urls.toArray(URL[]::new), ClassLoader.getPlatformClassLoader());
        }

        Class<?> load(String name) throws Exception {
            return Class.forName(name, true, loader);
        }

        /** One line per speed-up: regex first, then OID. */
        List<String> install() throws Exception {
            Object statuses = load(HapiSpeedups.class.getName()).getMethod("install").invoke(null);
            return ((List<?>) statuses).stream().map(Object::toString).toList();
        }

        boolean matches(CharSequence text, String regex) throws Exception {
            Method matches = load(REGEX_TIMEOUT).getMethod("matches", CharSequence.class, String.class);
            try {
                return (boolean) matches.invoke(null, text, regex);
            } catch (InvocationTargetException e) {
                throw e.getCause() instanceof Exception cause ? cause : e;
            }
        }

        Object oidRegistry() throws Exception {
            Class<?> type = load(OID_UTILITIES);
            Field field = type.getDeclaredField("oidMap");
            field.setAccessible(true);
            return field.get(type.getConstructor().newInstance());
        }

        /** Runs the work as the rubric's validation threads do. */
        <T> T optedIn(Callable<T> work) throws Exception {
            FutureTask<T> task = new FutureTask<>(() -> {
                load(HapiFastPath.class.getName()).getMethod("enableOnThisThread").invoke(null);
                return work.call();
            });
            new Thread(task).start();
            try {
                return task.get();
            } catch (ExecutionException e) {
                throw e.getCause() instanceof Exception cause ? cause : e;
            }
        }

        @Override
        public void close() throws Exception {
            loader.close();
        }
    }

    /** A text that records which thread reads it. */
    private static final class Spy implements CharSequence {
        private volatile Thread reader;

        @Override
        public char charAt(int index) {
            reader = Thread.currentThread();
            return "abc".charAt(index);
        }

        @Override
        public int length() {
            return 3;
        }

        @Override
        public CharSequence subSequence(int start, int end) {
            return "abc".subSequence(start, end);
        }
    }

    private static boolean matchesOnCallingThread(Service service) throws Exception {
        Spy text = new Spy();
        assertTrue(service.matches(text, "[a-c]+"));
        return text.reader == Thread.currentThread();
    }

    private static final int REGEX = 0;
    private static final int OID = 1;

    private static void assumeApplied(String status) {
        // Skipped, not failed: after a HAPI upgrade that changes this code, running HAPI's own is the intended result.
        assumeTrue(status.contains("applied=true"),
                "HAPI changed, so the rubric engine runs without a speed-up. To get it back, see "
                        + "HapiSpeedups: " + status);
    }

    /** Puts a class where the service finds it before HAPI's own. */
    private static void write(Path directory, String name, byte[] classFile) throws Exception {
        Path file = directory.resolve(name.replace('.', '/') + ".class");
        Files.createDirectories(file.getParent());
        Files.write(file, classFile);
    }

    @Test
    void sameRegexCodeIsSpedUpOnOptedInThreadsOnly() throws Exception {
        try (Service service = new Service(null, true)) {
            assumeApplied(service.install().get(REGEX));

            assertTrue(service.optedIn(() -> matchesOnCallingThread(service)));
            assertFalse(matchesOnCallingThread(service), "the legacy engine must keep HAPI's own behaviour");
        }
    }

    @Test
    void sameOidCodeIsSpedUpOnOptedInThreadsOnly() throws Exception {
        try (Service service = new Service(null, true)) {
            assumeApplied(service.install().get(OID));

            Object legacy = service.oidRegistry();
            Object first = service.optedIn(service::oidRegistry);
            Object second = service.optedIn(service::oidRegistry);
            assertEquals(((java.util.Map<?, ?>) legacy).keySet(), ((java.util.Map<?, ?>) first).keySet());
            assertFalse(((java.util.Map<?, ?>) first).isEmpty());
            assertSame(first, second);
            assertNotSame(service.oidRegistry(), service.oidRegistry(), "the legacy engine parses its own");
        }
    }

    @Test
    void changedHapiCodeRunsAsShipped(@TempDir Path changed) throws Exception {
        // Stands in for an upgrade that changed matches(): this one always says no.
        byte[] upgraded = new ByteBuddy().redefine(RegexTimeout.class)
                .method(named("matches").and(takesArguments(CharSequence.class, String.class, long.class)))
                .intercept(FixedValue.value(false)).make().getBytes();
        write(changed, REGEX_TIMEOUT, upgraded);

        try (Service service = new Service(changed, true)) {
            List<String> statuses = service.install();
            assertTrue(statuses.get(0).contains("applied=false"), statuses.get(0));
            assertFalse(service.optedIn(() -> service.matches("abc", "abc")), "the new HAPI code must decide");
            assertNotNull(service.optedIn(service::oidRegistry), "the other speed-up is judged on its own");
        }
    }

    @Test
    void codeHapiFixedItselfIsReportedAsFixed(@TempDir Path fixed) throws Exception {
        // Stand in for the later HAPI versions that match on the calling thread and keep one registry.
        write(fixed, REGEX_TIMEOUT, new ByteBuddy().subclass(Object.class).name(REGEX_TIMEOUT)
                .defineMethod("matches", boolean.class, Visibility.PUBLIC, Ownership.STATIC)
                .withParameters(CharSequence.class, String.class, long.class)
                .intercept(FixedValue.value(true)).make().getBytes());
        write(fixed, OID_UTILITIES, new ByteBuddy().subclass(Object.class).name(OID_UTILITIES)
                .defineField("registry", java.util.Map.class, Visibility.PRIVATE, Ownership.STATIC)
                .make().getBytes());

        try (Service service = new Service(fixed, true)) {
            assertTrue(service.install().stream().allMatch(
                    status -> status.contains("applied=false") && status.contains("fixedByHapi=true")));
        }
    }

    @Test
    void missingHapiDoesNotStopTheService() throws Exception {
        try (Service service = new Service(null, false)) {
            assertTrue(service.install().stream().allMatch(
                    status -> status.contains("applied=false") && status.contains("fixedByHapi=false")));
        }
    }

    @Test
    void hapiLoadedTooEarlyRunsAsShipped() throws Exception {
        try (Service service = new Service(null, true)) {
            service.load(REGEX_TIMEOUT);
            assertTrue(service.install().get(0).contains("applied=false"));
            assertEquals(matchesOnCallingThread(service), service.optedIn(() -> matchesOnCallingThread(service)),
                    "HAPI's own code must decide on every thread");
        }
    }

    @Test
    @Timeout(60)
    void speedupAnswersLikeHapi() throws Exception {
        List<String> regexes = List.of("[ \\r\\n\\t\\S]+", "[^\\s]+(\\s[^\\s]+)*", "\\S*", "[A-Za-z0-9\\-\\.]{1,64}",
                "true|false", "-?(0|[1-9][0-9]*)(\\.[0-9]+)?([eE][+-]?[0-9]+)?",
                "([0-9]([0-9]([0-9][1-9]|[1-9]0)|[1-9]00)|[1-9]000)(-(0[1-9]|1[0-2])(-(0[1-9]|[1-2][0-9]|3[0-1]))?)?",
                BASE64_REGEX, "(", RUNAWAY_REGEX);
        List<String> texts = new ArrayList<>(List.of("", " ", "final", " final", "a  b", "true", "-1.50", "01",
                "2026-12-28", "2026-13-01", "http://loinc.org", "QUJD", "QUJ", "line\nbreak", "\u00e9\u4e2d",
                "x".repeat(65), "a".repeat(200)));
        texts.add(null);
        try (Service service = new Service(null, true)) {
            assumeApplied(service.install().get(REGEX));
            for (String regex : regexes) {
                for (String text : texts) {
                    assertEquals(outcome(() -> service.matches(text, regex)),
                            outcome(() -> service.optedIn(() -> service.matches(text, regex))),
                            regex + " on '" + text + "'");
                }
            }
            // Recurses once per group, so a long attachment overflows the stack on either path.
            String attachment = "QUJD".repeat(500_000);
            assertEquals(outcome(() -> service.matches(attachment, BASE64_REGEX)),
                    outcome(() -> service.optedIn(() -> service.matches(attachment, BASE64_REGEX))));
        }
    }

    @Test
    @Timeout(20)
    void speedupKeepsTheTimeLimitAndStopsWhenInterrupted() throws Exception {
        try (Service service = new Service(null, true)) {
            assumeApplied(service.install().get(REGEX));
            String text = "a".repeat(200);
            assertThrows(TimeoutException.class,
                    () -> service.optedIn(() -> service.matches(text, RUNAWAY_REGEX)));
            RuntimeException interrupted = assertThrows(RuntimeException.class, () -> service.optedIn(() -> {
                Thread.currentThread().interrupt();
                return service.matches(text, RUNAWAY_REGEX);
            }));
            assertInstanceOf(InterruptedException.class, interrupted.getCause());
        }
    }

    private static String outcome(Callable<Boolean> match) {
        try {
            return String.valueOf(match.call());
        } catch (Exception e) {
            Throwable cause = e;
            while (cause.getCause() != null) {
                cause = cause.getCause();
            }
            return e.getClass().getSimpleName() + " from " + cause.getClass().getSimpleName();
        }
    }
}
