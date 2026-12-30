package com.lantanagroup.link.validation.controllers;

import java.util.Locale;
import com.fasterxml.jackson.core.JacksonException;
import com.fasterxml.jackson.core.JsonParser;
import com.fasterxml.jackson.core.JsonToken;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.JsonMappingException;
import com.fasterxml.jackson.databind.MapperFeature;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.cfg.CoercionAction;
import com.fasterxml.jackson.databind.cfg.CoercionInputShape;
import com.fasterxml.jackson.databind.exc.MismatchedInputException;
import com.fasterxml.jackson.databind.exc.UnrecognizedPropertyException;
import com.fasterxml.jackson.databind.type.LogicalType;
import com.fasterxml.jackson.databind.util.RawValue;
import com.fasterxml.jackson.dataformat.yaml.YAMLGenerator;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.PayloadParseException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.CheckTestRequestDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto;
import com.lantanagroup.link.validation.models.PageParams;
import com.lantanagroup.link.validation.models.RubricDetailDto;
import com.lantanagroup.link.validation.models.RubricIdSemverCheckDto;
import com.lantanagroup.link.validation.models.RubricIdVersionsDto;
import com.lantanagroup.link.validation.models.RubricLifecycleEventDto;
import com.lantanagroup.link.validation.models.RubricSearchRequest;
import com.lantanagroup.link.validation.models.RubricSearchPageDto;
import com.lantanagroup.link.validation.models.RubricSearchResultDto;
import com.lantanagroup.link.validation.models.RubricSettingsDto;
import com.lantanagroup.link.validation.models.RubricSummaryDto;
import com.lantanagroup.link.validation.models.RubricValidationResultDto;
import com.lantanagroup.link.validation.models.RubricVersionDetailDto;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.models.RubricVersionSummaryDto;
import com.lantanagroup.link.validation.records.ApiResponse;
import com.lantanagroup.link.validation.records.PagedData;
import com.lantanagroup.link.validation.records.RubricSavePrecondition;
import com.lantanagroup.link.validation.records.RubricSearch;
import com.lantanagroup.link.validation.records.RubricSearchResult;
import com.lantanagroup.link.validation.services.RubricCheckTestService;
import com.lantanagroup.link.validation.services.RubricDefinitionValidator;
import com.lantanagroup.link.validation.services.RubricRegistryService;
import com.lantanagroup.link.validation.services.RubricSampleService;
import com.lantanagroup.link.validation.services.RubricSettingsService;
import com.lantanagroup.link.validation.utils.StoredDefinitions;
import com.lantanagroup.link.validation.utils.BoundedErrors;
import com.lantanagroup.link.validation.utils.DecimalYamlFactory;
import io.swagger.v3.oas.annotations.Operation;
import io.swagger.v3.oas.annotations.responses.ApiResponses;
import io.swagger.v3.oas.annotations.security.SecurityRequirement;
import io.swagger.v3.oas.annotations.tags.Tag;
import jakarta.validation.ConstraintViolation;
import jakarta.validation.Validator;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Pageable;
import org.springframework.data.domain.Sort;
import org.springframework.data.web.PageableDefault;
import org.springframework.http.ContentDisposition;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.http.MediaType;
import org.springframework.http.ResponseEntity;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.web.bind.annotation.DeleteMapping;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestHeader;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.RestController;
import org.springframework.web.servlet.support.ServletUriComponentsBuilder;

import java.io.IOException;
import java.io.UncheckedIOException;
import java.math.BigInteger;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.security.Principal;
import java.util.Arrays;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.function.Function;
import java.util.regex.Pattern;

// Rubrics decide what validation enforces for every facility, so reading and changing them is for Link
// administrators. Enforced when the service does not run with anonymous access (see MethodSecurityConfig).
@RestController
@RequestMapping("/api/validation/rubrics")
@PreAuthorize("hasAuthority('IsLinkAdmin')")
@SecurityRequirement(name = "bearer-key")
@Tag(name = "Rubric Registry", description = "Authoring and lifecycle: register, publish, retire")
public class RubricController {

    private static final String APPLICATION_YAML_VALUE = "application/yaml";
    private static final String APPLICATION_X_YAML_VALUE = "application/x-yaml";
    private static final String TEXT_YAML_VALUE = "text/yaml";

    // What the list can be sorted by. A sort on anything else is refused rather than passed to the query.
    private static final Set<String> SORTABLE = Set.of("rubricId", "description", "owner", "createdAt", "updatedAt");
    private static final String INVALID_SEARCH = "Invalid rubric search request";
    // the name the validator gives a value inside a list or map in a violation's path, e.g. ".<list element>"
    private static final Pattern CONTAINER_ELEMENT = Pattern.compile("\\.<[^>]+>");
    // the message RubricDefinitionValidator.validateChecks gives, so every refusal of a test request reads alike
    private static final String INVALID_CHECKS = RubricDefinitionValidator.INVALID_CHECKS;

