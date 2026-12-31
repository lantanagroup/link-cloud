package com.lantanagroup.link.validation.services.execution;

import ca.uhn.fhir.context.support.ConceptValidationOptions;
import ca.uhn.fhir.context.support.ValidationSupportContext;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Component;

import java.util.ArrayList;
import java.util.Collection;
import java.util.List;
import java.util.Map;
import java.util.Queue;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.ConcurrentLinkedQueue;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Future;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Asks for the codes a TERMINOLOGY or VALUESET check is about to validate, several at a time, so the check does not
 * wait for one terminology server call after another. The answers land in the validation support chain's own cache; the
 * check then asks the chain for each code exactly as it would have, and decides everything itself.
 */
@Component
public class CodeLookupWarmer {

    /** One question for the chain. The display is part of it because the answer can depend on it. */
    public record CodeLookup(String system, String code, String display, String valueSet) {
    }

    /** The calls that failed. The chain does not cache a failure, so the check is given it instead of calling again. */
    public static final class Failures {
        private static final Failures NONE = new Failures(Map.of());

        private final Map<CodeLookup, RuntimeException> byLookup;

        private Failures(Map<CodeLookup, RuntimeException> byLookup) {
            this.byLookup = byLookup;
        }

        /**
         * Throws the failure of this lookup the first time it is asked for, in place of the check's own first call. A
         * later occurrence of the code calls the chain again, as it always has.
         */
        public void throwOnce(CodeLookup lookup) {
            RuntimeException failure = byLookup.isEmpty() ? null : byLookup.remove(lookup);
            if (failure != null) {
                throw failure;
            }
        }
    }

    private final ValidationSupportChain chain;
    private final ExecutorService executor;
    private final int parallelism;

    public CodeLookupWarmer(ValidationSupportChain chain,
                            @Qualifier("terminologyLookupExecutor") ExecutorService executor,
                            @Value("${vaas.checks.terminology-parallelism:4}") int parallelism) {
        this.chain = chain;
        this.executor = executor;
        this.parallelism = Math.max(1, parallelism);
    }

    /**
     * Returns once every lookup has been answered, or after the first failure: with the server down, the remaining
     * codes are left to the check. The calling thread takes part, so a busy pool slows this down but never blocks it.
     *
     * @param options equal to the options the check itself uses; they are part of the chain's cache key
     */
    public Failures warm(Collection<CodeLookup> distinctLookups, ConceptValidationOptions options) {
        int helpers = Math.min(parallelism, distinctLookups.size()) - 1;
        if (helpers < 1) {
            return Failures.NONE;
        }
        Queue<CodeLookup> remaining = new ConcurrentLinkedQueue<>(distinctLookups);
        Map<CodeLookup, RuntimeException> failures = new ConcurrentHashMap<>();
        Runnable work = () -> {
            ValidationSupportContext context = new ValidationSupportContext(chain);
            CodeLookup next;
            while (failures.isEmpty() && (next = remaining.poll()) != null) {
                try {
                    chain.validateCode(context, options, next.system(), next.code(), next.display(), next.valueSet());
                } catch (RuntimeException e) {
                    failures.put(next, e);
                }
            }
        };

        List<Helper> started = new ArrayList<>(helpers);
        try {
            for (int i = 0; i < helpers; i++) {
                AtomicBoolean taken = new AtomicBoolean();
                started.add(new Helper(taken, executor.submit(() -> {
                    if (taken.compareAndSet(false, true)) {
                        work.run();
                    }
                })));
            }
        } catch (RejectedExecutionException e) {
            // shutting down: the calling thread does the rest
        }
        work.run();
        started.forEach(Helper::finish);
        return failures.isEmpty() ? Failures.NONE : new Failures(failures);
    }

    /** Whoever takes it first decides: a pool thread does the work, the calling thread calls it off. */
    private record Helper(AtomicBoolean taken, Future<?> result) {

        /** Waits for the call this helper is making, but not for one still queued behind other checks' lookups. */
        void finish() {
            if (taken.compareAndSet(false, true)) {
                result.cancel(false);
                return;
            }
            try {
                result.get();
            } catch (ExecutionException e) {
                // an Error, which the check will meet itself
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
        }
    }
}
