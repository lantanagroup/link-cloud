package com.lantanagroup.link.validation.services.execution.executors;

import ca.uhn.fhir.context.support.ConceptValidationOptions;
import com.lantanagroup.link.validation.services.execution.CodeLookupWarmer;
import com.lantanagroup.link.validation.services.execution.CodeLookupWarmer.CodeLookup;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.Timeout;

import java.util.List;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.stream.IntStream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatCode;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

@Timeout(30)
class CodeLookupWarmerTest {

    private final ConceptValidationOptions options = new ConceptValidationOptions();
    private final ValidationSupportChain chain = mock(ValidationSupportChain.class);
    private final ExecutorService pool = Executors.newFixedThreadPool(4);

    /** For tests of the checks themselves: looks nothing up ahead. */
    static CodeLookupWarmer sequential(ValidationSupportChain chain) {
        return new CodeLookupWarmer(chain, null, 1);
    }

    @AfterEach
    void stopPool() {
        pool.shutdownNow();
    }

    private static List<CodeLookup> lookups(int count) {
        return IntStream.range(0, count).mapToObj(i -> new CodeLookup("http://x/cs", "c" + i, null, null)).toList();
    }

    @Test
    void looksSeveralCodesUpAtOnceAndEachOfThemOnce() {
        CountDownLatch fourAtOnce = new CountDownLatch(4);
        Set<String> asked = ConcurrentHashMap.newKeySet();
        when(chain.validateCode(any(), any(), any(), any(), any(), any())).thenAnswer(call -> {
            assertThat(asked.add(call.getArgument(3))).isTrue();
            fourAtOnce.countDown();
            assertThat(fourAtOnce.await(10, TimeUnit.SECONDS)).isTrue();
            return null;
        });

        new CodeLookupWarmer(chain, pool, 4).warm(lookups(20), options);

        assertThat(asked).hasSize(20);
    }

    @Test
    void aFailureStopsTheRestAndIsHandedToTheCheckExactlyOnce() {
        RuntimeException down = new IllegalStateException("terminology server is down");
        when(chain.validateCode(any(), any(), any(), any(), any(), any())).thenThrow(down);
        List<CodeLookup> lookups = lookups(1_000);

        CodeLookupWarmer.Failures failures = new CodeLookupWarmer(chain, pool, 2).warm(lookups, options);

        long handedOver = lookups.stream().filter(lookup -> {
            try {
                failures.throwOnce(lookup);
                return false;
            } catch (IllegalStateException e) {
                return true;
            }
        }).count();
        // one for each thread at most: the other codes were never asked for
        assertThat(handedOver).isBetween(1L, 2L);
        lookups.forEach(lookup -> assertThatCode(() -> failures.throwOnce(lookup)).doesNotThrowAnyException());
    }

    @Test
    void waitsForACallAHelperIsStillMaking() {
        java.util.concurrent.atomic.AtomicInteger open = new java.util.concurrent.atomic.AtomicInteger();
        when(chain.validateCode(any(), any(), any(), any(), any(), any())).thenAnswer(call -> {
            open.incrementAndGet();
            Thread.sleep(Thread.currentThread().getName().startsWith("pool-") ? 100 : 1);
            open.decrementAndGet();
            return null;
        });

        new CodeLookupWarmer(chain, pool, 4).warm(lookups(8), options);

        assertThat(open).hasValue(0);
    }

    @Test
    void aBusyPoolDoesNotHoldTheCheckUp() throws Exception {
        CountDownLatch release = new CountDownLatch(1);
        ExecutorService busy = Executors.newFixedThreadPool(1);
        try {
            busy.submit(() -> release.await(20, TimeUnit.SECONDS));

            new CodeLookupWarmer(chain, busy, 4).warm(lookups(10), options);

            assertThat(release.getCount()).isEqualTo(1);
            for (CodeLookup lookup : lookups(10)) {
                verify(chain).validateCode(any(), any(), any(), org.mockito.ArgumentMatchers.eq(lookup.code()), any(), any());
            }
        } finally {
            release.countDown();
            busy.shutdownNow();
        }
    }

    @Test
    void aSingleCodeIsLeftToTheCheck() {
        new CodeLookupWarmer(chain, pool, 4).warm(lookups(1), options);

        verify(chain, never()).validateCode(any(), any(), any(), any(), any(), any());
    }

    @Test
    void theFailureKeepsItsType() {
        when(chain.validateCode(any(), any(), any(), any(), any(), any())).thenThrow(new IllegalStateException("x"));
        List<CodeLookup> lookups = lookups(2);
        CodeLookupWarmer.Failures failures = new CodeLookupWarmer(chain, pool, 2).warm(lookups, options);

        assertThatThrownBy(() -> lookups.forEach(failures::throwOnce)).isInstanceOf(IllegalStateException.class);
    }
}