    private final RubricRegistryService registry;
    private final RubricSettingsService settings;
    private final RubricSampleService samples;
    private final RubricCheckTestService checkTests;
    private final ObjectMapper objectMapper;
    private final Validator validator;
    // Strict copies used only for request parsing: unknown payload keys are treated as typos,
    // not extensions. The shared Spring ObjectMapper remains lenient for response serialization.
    private final ObjectMapper strictJsonMapper;
    private final YAMLMapper strictYamlMapper;
    // Writes a definition as YAML a person can read and this controller's strict reader takes back unchanged.
    private final YAMLMapper yamlWriter;
    private final int maxPayloadBytes;
    // $test-checks can carry a whole FHIR resource, so it takes the sample's limit (see RubricPayloadLimitConfig)
    private final long testChecksMaxPayloadBytes;
    private final int maxChecks;

    public RubricController(RubricRegistryService registry,
                            RubricSettingsService settings,
                            RubricSampleService samples,
                            RubricCheckTestService checkTests,
                            ObjectMapper objectMapper,
                            Validator validator,
                            @Value("${link.rubric.max-payload-bytes:262144}") int maxPayloadBytes,
                            @Value("${link.rubric.sample-max-bytes:" + RubricSampleService.DEFAULT_MAX_BYTES + "}")
                            long testChecksMaxPayloadBytes,
                            @Value("${link.rubric.max-checks:200}") int maxChecks) {
        this.registry = registry;
        this.settings = settings;
        this.samples = samples;
        this.checkTests = checkTests;
        this.objectMapper = objectMapper;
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
        // No "---" line, and no quotes except where a string would otherwise read back as something else:
        // text that looks like a number ("001") or a keyword ("true") stays quoted, so it stays a string.
        this.yamlWriter = YAMLMapper.builder()
                .disable(YAMLGenerator.Feature.WRITE_DOC_START_MARKER)
                .enable(YAMLGenerator.Feature.MINIMIZE_QUOTES)
                .enable(YAMLGenerator.Feature.ALWAYS_QUOTE_NUMBERS_AS_STRINGS)
                .build();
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

    @Operation(summary = "List rubrics (paged), each with its versions. Optional filters: status (only rubrics "
            + "having a version in that status), search (text found in the rubric's id, description or owner, or in the own "
            + "description or owner of a version in that status) and owner (exact). "
            + "With a status the versions are trimmed to it, unless allVersions=true. "
            + "Sortable by rubricId, description, owner, createdAt and updatedAt")
    @GetMapping
    public ResponseEntity<ApiResponse<PagedData<RubricSummaryDto>>> listRubrics(
            @RequestParam(required = false) RubricVersionStatus status,
            @RequestParam(required = false) String search,
            @RequestParam(required = false) String owner,
            @RequestParam(required = false, defaultValue = "false") boolean allVersions,
            @PageableDefault(size = 20, sort = "rubricId") Pageable pageable) {
        // the same cap $search applies to its search text
        if (search != null && search.length() > RubricSearchRequest.MAX_SEARCH_LENGTH) {
            throw new InvalidRubricRequestException("Invalid search request",
                    List.of("search: size must be between 0 and " + RubricSearchRequest.MAX_SEARCH_LENGTH));
        }
        var rubricPage = registry.searchRubrics(new RubricSearch(status, search, owner), sortable(pageable));
        List<String> rubricIds = rubricPage.getContent().stream().map(Rubric::getRubricId).toList();
        Map<String, List<RubricVersion>> versionsByRubric =
                registry.versionsByRubricId(rubricIds, allVersions ? null : status);
        Map<Long, Integer> checkCounts = checkCounts(versionsByRubric.values().stream().flatMap(List::stream).toList());
        PagedData<RubricSummaryDto> page = PagedData.from(rubricPage, r -> RubricSummaryDto.from(r,
                versionSummaries(versionsByRubric.getOrDefault(r.getRubricId(), List.of()), checkCounts)));
        return ResponseEntity.ok(ApiResponse.ok("Rubrics fetched successfully", page));
    }

    // A sort on a property the list does not offer is a 400, not a query on whatever was named. Sorting
    // always ends on the id, so rubrics that tie on the chosen property keep one order from page to page.
    private static Pageable sortable(Pageable pageable) {
        for (Sort.Order order : pageable.getSort()) {
            if (!SORTABLE.contains(order.getProperty())) {
                throw new InvalidRubricRequestException("Cannot sort by '" + order.getProperty()
                        + "'; use one of " + SORTABLE.stream().sorted().toList());
            }
        }
        // the description is kept in the property named title
        Sort requested = Sort.by(pageable.getSort().stream()
                .map(order -> "description".equals(order.getProperty()) ? order.withProperty("title") : order)
                .toList());
        // Only when the sort does not name the id already: SQL Server refuses a column given twice in ORDER BY.
        Sort sort = requested.getOrderFor("rubricId") != null ? requested : requested.and(Sort.by("rubricId"));
        // a larger page is served as the largest one, the cap $search applies too
        int size = Math.min(pageable.getPageSize(), RubricSearchRequest.MAX_SIZE);
        return PageRequest.of(pageable.getPageNumber(), size, sort);
    }

    @Operation(summary = "Search rubrics (paged). Every filter is optional: status, dimension and owner keep the "
            + "versions matching any of their values (owner: the version's own owner, exactly with case ignored, as "
            + "$rubric-owners lists them), noOwner=true also keeps the versions without an owner, and search keeps "
            + "the versions whose rubric's id, or whose own owner, contains the text (the rubric's owner and descriptions "
            + "are not searched). All filters apply to the same version; a rubric is returned "
            + "with only the versions kept. Sortable by rubricId and updatedAt (the newest update among "
            + "the versions kept); default updatedAt,desc. The response also carries statusCounts: the number of "
            + "versions in each status across all rubrics, ignoring every filter")
    @PostMapping(value = "/$search", consumes = MediaType.APPLICATION_JSON_VALUE)
    public ResponseEntity<ApiResponse<RubricSearchPageDto>> searchRubrics(
            @RequestBody(required = false) String rawBody) {
        RubricSearchResult found = registry.search(parseSearchRequest(rawBody));
        PagedData<RubricSearchResultDto> page = PagedData.from(found.rubrics(), r -> RubricSearchResultDto.from(r,
                found.versions().getOrDefault(r.getRubricId(), List.of()), objectMapper));
        return ResponseEntity.ok(ApiResponse.ok("Rubrics fetched successfully",
                RubricSearchPageDto.of(page, found.statusCounts())));
    }

    // An empty body is a search for everything. The body is read with the strict mapper, so an unknown field is a 400
    // rather than a filter that is silently dropped.
    private RubricSearchRequest parseSearchRequest(String rawBody) {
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
    private void requireValidSearch(Object request) {
        var violations = validator.validate(request);
        if (!violations.isEmpty()) {
            throw new InvalidRubricRequestException(INVALID_SEARCH, violations.stream()
                    .map(RubricController::describe)
                    .sorted()
                    .toList());
        }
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

    @Operation(summary = "The owners rubrics have, in order, for a filter to offer")
    @GetMapping("/$owners")
    public ResponseEntity<ApiResponse<List<String>>> listOwners() {
        return ResponseEntity.ok(ApiResponse.ok("Rubric owners fetched successfully", registry.listOwners()));
    }

    @Operation(summary = "Every owner a rubric version has, once each whatever its case, in alphabetical order: the "
            + "values the owner filter of POST $search matches. Soft deleted versions and blank owners are left out; "
            + "versions without an owner are found with noOwner")
    @GetMapping("/$rubric-owners")
    public ResponseEntity<ApiResponse<List<String>>> listVersionOwners() {
        return ResponseEntity.ok(ApiResponse.ok("Rubric owners fetched successfully", registry.listVersionOwners()));
    }

    @Operation(summary = "Find rubric ids containing the search text, case ignored, each with the semver of every "
            + "version it has (any status), newest first. Paged by rubric id, in alphabetical order, as the rubric "
            + "list is: page is zero-based (default 0, at most " + PageParams.MAX_PAGE + "), size defaults to "
            + PageParams.DEFAULT_SIZE + " and is capped at " + PageParams.MAX_SIZE + ". Spaces around the text are "
            + "trimmed; it must then be " + RubricRegistryService.ID_SEARCH_MIN_LENGTH + " to "
            + RubricRegistryService.ID_SEARCH_MAX_LENGTH + " characters")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200", description = "One page of the "
                    + "rubrics found; empty content when none is, or when the page is past the last one"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "400", description = "search is "
                    + "missing, or is shorter than " + RubricRegistryService.ID_SEARCH_MIN_LENGTH + " or longer than "
                    + RubricRegistryService.ID_SEARCH_MAX_LENGTH + " characters once trimmed; or page is negative "
                    + "or more than " + PageParams.MAX_PAGE + ", or size is less than 1 (errors lists each one); or "
                    + "page or size is not a number")
    })
    @GetMapping("/$search-rubric-ids")
    public ResponseEntity<ApiResponse<PagedData<RubricIdVersionsDto>>> searchRubricIds(
            @RequestParam(required = false) String search,
            @RequestParam(required = false) Integer page,
            @RequestParam(required = false) Integer size) {
        PageParams paging = new PageParams(page, size);
        requireValidSearch(paging);
        return ResponseEntity.ok(ApiResponse.ok("Rubric ids fetched successfully",
                registry.searchRubricIds(search, paging)));
    }

