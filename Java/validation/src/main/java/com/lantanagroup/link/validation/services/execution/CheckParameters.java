package com.lantanagroup.link.validation.services.execution;

import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.github.benmanes.caffeine.cache.Cache;
import com.github.benmanes.caffeine.cache.Caffeine;

/**
 * A check's parameters, parsed once instead of on every run. Kept by the JSON text itself, so an edited check is parsed
 * again and a stale result is not possible. The nodes are shared between threads: read them, never change them.
 */
public final class CheckParameters {

    /** About 8 million characters of parameters; the largest whole rubric definition is 256 KB. */
    private static final long MAX_CACHED_CHARS = 8_000_000;

    private static final Cache<String, JsonNode> PARSED = Caffeine.newBuilder()
            .maximumWeight(MAX_CACHED_CHARS)
            .weigher((String json, JsonNode node) -> json.length())
            .build();

    private CheckParameters() {
    }

    /** What {@code objectMapper.readTree(json)} gives, including its exception when the text is not valid JSON. */
    public static JsonNode parse(ObjectMapper objectMapper, String json) throws JsonProcessingException {
        JsonNode parsed = PARSED.getIfPresent(json);
        if (parsed == null) {
            parsed = objectMapper.readTree(json);
            PARSED.put(json, parsed);
        }
        return parsed;
    }
}
