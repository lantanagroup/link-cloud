package com.lantanagroup.link.validation.controllers;

import ca.uhn.fhir.context.FhirContext;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.node.ArrayNode;
import com.fasterxml.jackson.databind.node.ObjectNode;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import com.lantanagroup.link.validation.configs.PipelineRubricConfig;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.services.ApplicableContextValidator;
import com.lantanagroup.link.validation.services.RubricDefinitionValidator;
import com.lantanagroup.link.validation.services.RubricLifecycleService;
import com.lantanagroup.link.validation.services.RubricQueryService;
import com.lantanagroup.link.validation.services.RubricRegistryService;
import com.lantanagroup.link.validation.services.RubricSampleService;
import com.lantanagroup.link.validation.services.ScoringPolicyValidator;
import com.lantanagroup.link.validation.services.execution.executors.CustomCheckExecutor;
import jakarta.persistence.EntityManager;
import jakarta.validation.Validator;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.MethodSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Import;
import org.springframework.core.io.ClassPathResource;
import org.springframework.http.MediaType;
import org.springframework.http.converter.StringHttpMessageConverter;
import org.springframework.http.converter.json.Jackson2ObjectMapperBuilder;
import org.springframework.http.converter.json.MappingJackson2HttpMessageConverter;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.validation.beanvalidation.LocalValidatorFactoryBean;

import java.nio.charset.StandardCharsets;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.Mockito.mock;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;

/**
 * Shared fixture for the search and get-version sample-data tests: the real controller, the real registry service and the real
 * repositories on H2, loaded with the 17 sample rubrics (saved through the real save endpoint) and a few more
 * versions derived from them, so that every status, dimension, owner, special-character and multi-version case the
 * contract describes is present.
 */
abstract class RubricSampleDataTestBase {

    @TestConfiguration
    static class Config {
        /** Hibernate resolves MatcherConverter from the context when it scans every entity. */
        @Bean
        ObjectMapper objectMapper() {
            return new ObjectMapper();
        }
    }

    static final String BASE = "/api/validation/rubrics";
    static final MediaType YAML = MediaType.parseMediaType("application/yaml");
    static final FhirContext FHIR_CONTEXT = FhirContext.forR4();
    static final YAMLMapper YAML_MAPPER = new YAMLMapper();
    static final ObjectMapper JSON = new ObjectMapper();

    @Autowired
    RubricRepository rubricRepository;
    @Autowired
    RubricVersionRepository versionRepository;
    @Autowired
    RubricCheckRepository checkRepository;
    @Autowired
    RubricLifecycleEventRepository eventRepository;
    @Autowired
    EntityManager em;

    MockMvc mvc;
    RubricRegistryService registry;
    RubricLifecycleService lifecycle;
    RubricQueryService queries;
    // the dry-run gate on publish, off (the code default; application.yml turns it on); a test turns it on with setRequiredForPublish(true)
    RubricDryRunConfig dryRunConfig;
    // the rubric the pipeline validates against; a test names one and enables it to see retire refuse its last version
    PipelineRubricConfig pipelineConfig;

    /** file name -> YAML text, and the parsed tree, for every sample. */
    static final Map<String, String> SAMPLE_TEXT = new LinkedHashMap<>();
    static final Map<String, ObjectNode> SAMPLE_TREE = new LinkedHashMap<>();

    // ids of the 17 samples, in the order they are saved
    static final List<String> SAMPLE_IDS = new ArrayList<>();

    static {
        try {
            var resolver = new org.springframework.core.io.support.PathMatchingResourcePatternResolver();
            var resources = resolver.getResources("classpath:sample_rubrics/*.yaml");
            java.util.Arrays.sort(resources, Comparator.comparing(r -> r.getFilename()));
            for (var r : resources) {
                // samples written before the description was called title are read as they would be sent now
                String text = new String(r.getInputStream().readAllBytes(), StandardCharsets.UTF_8)
                        .replaceFirst("(?m)^title:", "description:");
                ObjectNode tree = (ObjectNode) YAML_MAPPER.readTree(text);
                SAMPLE_TEXT.put(r.getFilename(), text);
                SAMPLE_TREE.put(tree.get("id").asText(), tree);
                SAMPLE_IDS.add(tree.get("id").asText());
            }
        } catch (Exception e) {
            throw new ExceptionInInitializerError(e);
        }
    }