    @Operation(summary = "How this service treats rubrics: the limits and values a definition must keep to, whether "
            + "publishing requires a dry run, and which rubric the reporting pipeline uses")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "304", description = "If-None-Match holds the ETag of the settings as they are now, so the caller's copy is current")
    })
    @GetMapping("/$settings")
    public ResponseEntity<ApiResponse<RubricSettingsDto>> getSettings(
            @RequestHeader(value = HttpHeaders.IF_NONE_MATCH, required = false) String ifNoneMatch) {
        // built once by the service: the ETag is the hash of the settings alone, so it moves only when a setting
        // does, not with the timestamp
        RubricSettingsService.Snapshot current = settings.snapshot();
        String etag = current.etag();
        if (etagMatches(ifNoneMatch, etag)) {
            return ResponseEntity.status(HttpStatus.NOT_MODIFIED).eTag(etag).build();
        }
        return ResponseEntity.ok().eTag(etag)
                .body(ApiResponse.ok("Rubric settings fetched successfully", current.settings()));
    }

    @Operation(summary = "The sample input rubric checks are tried against: a patient FHIR Bundle, returned as stored. "
            + "Loaded when the service starts, from link.rubric.sample-path when that is set, otherwise from the bundled "
            + "sample that link.rubric.sample-default names")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "304", description = "If-None-Match holds the ETag of the sample as it is now, so the caller's copy is current"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "503", description = "The sample could not be loaded, "
                    + "or it is larger than link.rubric.sample-max-bytes (10 MB unless set), in which case the detail gives its size and the limit")
    })
    @GetMapping("/$samples")
    public ResponseEntity<ApiResponse<RawValue>> getSamples(
            @RequestHeader(value = HttpHeaders.IF_NONE_MATCH, required = false) String ifNoneMatch) {
        RubricSampleService.Sample sample = samples.get();
        // the ETag is the hash of the sample text, worked out once when it was loaded
        String etag = "\"" + sample.sha256() + "\"";
        if (etagMatches(ifNoneMatch, etag)) {
            return ResponseEntity.status(HttpStatus.NOT_MODIFIED).eTag(etag).build();
        }
        // the stored text goes into the envelope as it is: not read into objects and written out again, which for
        // a large bundle would hold several copies of it and could change how its numbers are written
        return ResponseEntity.ok().eTag(etag)
                .body(ApiResponse.ok("Samples fetched successfully", new RawValue(sample.json())));
    }

    @Operation(summary = "Try checks without a rubric and return each check's result: against the FHIR resource in "
            + "bundle (the text of a JSON or YAML file) when it is sent, against the sample ($samples) otherwise. "
            + "The checks follow the rules of a rubric's checks and run exactly as in a rubric evaluation, category "
            + "override included, and are scored with scoringPolicy (required) as a dry run scores a rubric. "
            + "Nothing is saved and nothing counts as a dry run. Disabled checks are not run")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "400", description = "The body is not "
                    + "valid JSON or is larger than testChecksMaxPayloadBytes, there are no checks or more than "
                    + "maxChecks, a check, scoringPolicy or a weight breaks a rule, or bundle is not a FHIR resource "
                    + "that can be read (errors "
                    + "lists each one). Nothing is run"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "503", description = "No bundle was "
                    + "sent and the sample is not available, as GET $samples answers"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "500", description = "The sample is "
                    + "not FHIR that can be parsed, or another server failure")
    })
    @PostMapping(value = "/$test-checks", consumes = MediaType.APPLICATION_JSON_VALUE)
    public ResponseEntity<ApiResponse<CheckTestResultDto>> testChecks(
            @RequestBody String rawBody,
            @RequestHeader(value = "X-Correlation-Id", required = false) String correlationId) {
        requireWithinPayloadLimit(rawBody, testChecksMaxPayloadBytes);
        CheckTestRequestDto request = parseStrictly(rawBody, false, CheckTestRequestDto.class, "request", INVALID_CHECKS);
        // a body of just null reads as no request: it has no checks, which the checks' own rules refuse
        if (request != null) {
            requireWithinMaxChecks(request.getChecks(), INVALID_CHECKS);
            validateBean(request, INVALID_CHECKS);
        }
        return ResponseEntity.ok(ApiResponse.ok("Checks tested",
                checkTests.test(request != null ? request.getChecks() : null,
                        request != null ? request.getScoringPolicy() : null,
                        request != null ? request.getBundle() : null, correlationId)));
    }

    // True when the If-None-Match header names the current ETag: any of the tags it lists, as a strong or weak tag or
    // bare, or "*". The weak comparison is the one HTTP uses for a conditional read.
    static boolean etagMatches(String ifNoneMatch, String etag) {
        if (ifNoneMatch == null || ifNoneMatch.isBlank()) {
            return false;
        }
        if ("*".equals(ifNoneMatch.trim())) {
            return true;
        }
        String current = unquoteTag(etag);
        for (String tag : ifNoneMatch.split(",")) {
            if (unquoteTag(tag).equals(current)) {
                return true;
            }
        }
        return false;
    }

    private static String unquoteTag(String tag) {
        String t = tag.trim();
        if (t.startsWith("W/")) {
            t = t.substring(2);
        }
        if (t.length() >= 2 && t.startsWith("\"") && t.endsWith("\"")) {
            t = t.substring(1, t.length() - 1);
        }
        return t;
    }

    @Operation(summary = "Get a rubric with all its versions (each with status and per-version metadata)")
    @GetMapping("/{rubricId}")
    public ResponseEntity<ApiResponse<RubricDetailDto>> getRubric(@PathVariable String rubricId) {
        Rubric rubric = registry.getRubric(rubricId);
        // the rubric was just found, so its versions are read without checking that again, and the latest
        // published one is taken from them rather than read a second time
        List<RubricVersion> all = registry.versionSummaries(rubricId, null);
        String latest = RubricRegistryService.latestPublishedSemver(all).orElse(null);
        List<RubricVersionSummaryDto> versions = versionSummaries(all, checkCounts(all));
        return ResponseEntity.ok(ApiResponse.ok("Rubric fetched successfully",
                RubricDetailDto.from(rubric, latest, versions)));
    }

    @Operation(summary = "List versions for a rubric, optionally filtered by status")
    @GetMapping("/{rubricId}/versions")
    public ResponseEntity<ApiResponse<List<RubricVersionSummaryDto>>> listVersions(
            @PathVariable String rubricId,
            @RequestParam(required = false) RubricVersionStatus status) {
        List<RubricVersion> matching = registry.listVersions(rubricId, status);
        List<RubricVersionSummaryDto> versions = versionSummaries(matching, checkCounts(matching));
        return ResponseEntity.ok(ApiResponse.ok("Rubric versions fetched successfully", versions));
    }

    private Map<Long, Integer> checkCounts(List<RubricVersion> versions) {
        return registry.checkCounts(versions.stream().map(RubricVersion::getRubricVersionId).toList());
    }

    // a version absent from the counts has no checks
    private List<RubricVersionSummaryDto> versionSummaries(List<RubricVersion> versions, Map<Long, Integer> checkCounts) {
        return versions.stream()
                .map(v -> RubricVersionSummaryDto.from(v, objectMapper, checkCounts.getOrDefault(v.getRubricVersionId(), 0)))
                .toList();
    }

    @Operation(summary = "Get one version including its full definition and checks, and the semver and status of "
            + "every version of its rubric (rubricVersions, newest first)")
    @GetMapping("/{rubricId}/versions/{semver}")
    public ResponseEntity<ApiResponse<RubricVersionDetailDto>> getVersion(
            @PathVariable String rubricId,
            @PathVariable String semver) {
        RubricVersion version = registry.getVersion(rubricId, semver);
        RubricVersionDetailDto dto = RubricVersionDetailDto.from(version, registry.getRubric(version.getRubricId()),
                registry.listVersionKeys(version.getRubricId()), objectMapper);
        return ResponseEntity.ok(ApiResponse.ok("Rubric version fetched successfully", dto));
    }

    @Operation(summary = "Check an id and a semver being typed for a new version: whether each has the form a save "
            + "accepts, whether it is already taken (and the status of the version that has it), and the next free "
            + "version. A bad form is answered with valid=false, never a 400. Nothing is created, and the rubric does "
            + "not have to exist")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200")
    })
    @GetMapping("/{rubricId}/versions/{semver}/$validate-id-semver")
    public ResponseEntity<ApiResponse<RubricIdSemverCheckDto>> validateIdAndSemver(
            @PathVariable String rubricId,
            @PathVariable String semver) {
        return ResponseEntity.ok(ApiResponse.ok("Rubric id and version checked",
                registry.checkIdAndSemver(rubricId, semver)));
    }

    @Operation(summary = "A version's definition alone, as a file: YAML when the Accept header asks for it "
            + "(application/yaml), JSON otherwise. Either can be sent back to register or $validate as it is")
    @GetMapping("/{rubricId}/versions/{semver}/definition")
    public ResponseEntity<String> exportDefinition(
            @PathVariable String rubricId,
            @PathVariable String semver,
            @RequestHeader(value = HttpHeaders.ACCEPT, required = false) String accept) {
        RubricVersion version = registry.getVersion(rubricId, semver);
        if (version.getDefinitionJson() == null || version.getDefinitionJson().isBlank()) {
            // a row written before definitions were stored; there is nothing to export
            throw new RubricVersionNotFoundException(rubricId, version.getSemver());
        }
        boolean yaml = isYaml(accept);
        String body;
        try {
            JsonNode definition = StoredDefinitions.withDescription(objectMapper.readTree(version.getDefinitionJson()));
            body = yaml
                    ? yamlWriter.writeValueAsString(definition)
                    : objectMapper.writerWithDefaultPrettyPrinter().writeValueAsString(definition);
        } catch (JacksonException e) {
            throw new IllegalStateException("Stored definition of " + rubricId + " v" + version.getSemver()
                    + " could not be read", e);
        }
        String fileName = version.getRubricId() + "-" + version.getSemver() + (yaml ? ".yaml" : ".json");
        return ResponseEntity.ok()
                .contentType(yaml
                        ? new MediaType("application", "yaml", StandardCharsets.UTF_8)
                        : MediaType.APPLICATION_JSON)
                .header(HttpHeaders.CONTENT_DISPOSITION,
                        ContentDisposition.attachment().filename(fileName).build().toString())
                .body(body);
    }

    @Operation(summary = "Check a rubric definition without saving it. Runs the same rules as registering a version "
            + "and answers 200 with what it found: valid or not, every problem, the definition as JSON, and the "
            + "version already registered under its id and semver, if any. The payload may be JSON or YAML")
    @PostMapping(value = "/$validate",
            consumes = {MediaType.APPLICATION_JSON_VALUE, APPLICATION_YAML_VALUE, APPLICATION_X_YAML_VALUE, TEXT_YAML_VALUE})
    public ResponseEntity<ApiResponse<RubricValidationResultDto>> validateDefinition(
            @RequestBody String rawBody,
            @RequestHeader(value = HttpHeaders.CONTENT_TYPE, required = false) String contentType) {
        requireWithinPayloadLimit(rawBody, maxPayloadBytes);

        RubricVersionPayloadDto payload;
        try {
            payload = parsePayload(rawBody, isYaml(contentType));
        } catch (InvalidRubricDefinitionException e) {
            // well-formed, but with a key that is not part of the contract: nothing typed to show
            return validationResult(RubricValidationResultDto.builder().valid(false).errors(e.getErrors()).build());
        } catch (PayloadParseException e) {
            return validationResult(RubricValidationResultDto.builder().valid(false).errors(List.of(e.getMessage())).build());
        }

        RubricValidationResultDto.RubricValidationResultDtoBuilder result = RubricValidationResultDto.builder();
        try {
            validatePayload(payload);
            RubricRegistryService.DefinitionPreview preview = registry.preview(payload);
            result.valid(true).errors(List.of()).checksum(preview.checksum()).rubricExists(preview.rubricExists());
            describeExisting(result, preview.existing());
        } catch (InvalidRubricDefinitionException e) {
            result.valid(false).errors(e.getErrors()).rubricExists(registry.rubricExists(payload.getId()));
            describeExisting(result, registry.existingVersion(payload).orElse(null));
        }
        // the definition is returned whether it is valid or not: a caller that sent YAML needs it as JSON
        // to show what is wrong where
        return validationResult(result.definition(objectMapper.valueToTree(payload)).build());
    }

    private static void describeExisting(RubricValidationResultDto.RubricValidationResultDtoBuilder result,
                                         RubricVersion existing) {
        if (existing != null) {
            result.existingStatus(existing.getStatus()).existingChecksum(existing.getChecksum());
        }
    }

    private static ResponseEntity<ApiResponse<RubricValidationResultDto>> validationResult(RubricValidationResultDto result) {
        return ResponseEntity.ok(ApiResponse.ok(
                result.isValid() ? "Rubric definition is valid" : "Rubric definition is not valid", result));
    }

    @Operation(summary = "Register a rubric version (status = DRAFT). Re-registering a semver that is still a "
            + "DRAFT replaces its definition and checks in place; a PUBLISHED or RETIRED semver is immutable. "
            + "The payload may be submitted as JSON or YAML (Content-Type: application/yaml). "
            + "Optional preconditions: If-Match with the checksum of the draft last read refuses the save (412) "
            + "when the draft has since changed or been deleted; If-None-Match: * refuses it (412) when the "
            + "version already exists.")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200", description = "An existing DRAFT of this semver was replaced in place"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "201", description = "The version was created as a DRAFT"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "400"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "409", description = "This semver is already PUBLISHED or RETIRED and cannot be re-registered"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "412", description = "An If-Match or If-None-Match precondition did not hold")
    })
    @PostMapping(value = "/{rubricId}/versions",
            consumes = {MediaType.APPLICATION_JSON_VALUE, APPLICATION_YAML_VALUE, APPLICATION_X_YAML_VALUE, TEXT_YAML_VALUE})
    public ResponseEntity<ApiResponse<RubricVersionSummaryDto>> registerVersion(
            @PathVariable String rubricId,
            @RequestBody String rawBody,
            @RequestHeader(value = HttpHeaders.CONTENT_TYPE, required = false) String contentType,
            @RequestHeader(value = HttpHeaders.IF_MATCH, required = false) String ifMatch,
            @RequestHeader(value = HttpHeaders.IF_NONE_MATCH, required = false) String ifNoneMatch,
            Principal principal) {
        requireWithinPayloadLimit(rawBody, maxPayloadBytes);
        RubricVersionPayloadDto payload = parsePayload(rawBody, isYaml(contentType));
        validatePayload(payload);
        if (!rubricId.equals(payload.getId())) {
            throw new InvalidRubricDefinitionException("Rubric id mismatch",
                    List.of("id: body id '" + payload.getId() + "' does not match path id '" + rubricId + "'"));
        }
        RubricRegistryService.RegisteredVersion registered =
                registry.register(payload, actor(principal), precondition(ifMatch, ifNoneMatch));
        RubricVersion version = registered.version();
        // the rubric as this save left it, so the response shows the description and owner just sent; the service already
        // has it, so it is not read again
        RubricVersionSummaryDto dto = RubricVersionSummaryDto.from(version, registered.rubric(), objectMapper);
        // 201 only when the version was created; replacing a draft in place is an update 
        if (!registered.created()) {
            return ResponseEntity.ok(ApiResponse.ok("Rubric version draft replaced", dto));
        }
        // Build the Location from the persisted version's canonical semver rather than the raw payload,
        // so the header and body agree even when the input contains leading zeros.
        URI location = ServletUriComponentsBuilder.fromCurrentRequest()
                .path("/{semver}")
                .buildAndExpand(version.getSemver())
                .toUri();
        return ResponseEntity.created(location)
                .body(ApiResponse.created("Rubric version registered", dto));
    }

    // If-Match carries the checksum of the draft the caller read, as an entity tag ("abc", or W/"abc") or bare.
    // If-None-Match is only meaningful as "*": the caller is creating the version. "If-Match: *" asks for
    // nothing this endpoint can check, so it is no precondition.
    static RubricSavePrecondition precondition(String ifMatch, String ifNoneMatch) {
        String expected = null;
        if (ifMatch != null && !ifMatch.isBlank() && !"*".equals(ifMatch.trim())) {
            expected = ifMatch.trim();
            if (expected.startsWith("W/")) {
                expected = expected.substring(2);
            }
            if (expected.length() >= 2 && expected.startsWith("\"") && expected.endsWith("\"")) {
                expected = expected.substring(1, expected.length() - 1);
            }
        }
        boolean mustNotExist = ifNoneMatch != null && "*".equals(ifNoneMatch.trim());
        return new RubricSavePrecondition(expected, mustNotExist);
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

    private static boolean isYaml(String contentType) {
        if (contentType == null) return false;
        String normalized = contentType.toLowerCase(Locale.ROOT);
        return normalized.contains(APPLICATION_YAML_VALUE)
                || normalized.contains(APPLICATION_X_YAML_VALUE)
                || normalized.contains(TEXT_YAML_VALUE);
    }

    private RubricVersionPayloadDto parsePayload(String rawBody, boolean isYaml) {
        RubricVersionPayloadDto payload =
                parseStrictly(rawBody, isYaml, RubricVersionPayloadDto.class, "rubric payload", "Invalid rubric definition");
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

    // Manual binding (raw String body) bypasses @Valid, so run bean validation explicitly.
    private void validatePayload(RubricVersionPayloadDto payload) {
        requireWithinMaxChecks(payload.getChecks(), "Invalid rubric definition");
        validateBean(payload, "Invalid rubric definition");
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
                    .map(RubricController::describe)
                    .sorted()
                    .toList();
            throw new InvalidRubricDefinitionException(invalid, errors);
        }
    }

    @Operation(summary = "Promote a DRAFT to PUBLISHED (the only legal transition into PUBLISHED)")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "404"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "409", description = "Version is already published or retired, dry-run enforcement is enabled and no dry run has completed for this version, or the draft was saved again while it was being published")
    })
    @PostMapping("/{rubricId}/versions/{semver}/$publish")
    public ResponseEntity<ApiResponse<RubricVersionSummaryDto>> publish(
            @PathVariable String rubricId,
            @PathVariable String semver,
            Principal principal) {
        RubricVersion version = registry.publish(rubricId, semver, actor(principal));
        // with the rubric's current description and owner, as a save returns them
        return ResponseEntity.ok(ApiResponse.ok("Rubric version published",
                RubricVersionSummaryDto.from(version, registry.getRubric(version.getRubricId()), objectMapper)));
    }

    @Operation(summary = "Mark a PUBLISHED version RETIRED. A DRAFT cannot be retired: delete it instead")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "200"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "404"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "409", description = "Version is a draft or already retired, or it is the only published version of the rubric the reporting pipeline validates against (vaas.bridge.rubric-id, with vaas.bridge.enabled)")
    })
    @PostMapping("/{rubricId}/versions/{semver}/$retire")
    public ResponseEntity<ApiResponse<RubricVersionSummaryDto>> retire(
            @PathVariable String rubricId,
            @PathVariable String semver,
            Principal principal) {
        RubricVersion version = registry.retire(rubricId, semver, actor(principal));
        // with the rubric's current description and owner, as a save and a publish return them
        return ResponseEntity.ok(ApiResponse.ok("Rubric version retired",
                RubricVersionSummaryDto.from(version, registry.getRubric(version.getRubricId()), objectMapper)));
    }

    @Operation(summary = "Delete a version that is still a DRAFT. A PUBLISHED or RETIRED version cannot be deleted. "
            + "Deleting a rubric's only version removes the rubric. Optional precondition: If-Match with the "
            + "checksum of the draft last read refuses the delete (412) when the draft has been saved again since")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "204"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "404"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "409", description = "Version is PUBLISHED or RETIRED"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "412", description = "The If-Match precondition did not hold")
    })
    @DeleteMapping("/{rubricId}/versions/{semver}")
    public ResponseEntity<Void> deleteDraft(
            @PathVariable String rubricId,
            @PathVariable String semver,
            @RequestHeader(value = HttpHeaders.IF_MATCH, required = false) String ifMatch,
            Principal principal) {
        registry.deleteDraft(rubricId, semver, actor(principal), precondition(ifMatch, null).expectedChecksum());
        return ResponseEntity.noContent().build();
    }

    @Operation(summary = "Soft delete a version that is still a DRAFT. A PUBLISHED or RETIRED version cannot be "
            + "deleted. The version and its checks keep their rows, marked deleted with when and by whom, but are "
            + "hidden from every read from then on, and the semver can be saved again as a new version. A rubric "
            + "whose versions are all soft deleted is hidden until a new version is saved. Optional precondition: "
            + "If-Match with the checksum of the draft last read refuses the delete (412) when the draft has been "
            + "saved again since")
    @ApiResponses({
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "204"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "404", description = "No live version under that semver: it never existed or is already deleted"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "409", description = "Version is PUBLISHED or RETIRED"),
            @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "412", description = "The If-Match precondition did not hold")
    })
    @PostMapping("/{rubricId}/versions/{semver}/$delete")
    public ResponseEntity<Void> softDeleteDraft(
            @PathVariable String rubricId,
            @PathVariable String semver,
            @RequestHeader(value = HttpHeaders.IF_MATCH, required = false) String ifMatch,
            Principal principal) {
        registry.softDeleteDraft(rubricId, semver, actor(principal), precondition(ifMatch, null).expectedChecksum());
        return ResponseEntity.noContent().build();
    }

    @Operation(summary = "Lifecycle audit trail for a rubric")
    @GetMapping("/{rubricId}/events")
    public ResponseEntity<ApiResponse<List<RubricLifecycleEventDto>>> listEvents(@PathVariable String rubricId) {
        List<RubricLifecycleEventDto> events = registry.listLifecycleEvents(rubricId).stream()
                .map(RubricLifecycleEventDto::from)
                .toList();
        return ResponseEntity.ok(ApiResponse.ok("Lifecycle events fetched successfully", events));
    }

    private String actor(Principal principal) {
        return principal != null ? principal.getName() : "anonymous";
    }
}
