package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.core.JacksonException;
import com.fasterxml.jackson.core.JsonParser;
import com.fasterxml.jackson.core.JsonToken;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.JsonMappingException;
import com.fasterxml.jackson.databind.MapperFeature;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.cfg.CoercionAction;
import com.fasterxml.jackson.databind.cfg.CoercionInputShape;
import com.fasterxml.jackson.databind.exc.MismatchedInputException;
import com.fasterxml.jackson.databind.exc.UnrecognizedPropertyException;
import com.fasterxml.jackson.databind.type.LogicalType;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.PayloadParseException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.CheckTestRequestDto;
import com.lantanagroup.link.validation.models.RubricSearchRequest;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.services.RubricDefinitionValidator;
import com.lantanagroup.link.validation.services.RubricSampleService;
import com.lantanagroup.link.validation.utils.BoundedErrors;
import com.lantanagroup.link.validation.utils.DecimalYamlFactory;
import jakarta.validation.ConstraintViolation;
import jakarta.validation.Validator;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Component;

import java.io.IOException;
import java.io.UncheckedIOException;
import java.math.BigInteger;
import java.util.Arrays;
import java.util.List;
import java.util.Locale;
import java.util.function.Function;
import java.util.regex.Pattern;

/**
 * Reads what the rubric endpoints are sent. Definitions, searches and tests of checks are read strictly: a key that is
 * not part of the contract, a value of the wrong type, a body over its size limit or a broken constraint is refused
 * with a message that names it, rather than ignored or converted.
 */
@Component
public class RubricRequestReader {

    public static final String APPLICATION_YAML_VALUE = "application/yaml";
    public static final String APPLICATION_X_YAML_VALUE = "application/x-yaml";
    public static final String TEXT_YAML_VALUE = "text/yaml";

    private static final String INVALID_SEARCH = "Invalid rubric search request";
    private static final String INVALID_DEFINITION = "Invalid rubric definition";
    // the message RubricDefinitionValidator.validateChecks gives, so every refusal of a test request reads alike
    private static final String INVALID_CHECKS = RubricDefinitionValidator.INVALID_CHECKS;
    // the name the validator gives a value inside a list or map in a violation's path, e.g. ".<list element>"
    private static final Pattern CONTAINER_ELEMENT = Pattern.compile("\\.<[^>]+>");

    private final Validator validator;
    // Strict copies used only for request parsing: unknown payload keys are treated as typos,
    // not extensions. The shared Spring ObjectMapper remains lenient for response serialization.
    private final ObjectMapper strictJsonMapper;
    private final YAMLMapper strictYamlMapper;
    private final int maxPayloadBytes;
    // $test-checks can carry a whole FHIR resource, so it takes the sample's limit (see RubricPayloadLimitConfig)
    private final long testChecksMaxPayloadBytes;
    private final int maxChecks;

    public RubricRequestReader(ObjectMapper objectMapper,
                               Validator validator,
                               @Value("${link.rubric.max-payload-bytes:262144}") int maxPayloadBytes,
                               @Value("${link.rubric.sample-max-bytes:" + RubricSampleService.DEFAULT_MAX_BYTES + "}")
                               long testChecksMaxPayloadBytes,
                               @Value("${link.rubric.max-checks:200}") int maxChecks) {
        this.validator = validator;
        this.maxPayloadBytes = maxPayloadBytes;
        this.testChecksMaxPayloadBytes = testChecksMaxPayloadBytes;
        this.maxChecks = maxChecks;
        this.strictJsonMapper = objectMapper.copy()
                .enable(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES);
        // The shared mapper ignores capitals in names (application.yml). Here they must be exact, as they already are
        // in YAML: otherwise "weight" and "WEIGHT" are one field given twice, and the last one wins.
        this.strictJsonMapper.configure(MapperFeature.ACCEPT_CASE_INSENSITIVE_PROPERTIES, false);
        this.strictJsonMapper.configure(MapperFeature.ACCEPT_CASE_INSENSITIVE_ENUMS, false);
        this.strictJsonMapper.getFactory().enable(JsonParser.Feature.STRICT_DUPLICATE_DETECTION);
        this.strictYamlMapper = new YAMLMapper(new DecimalYamlFactory());
        this.strictYamlMapper.enable(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES);
        this.strictYamlMapper.getFactory().enable(JsonParser.Feature.STRICT_DUPLICATE_DETECTION);
        refuseConversions(this.strictJsonMapper);
        refuseConversions(this.strictYamlMapper);
    }