    // ---- ids of the rubrics derived on top of the samples -------------------------------------------------------
    static final String CONDITION = "ach-monthly-condition-comprehensive";
    static final String ENCOUNTER = "ach-monthly-encounter-comprehensive";
    static final String VITALS = "ach-monthly-observation-vitals-comprehensive";
    static final String DEVICE = "ach-monthly-device-comprehensive";
    static final String CONTRACT_EXAMPLE = "vitals-check";
    static final String SPLIT_DIMS = "split-dims";
    static final String CURRENCY_ONLY = "currency-only";
    static final String SPECIAL = "special-chars-rubric";
    static final String PLAIN_HUNDRED = "plain-hundred-rubric";
    static final String SEMVER_ORDER = "semver-order";
    static final String UNTITLED = "untitled-rubric";
    static final String TIE_A = "tie-a";
    static final String TIE_B = "tie-b";
    static final String UNICODE = "unicode-rubric";

    static final List<String> SYNTHETIC_IDS = List.of(CONTRACT_EXAMPLE, SPLIT_DIMS, CURRENCY_ONLY, SPECIAL,
            PLAIN_HUNDRED, SEMVER_ORDER, UNTITLED, TIE_A, TIE_B, UNICODE);

    static final int TOTAL_RUBRICS = 17 + SYNTHETIC_IDS.size();

    @BeforeEach
    void setUp() throws Exception {
        // the same settings as application.yml: Boot writes ISO dates, and the service reads enums and property names
        // without regard to case
        ObjectMapper mapper = Jackson2ObjectMapperBuilder.json()
                .featuresToEnable(com.fasterxml.jackson.databind.MapperFeature.ACCEPT_CASE_INSENSITIVE_ENUMS,
                        com.fasterxml.jackson.databind.MapperFeature.ACCEPT_CASE_INSENSITIVE_PROPERTIES)
                .featuresToDisable(com.fasterxml.jackson.databind.SerializationFeature.WRITE_DATES_AS_TIMESTAMPS)
                .build();
        RubricDefinitionValidator definitionValidator = new RubricDefinitionValidator(
                mock(CustomCheckExecutor.class), FHIR_CONTEXT.newFhirPath(), new ScoringPolicyValidator(),
                new ApplicableContextValidator(FHIR_CONTEXT), 200);
        dryRunConfig = new RubricDryRunConfig();
        pipelineConfig = new PipelineRubricConfig();
        registry = new RubricRegistryService(rubricRepository, versionRepository, checkRepository, eventRepository,
                definitionValidator, mapper, mock(RubricCacheService.class));
        lifecycle = new RubricLifecycleService(rubricRepository, versionRepository, checkRepository, eventRepository,
                dryRunConfig, mock(RubricCacheService.class), pipelineConfig);
        queries = new RubricQueryService(rubricRepository, versionRepository, checkRepository, eventRepository);
        LocalValidatorFactoryBean validator = new LocalValidatorFactoryBean();
        validator.afterPropertiesSet();
        RubricController controller = new RubricController(registry, lifecycle, queries, null, null, null,
                new RubricRequestReader(mapper, (Validator) validator, 262144, RubricSampleService.DEFAULT_MAX_BYTES, 200),
                mapper);
        mvc = MockMvcBuilders.standaloneSetup(controller)
                .setControllerAdvice(new GlobalExceptionHandler())
                .setMessageConverters(new StringHttpMessageConverter(StandardCharsets.UTF_8),
                        new MappingJackson2HttpMessageConverter(mapper))
                .build();
        seed();
    }

    // ================================================================================================================
    // data
    // ================================================================================================================

