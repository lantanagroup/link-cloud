package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.databind.JsonNode;
import lombok.AccessLevel;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;
import org.hl7.fhir.instance.model.api.IBaseResource;

import java.time.OffsetDateTime;
import java.util.Collections;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.CompletionException;
import java.util.concurrent.ConcurrentHashMap;
import java.util.function.Supplier;

@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
public class ExecutionContext {
    private UUID requestId;
    private String correlationId;
    private SubjectDto subject;
    // optional; null when the payload only carries bundle entries
    private IBaseResource resource;
    @Builder.Default
    private List<IBaseResource> bundleEntries = Collections.emptyList();

    // @Builder.Default doesn't cover the no-args constructor or setters, so guard against null here
    public List<IBaseResource> getBundleEntries() {
        return bundleEntries != null ? bundleEntries : Collections.emptyList();
    }

    @Builder.Default
    private Map<String, IBaseResource> referenceIndex = Collections.emptyMap();

    public Map<String, IBaseResource> getReferenceIndex() {
        return referenceIndex != null ? referenceIndex : Collections.emptyMap();
    }

    // The payload as received over REST; null when the caller passed an already-parsed resource (the Kafka
    // consumers). Nothing reads it today; use getResource() for the payload's content.
    private JsonNode rawPayload;
    private Map<String, Object> contextVars;
    private String requestor;
    private OffsetDateTime requestedAt;

    // Results shared between the checks of ONE evaluation. A context lives for a single evaluation of a
    // single payload, so nothing here outlives it or crosses patients. Initialized and final, so Lombok
    // keeps it out of the builder, the all-args constructor and the setters.
    @Getter(AccessLevel.NONE)
    private final Map<Object, CompletableFuture<Object>> memo = new ConcurrentHashMap<>();

    /**
     * Returns the value for {@code key}, computing it with {@code supplier} the first time only. Checks run
     * on several threads: a check that needs a value another is already computing waits for it rather than
     * computing it again. A failure is not remembered, so a later check retries instead of inheriting a
     * transient error (callers already waiting on the failed attempt do see it).
     */
    @SuppressWarnings("unchecked")
    public <T> T memoize(Object key, Supplier<T> supplier) {
        CompletableFuture<Object> mine = new CompletableFuture<>();
        CompletableFuture<Object> existing = memo.putIfAbsent(key, mine);
        if (existing == null) {
            try {
                T value = supplier.get();
                mine.complete(value);
                return value;
            } catch (RuntimeException | Error e) {
                memo.remove(key, mine);
                mine.completeExceptionally(e);
                throw e;
            }
        }
        try {
            return (T) existing.join();
        } catch (CompletionException e) {
            if (e.getCause() instanceof RuntimeException runtime) {
                throw runtime;
            }
            if (e.getCause() instanceof Error error) {
                throw error;
            }
            throw e;
        }
    }
}