    /**
     * The definition a body holds, as JSON or YAML. Its constraints are not checked yet: {@link #validateDefinition}
     * does that, so that $validate can show a definition that breaks them.
     *
     * @throws PayloadParseException            when the body is too large, is not well-formed or is just null
     * @throws InvalidRubricDefinitionException when it has an unknown key or a value of the wrong type
     */
    public RubricVersionPayloadDto readDefinition(String rawBody, String contentType) {
        requireWithinDefinitionLimit(rawBody);
        return parsePayload(rawBody, isYaml(contentType));
    }

    // Manual binding (raw String body) bypasses @Valid, so run bean validation explicitly.
    public void validateDefinition(RubricVersionPayloadDto payload) {
        requireWithinMaxChecks(payload.getChecks(), INVALID_DEFINITION);
        validateBean(payload, INVALID_DEFINITION);
    }

    /**
     * The checks to test and what to test them against, their constraints checked; null for a body of just null,
     * which has no checks: the checks' own rules refuse that.
     */
    public CheckTestRequestDto readCheckTest(String rawBody) {
        requireWithinPayloadLimit(rawBody, testChecksMaxPayloadBytes);
        CheckTestRequestDto request =
                parseStrictly(rawBody, false, CheckTestRequestDto.class, "request", INVALID_CHECKS);
        if (request != null) {
            requireWithinMaxChecks(request.getChecks(), INVALID_CHECKS);
            validateBean(request, INVALID_CHECKS);
        }
        return request;
    }

    // An empty body is a search for everything. The body is read with the strict mapper, so an unknown field is a 400
    // rather than a filter that is silently dropped.
    public RubricSearchRequest readSearch(String rawBody) {
        if (rawBody == null || rawBody.isBlank()) {
            return RubricSearchRequest.EMPTY;
        }
        RubricSearchRequest request;
        try {
            request = readStrictly(strictJsonMapper, rawBody, RubricSearchRequest.class,
                    error -> new InvalidRubricRequestException(INVALID_SEARCH, List.of(error)));
        } catch (UnrecognizedPropertyException e) {
            throw new InvalidRubricRequestException(INVALID_SEARCH,
                    List.of("unknown property '" + BoundedErrors.shown(e.getPropertyName()) + "'"));
        } catch (JacksonException e) {
            throw new PayloadParseException("Malformed JSON search request: " + e.getOriginalMessage(), e);
        } catch (IOException e) {
            // reading a String does no I/O
            throw new UncheckedIOException(e);
        }
        if (request == null) {
            return RubricSearchRequest.EMPTY;
        }
        requireValidSearch(request);
        return request;
    }

    // a search, or the page a search asks for, that breaks a rule is a 400 listing each rule it breaks
    public void requireValidSearch(Object request) {
        var violations = validator.validate(request);
        if (!violations.isEmpty()) {
            throw new InvalidRubricRequestException(INVALID_SEARCH, violations.stream()
                    .map(RubricRequestReader::describe)
                    .sorted()
                    .toList());
        }
    }

    public static boolean isYaml(String contentType) {
        if (contentType == null) return false;
        String normalized = contentType.toLowerCase(Locale.ROOT);
        return normalized.contains(APPLICATION_YAML_VALUE)
                || normalized.contains(APPLICATION_X_YAML_VALUE)
                || normalized.contains(TEXT_YAML_VALUE);
    }

    private RubricVersionPayloadDto parsePayload(String rawBody, boolean isYaml) {
        RubricVersionPayloadDto payload =
                parseStrictly(rawBody, isYaml, RubricVersionPayloadDto.class, "rubric payload", INVALID_DEFINITION);
        // A body of just null (JSON null, YAML ~ or null) is well-formed but holds no definition. Refuse it here,
        // before bean validation, which throws IllegalArgumentException on null and would surface as a 500.
        if (payload == null) {
            throw new PayloadParseException("Malformed " + (isYaml ? "YAML" : "JSON")
                    + " rubric payload: the body must be a rubric definition object, not null", null);
        }
        return payload;
    }