    // A draft retired as the registry once allowed: retire now refuses a draft, but versions retired that way are
    // still stored, so the data keeps one. The row and its event are written as that retire wrote them.
    void retireDraftAsBefore(String rubricId, String semver, String actor) {
        RubricVersion draft = versionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, semver).orElseThrow();
        draft.setStatus(RubricVersionStatus.RETIRED);
        draft.setRetiredAt(OffsetDateTime.now());
        draft.setRetiredBy(actor);
        versionRepository.saveAndFlush(draft);
        eventRepository.save(RubricLifecycleEvent.builder().rubricId(rubricId).semver(semver)
                .action(RubricLifecycleAction.RETIRED).actor(actor).checksum(draft.getChecksum()).build());
    }

    void seed() throws Exception {
        // the 17 samples, exactly as the files are, through the real save endpoint
        for (var e : SAMPLE_TEXT.entrySet()) {
            save(SAMPLE_TREE.get(idOf(e.getValue())).get("id").asText(), e.getValue(), YAML, "loader");
        }

        // condition: 1.0.0 PUBLISHED, 1.1.0 abandoned draft (RETIRED from DRAFT, as drafts were retired before only
        // published versions could be)
        lifecycle.publish(CONDITION, "1.0.0", "publisher");
        save(CONDITION, json(variant(SAMPLE_TREE.get(CONDITION), "1.1.0", "Condition next", "team-b", null)),
                MediaType.APPLICATION_JSON, "loader");
        retireDraftAsBefore(CONDITION, "1.1.0", "retirer");

        // encounter: its only version PUBLISHED
        lifecycle.publish(ENCOUNTER, "1.1.0", "publisher");

        // vitals: 2.0.0 PUBLISHED, 1.0.0 PUBLISHED then RETIRED, 2.1.0 DRAFT limited to CONFORMANCE
        lifecycle.publish(VITALS, "2.0.0", "publisher");
        save(VITALS, json(variant(SAMPLE_TREE.get(VITALS), "1.0.0", "Vitals Legacy", "team-a", null)),
                MediaType.APPLICATION_JSON, "loader");
        lifecycle.publish(VITALS, "1.0.0", "publisher");
        lifecycle.retire(VITALS, "1.0.0", "retirer");
        save(VITALS, json(variant(SAMPLE_TREE.get(VITALS), "2.1.0", "Vitals Next", "Team C", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");

        // the contract's own example: rubric owner "Team A" (the last version saved), 2.0.0 a DRAFT of "Team B"
        save(CONTRACT_EXAMPLE, json(synthetic(CONTRACT_EXAMPLE, "2.0.0", "Vitals Check", "Team B", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");
        save(CONTRACT_EXAMPLE, json(synthetic(CONTRACT_EXAMPLE, "1.0.0", "Vitals Check", "Team A", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");
        lifecycle.publish(CONTRACT_EXAMPLE, "1.0.0", "publisher");

        // the contract's AND-on-the-same-version example: PUBLISHED declares TERMINOLOGY, the DRAFT declares CONFORMANCE
        save(SPLIT_DIMS, json(synthetic(SPLIT_DIMS, "1.0.0", "Split Dims", "split-owner", "TERMINOLOGY")),
                MediaType.APPLICATION_JSON, "loader");
        lifecycle.publish(SPLIT_DIMS, "1.0.0", "publisher");
        save(SPLIT_DIMS, json(synthetic(SPLIT_DIMS, "1.1.0", "Split Dims", "split-owner", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");

        save(CURRENCY_ONLY, json(synthetic(CURRENCY_ONLY, "1.0.0", "Currency Only", "cur-owner", "CURRENCY")),
                MediaType.APPLICATION_JSON, "loader");

        save(SPECIAL, json(synthetic(SPECIAL, "1.0.0", "100% Coverage_Test", "O'Brien & Co 100% Coverage_Test", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");
        save(PLAIN_HUNDRED, json(synthetic(PLAIN_HUNDRED, "1.0.0", "100X CoverageXTest", "plain-owner 100X CoverageXTest", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");

        for (String semver : List.of("1.9.0", "2.0.0", "1.2.0", "1.10.0")) {
            save(SEMVER_ORDER, json(synthetic(SEMVER_ORDER, semver, "Semver Order", "order-owner", "CONFORMANCE")),
                    MediaType.APPLICATION_JSON, "loader");
        }

        ObjectNode untitled = synthetic(UNTITLED, "1.0.0", null, null, "CONFORMANCE");
        save(UNTITLED, json(untitled), MediaType.APPLICATION_JSON, "loader");

        save(TIE_A, json(synthetic(TIE_A, "1.0.0", "Same Title", "tie-owner", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");
        save(TIE_B, json(synthetic(TIE_B, "1.0.0", "Same Title", "tie-owner", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");

        save(UNICODE, json(synthetic(UNICODE, "1.0.0", "Évaluation — 日本語", "Zoë Évaluation — 日本語", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");

        em.flush();
        em.clear();
    }

    static String idOf(String yamlText) throws Exception {
        return YAML_MAPPER.readTree(yamlText).get("id").asText();
    }

    static String json(JsonNode node) throws Exception {
        return JSON.writeValueAsString(node);
    }

    /** A copy of a sample with another semver / title / owner, optionally keeping only one dimension. */
    static ObjectNode variant(ObjectNode base, String semver, String title, String owner, String onlyDimension) {
        ObjectNode copy = base.deepCopy();
        copy.put("semver", semver);
        copy.put("description", title);
        copy.put("owner", owner);
        if (onlyDimension != null) {
            copy.putArray("dimensions").add(onlyDimension);
            ArrayNode kept = JSON.createArrayNode();
            copy.withArray("checks").forEach(c -> {
                if (onlyDimension.equals(c.get("dimension").asText())) {
                    kept.add(c);
                }
            });
            copy.set("checks", kept);
        }
        return copy;
    }

    /** A minimal valid rubric: one FHIRPath check in the given dimension. */
    static ObjectNode synthetic(String id, String semver, String title, String owner, String dimension) {
        ObjectNode n = JSON.createObjectNode();
        n.put("id", id);
        n.put("semver", semver);
        if (title != null) n.put("description", title);
        if (owner != null) n.put("owner", owner);
        n.putArray("dimensions").add(dimension);
        n.putObject("scoringPolicy").put("type", "piqi-dimension-status").put("rollup", "worst-of");
        ObjectNode check = n.putArray("checks").addObject();
        check.put("id", "chk1");
        check.put("type", "FHIRPATH");
        check.put("dimension", dimension);
        check.put("severityOverride", "ERROR");
        check.put("ordinal", 0);
        check.put("enabled", true);
        check.putObject("parameters").put("expression", "Patient.id.exists()");
        return n;
    }

    // ================================================================================================================
    // calls
    // ================================================================================================================

    void save(String rubricId, String body, MediaType type, String actor) throws Exception {
        MvcResult r = mvc.perform(post(BASE + "/" + rubricId + "/versions").contentType(type).content(body)
                .principal(() -> actor)).andReturn();
        // 201 when the save created the version, 200 when it replaced a draft already there
        assertThat(r.getResponse().getStatus())
                .as("saving %s: %s", rubricId, r.getResponse().getContentAsString())
                .isIn(200, 201);
    }

    MvcResult searchRaw(String body) throws Exception {
        var req = post(BASE + "/$search").contentType(MediaType.APPLICATION_JSON);
        if (body != null) req.content(body);
        return mvc.perform(req).andReturn();
    }

    JsonNode searchOk(String body) throws Exception {
        MvcResult r = searchRaw(body);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        JsonNode envelope = JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
        assertThat(envelope.get("message").asText()).isEqualTo("Rubrics fetched successfully");
        return envelope.get("data");
    }

    JsonNode search400(String body) throws Exception {
        MvcResult r = searchRaw(body);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(400);
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
    }

    MvcResult getVersionRaw(String rubricId, String semver) throws Exception {
        return mvc.perform(get(BASE + "/" + rubricId + "/versions/" + semver)).andReturn();
    }

    JsonNode getVersionOk(String rubricId, String semver) throws Exception {
        MvcResult r = getVersionRaw(rubricId, semver);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        JsonNode envelope = JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
        assertThat(envelope.get("message").asText()).isEqualTo("Rubric version fetched successfully");
        return envelope.get("data");
    }

    static List<String> ids(JsonNode data) {
        List<String> out = new ArrayList<>();
        data.get("content").forEach(c -> out.add(c.get("rubricId").asText()));
        return out;
    }

    static JsonNode rubric(JsonNode data, String id) {
        for (JsonNode c : data.get("content")) {
            if (c.get("rubricId").asText().equals(id)) return c;
        }
        throw new AssertionError("rubric " + id + " is not in " + ids(data));
    }

    /** "semver:STATUS" of each listed version, in the order returned. */
    static List<String> versions(JsonNode data, String id) {
        List<String> out = new ArrayList<>();
        rubric(data, id).get("versions").forEach(v -> out.add(v.get("semver").asText() + ":" + v.get("status").asText()));
        return out;
    }

    /** Every rubric id the search matches, whatever the page size. */
    List<String> allIds(String filterBodyWithoutPaging) throws Exception {
        List<String> out = new ArrayList<>();
        for (int page = 0; ; page++) {
            JsonNode data = searchOk(filterBodyWithoutPaging.replaceFirst("\\}\\s*$",
                    (filterBodyWithoutPaging.trim().equals("{}") ? "" : ",") + "\"page\":" + page + ",\"size\":100}"));
            out.addAll(ids(data));
            if (page + 1 >= data.get("totalPages").asInt()) return out;
        }
    }

    void setUpdatedAt(String rubricId, String semver, String isoInstant) {
        em.flush();
        em.createNativeQuery("update rubric_version set updated_at = ?1 where rubric_id = ?2 and semver = ?3")
                .setParameter(1, OffsetDateTime.parse(isoInstant)).setParameter(2, rubricId).setParameter(3, semver)
                .executeUpdate();
        em.clear();
    }

}
