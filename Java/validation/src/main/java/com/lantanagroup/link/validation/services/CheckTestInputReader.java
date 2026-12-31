package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.parser.DataFormatException;
import ca.uhn.fhir.parser.IParser;
import ca.uhn.fhir.parser.LenientErrorHandler;
import com.fasterxml.jackson.core.JacksonException;
import com.fasterxml.jackson.core.JsonLocation;
import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.core.StreamReadFeature;
import com.fasterxml.jackson.core.StreamWriteFeature;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.cfg.JsonNodeFeature;
import com.fasterxml.jackson.databind.json.JsonMapper;
import com.fasterxml.jackson.dataformat.yaml.YAMLFactory;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Component;
import org.yaml.snakeyaml.LoaderOptions;

import java.util.List;

/**
 * Reads the FHIR input a test of checks runs against: the stored sample ({@link RubricSampleService}), or the text of
 * a JSON or YAML file the caller sent in its place.
 *
 * <p>Both are parsed as FHIR R4 the same way: an element FHIR does not define is ignored, not refused, and nothing
 * the parser notices is logged, because the input can hold patient data. For the same reason no error message quotes
 * the input: a refusal says what is wrong and where (line and column), never the text it found there.
 */
@Component
public class CheckTestInputReader {

    /** The message of a 400 for a sent resource that cannot be used; errors says why. */
    public static final String INVALID_BUNDLE = "Invalid bundle";

    private static final String FIELD = "bundle";

    private final FhirContext fhirContext;
    private final ObjectMapper jsonMapper;
    private final ObjectMapper yamlMapper;

    /**
     * @param maxBytes the largest request $test-checks takes, so the YAML reader's own limit (3 MB unless set) never
     *                 refuses text the request limit let through
     */
    public CheckTestInputReader(FhirContext fhirContext,
                                @Value("${link.rubric.sample-max-bytes:" + RubricSampleService.DEFAULT_MAX_BYTES + "}")
                                long maxBytes) {
        this.fhirContext = fhirContext;
        // a key sent twice, or anything after the resource, is refused rather than silently resolved
        this.jsonMapper = JsonMapper.builder()
                .enable(StreamReadFeature.STRICT_DUPLICATE_DETECTION)
                .enable(DeserializationFeature.FAIL_ON_TRAILING_TOKENS)
                .enable(StreamWriteFeature.WRITE_BIGDECIMAL_AS_PLAIN)
                .build();
        LoaderOptions loaderOptions = new LoaderOptions();
        loaderOptions.setCodePointLimit((int) Math.min(Integer.MAX_VALUE, maxBytes));
        // decimals are kept as written (1.50 stays 1.50), as they are when FHIR JSON is read
        this.yamlMapper = YAMLMapper.builder(YAMLFactory.builder().loaderOptions(loaderOptions).build())
                .enable(StreamReadFeature.STRICT_DUPLICATE_DETECTION)
                .enable(DeserializationFeature.FAIL_ON_TRAILING_TOKENS)
                .enable(DeserializationFeature.USE_BIG_DECIMAL_FOR_FLOATS)
                .disable(JsonNodeFeature.STRIP_TRAILING_BIGDECIMAL_ZEROES)
                .build();
    }

    /**
     * The stored sample, which the service loaded and checked is JSON.
     *
     * @throws IllegalStateException when it is not FHIR that can be parsed, which is a server problem
     */
    public IBaseResource readSample(String json) {
        try {
            return parser().parseResource(json);
        } catch (RuntimeException e) {
            // the parser's message can quote the sample, which is patient data: only the kind of failure is kept
            throw new IllegalStateException("The rubric sample is not FHIR that can be parsed ("
                    + e.getClass().getSimpleName() + ")");
        }
    }

    /**
     * A FHIR resource sent as the text of a JSON or YAML file: JSON when its first character, after any byte order
     * mark and white space, is '{', YAML otherwise. Any R4 resource type is taken.
     *
     * @throws InvalidRubricRequestException when the text is blank, is not well-formed, is not one object with a
     *                                       known resourceType, or is not FHIR that can be parsed
     */
    public IBaseResource readSent(String text) {
        String content = text.startsWith("\uFEFF") ? text.substring(1) : text;
        if (content.isBlank()) {
            throw invalid("must not be blank");
        }
        boolean json = content.stripLeading().startsWith("{");
        JsonNode tree = readTree(content, json);
        requireResource(tree);
        // JSON goes to the parser as it was sent; YAML is written out as the JSON it stands for
        String fhirJson = json ? content : writeJson(tree);
        try {
            return parser().parseResource(fhirJson);
        } catch (RuntimeException e) {
            throw invalid("is not a FHIR R4 resource that can be read");
        }
    }

    private void requireResource(JsonNode tree) {
        if (tree == null || !tree.isObject()) {
            throw invalid("must be one FHIR resource: a JSON or YAML object");
        }
        JsonNode resourceType = tree.get("resourceType");
        if (resourceType == null || !resourceType.isTextual() || resourceType.asText().isBlank()) {
            throw invalid("resourceType is required");
        }
        if (!isResourceType(resourceType.asText())) {
            throw invalid("resourceType is not a FHIR R4 resource type");
        }
    }

    private JsonNode readTree(String content, boolean json) {
        try {
            return (json ? jsonMapper : yamlMapper).readTree(content);
        } catch (JacksonException e) {
            // the parser's message can quote the text it stopped at: only where it stopped is kept
            throw invalid("could not be read as " + (json ? "JSON" : "YAML") + where(e.getLocation()));
        }
    }

    private static String where(JsonLocation location) {
        if (location == null || location.getLineNr() < 1) {
            return "";
        }
        return " at line " + location.getLineNr()
                + (location.getColumnNr() > 0 ? ", column " + location.getColumnNr() : "");
    }

    private boolean isResourceType(String name) {
        try {
            fhirContext.getResourceDefinition(name);
            return true;
        } catch (DataFormatException e) {
            return false;
        }
    }

    private String writeJson(JsonNode tree) {
        try {
            return jsonMapper.writeValueAsString(tree);
        } catch (JsonProcessingException e) {
            // a tree that was just read always writes back out
            throw new IllegalStateException("Could not write the sent resource as JSON", e);
        }
    }

    // lenient, as the context's default parser is, but without logging what it notices: that can quote the data
    private IParser parser() {
        return fhirContext.newJsonParser().setParserErrorHandler(new LenientErrorHandler(false));
    }

    private static InvalidRubricRequestException invalid(String problem) {
        return new InvalidRubricRequestException(INVALID_BUNDLE, List.of(FIELD + ": " + problem));
    }
}