    /**
     * Reads a request body strictly: a key that is not part of the contract, or a value of the wrong type, is a 400
     * listing it, a body that is not well-formed a 400 saying so.
     *
     * @param what    what the body is, for the message when it is not well-formed
     * @param invalid the message when it has an unknown key
     */
    private <T> T parseStrictly(String rawBody, boolean isYaml, Class<T> type, String what, String invalid) {
        try {
            return readStrictly(isYaml ? strictYamlMapper : strictJsonMapper, rawBody, type,
                    error -> new InvalidRubricDefinitionException(invalid, List.of(error)));
        } catch (UnrecognizedPropertyException e) {
            throw new InvalidRubricDefinitionException(invalid,
                    List.of(pathOf(e) + ": unknown property '" + BoundedErrors.shown(e.getPropertyName()) + "'"));
        } catch (JacksonException e) {
            throw new PayloadParseException(
                    "Malformed " + (isYaml ? "YAML" : "JSON") + " " + what + ": " + e.getOriginalMessage(), e);
        } catch (IOException e) {
            // reading a String does no I/O
            throw new UncheckedIOException(e);
        }
    }

    /** Refuses a definition over link.rubric.max-payload-bytes with a {@link PayloadParseException}. */
    public void requireWithinDefinitionLimit(String rawBody) {
        requireWithinPayloadLimit(rawBody, maxPayloadBytes);
    }

    // Secondary safeguard behind RubricPayloadLimitConfig for chunked requests without a Content-Length header.
    private static void requireWithinPayloadLimit(String rawBody, long limit) {
        if (utf8ByteLength(rawBody) > limit) {
            throw new PayloadParseException(
                    "Rubric payload exceeds maximum size of " + limit + " bytes", null);
        }
    }

    // counts UTF-8 bytes without materializing a full byte-array copy of the body
    private static long utf8ByteLength(String s) {
        long bytes = 0;
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (c < 0x80) bytes += 1;
            else if (c < 0x800) bytes += 2;
            else if (Character.isHighSurrogate(c) && i + 1 < s.length()) { bytes += 4; i++; }
            else bytes += 3;
        }
        return bytes;
    }

    // Before bean validation, which reports every missing field of every check: a small body can hold millions of
    // empty ones. The message is the one RubricDefinitionValidator gives.
    private void requireWithinMaxChecks(List<CheckDto> checks, String invalid) {
        if (checks != null && checks.size() > maxChecks) {
            throw new InvalidRubricDefinitionException(invalid,
                    List.of("checks: at most " + maxChecks + " checks are allowed (got " + checks.size() + ")"));
        }
    }

    private void validateBean(Object body, String invalid) {
        var violations = validator.validate(body);
        if (!violations.isEmpty()) {
            List<String> errors = violations.stream()
                    .map(RubricRequestReader::describe)
                    .sorted()
                    .toList();
            throw new InvalidRubricDefinitionException(invalid, errors);
        }
    }

    // A value of the wrong type is refused, never converted: "50" is not taken for a number, 2.5 is not cut to a
    // whole number, 1 or "true" is not taken for true, 123 is not taken for text, and 0 is not taken for the
    // first value of a list of names. readStrictly turns the refusal into a message naming the field.
    private static void refuseConversions(ObjectMapper mapper) {
        mapper.enable(DeserializationFeature.FAIL_ON_NUMBERS_FOR_ENUMS);
        for (LogicalType type : List.of(LogicalType.Integer, LogicalType.Float, LogicalType.Boolean)) {
            mapper.coercionConfigFor(type)
                    .setCoercion(CoercionInputShape.String, CoercionAction.Fail)
                    .setCoercion(CoercionInputShape.EmptyString, CoercionAction.Fail);
        }
        mapper.coercionConfigFor(LogicalType.Integer).setCoercion(CoercionInputShape.Float, CoercionAction.Fail);
        mapper.coercionConfigFor(LogicalType.Boolean).setCoercion(CoercionInputShape.Integer, CoercionAction.Fail);
        mapper.coercionConfigFor(LogicalType.Textual)
                .setCoercion(CoercionInputShape.Integer, CoercionAction.Fail)
                .setCoercion(CoercionInputShape.Float, CoercionAction.Fail)
                .setCoercion(CoercionInputShape.Boolean, CoercionAction.Fail);
    }

    /**
     * Reads a body with a parser of its own, open until the reading ends: when a value has the wrong type the parser
     * still stands on it, so the message can show it as it was sent.
     *
     * @param wrongType makes the exception for a value of the wrong type, from the message describing it
     */
    private static <T> T readStrictly(ObjectMapper mapper, String rawBody, Class<T> type,
                                      Function<String, RuntimeException> wrongType) throws IOException {
        try (JsonParser parser = mapper.createParser(rawBody)) {
            try {
                return mapper.readValue(parser, type);
            } catch (UnrecognizedPropertyException e) {
                throw e;
            } catch (MismatchedInputException e) {
                String expected = expectedType(e.getTargetType());
                JsonToken sent = parser.currentToken();
                // a list or an object where one value belongs is left to the caller, as a body it cannot read
                if (expected == null || sent == null || !sent.isScalarValue()) {
                    throw e;
                }
                throw wrongType.apply(typeError(e, expected, parser));
            }
        }
    }

    // "checks[0].weight: must be a number (got \"50\")", or for a name "status[0]: 'X' is not one of [...]"
    private static String typeError(MismatchedInputException e, String expected, JsonParser parser) throws IOException {
        String sent = BoundedErrors.shown(parser.getText());
        if (e.getTargetType().isEnum()) {
            return jsonPath(e) + ": '" + sent + "' is not one of " + expected;
        }
        String shown = parser.currentToken() == JsonToken.VALUE_STRING ? "\"" + sent + "\"" : sent;
        return jsonPath(e) + ": must be " + expected + " (got " + shown + ")";
    }

    // What a single value of this type is, for a message; null for anything else (an object, a list).
    private static String expectedType(Class<?> target) {
        if (target == null) {
            return null;
        }
        if (target.isEnum()) {
            return Arrays.toString(target.getEnumConstants());
        }
        if (target == Boolean.class || target == boolean.class) {
            return "true or false";
        }
        if (target == String.class) {
            return "text";
        }
        if (target == Integer.class || target == int.class || target == Long.class || target == long.class
                || target == Short.class || target == short.class || target == BigInteger.class) {
            return "a whole number";
        }
        if (Number.class.isAssignableFrom(target) || target == double.class || target == float.class) {
            return "a number";
        }
        return null;
    }

    // "owner[1]: must not be blank": where the rule was broken, without the validator's name for a list element
    // ("owner[1].<list element>"), then the rule
    private static String describe(ConstraintViolation<?> violation) {
        String path = CONTAINER_ELEMENT.matcher(violation.getPropertyPath().toString()).replaceAll("");
        return path + ": " + violation.getMessage();
    }

    // Where in the body a value was rejected, e.g. "status[1]".
    private static String jsonPath(JsonMappingException e) {
        StringBuilder path = new StringBuilder();
        for (var ref : e.getPath()) {
            if (ref.getFieldName() != null) {
                if (!path.isEmpty()) path.append('.');
                path.append(ref.getFieldName());
            } else if (ref.getIndex() >= 0) {
                path.append('[').append(ref.getIndex()).append(']');
            }
        }
        return path.isEmpty() ? "body" : path.toString();
    }

    // Renders the location of an unrecognized key, e.g. "payload" (top level) or "checks[0]".
    private static String pathOf(UnrecognizedPropertyException e) {
        StringBuilder path = new StringBuilder();
        for (var ref : e.getPath()) {
            if (ref.getFieldName() != null && !ref.getFieldName().equals(e.getPropertyName())) {
                if (!path.isEmpty()) path.append('.');
                path.append(ref.getFieldName());
            } else if (ref.getIndex() >= 0) {
                path.append('[').append(ref.getIndex()).append(']');
            }
        }
        return path.length() > 0 ? path.toString() : "payload";
    }
}
