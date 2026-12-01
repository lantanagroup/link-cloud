package com.lantanagroup.link.measureeval.controllers;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.measureeval.configs.JacksonConfig;
import com.lantanagroup.link.measureeval.configs.LinkConfig;
import com.lantanagroup.link.measureeval.configs.WebMvcConfig;
import com.lantanagroup.link.measureeval.converters.DebugSectionsConverter;
import com.lantanagroup.link.measureeval.repositories.MeasureDefinitionRepository;
import com.lantanagroup.link.measureeval.repositories.PatientReportingEvaluationStatusRepository;
import com.lantanagroup.link.measureeval.services.MeasureDefinitionBundleValidator;
import com.lantanagroup.link.measureeval.services.MeasureEvaluatorCache;
import com.lantanagroup.link.measureeval.services.MeasureValidationService;
import com.lantanagroup.link.measureeval.services.PatientStatusBundler;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.http.ApiProblems;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.Arguments;
import org.junit.jupiter.params.provider.MethodSource;
import org.springframework.format.support.DefaultFormattingConversionService;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.http.MediaType;
import org.springframework.http.converter.json.Jackson2ObjectMapperBuilder;
import org.springframework.http.converter.json.MappingJackson2HttpMessageConverter;
import org.springframework.security.web.method.annotation.AuthenticationPrincipalArgumentResolver;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.RequestBuilder;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.web.server.ResponseStatusException;

import java.util.stream.Stream;

import static org.hamcrest.Matchers.containsString;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.doThrow;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.delete;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.put;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.header;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

class MeasureEvalProblemDetailsTest {
    private static final String MEASURES = "/api/measureeval/measure-definition";
    private static final String BUNDLE = "{\"resourceType\":\"Bundle\",\"id\":\"example\",\"type\":\"collection\"}";
    private MockMvc mvc;

    @BeforeEach
    void setUp() {
        var repository = mock(MeasureDefinitionRepository.class);
        var validator = mock(MeasureDefinitionBundleValidator.class);
        var validationService = mock(MeasureValidationService.class);
        doThrow(new ValidationException("A library is required")).when(validator).validate(any());
        when(validationService.getRelatedArtifacts("missing"))
                .thenThrow(new ResponseStatusException(HttpStatus.NOT_FOUND, "Measure definition not found"));
        when(repository.findById("broken")).thenThrow(new IllegalStateException("Internal information"));
        var measures = new MeasureDefinitionController(repository, validator,
                mock(MeasureEvaluatorCache.class), validationService);
        var patients = new PatientController(mock(PatientReportingEvaluationStatusRepository.class),
                mock(PatientStatusBundler.class));
        var fhirModule = new JacksonConfig().fhirModule(FhirContext.forR4Cached());
        var mapper = new LinkConfig().objectMapper(Jackson2ObjectMapperBuilder.json().modulesToInstall(fhirModule));
        var conversion = new DefaultFormattingConversionService();
        new WebMvcConfig(new DebugSectionsConverter()).addFormatters(conversion);
        mvc = MockMvcBuilders.standaloneSetup(measures, patients)
                .setCustomArgumentResolvers(new AuthenticationPrincipalArgumentResolver())
                .setMessageConverters(new MappingJackson2HttpMessageConverter(mapper))
                .setConversionService(conversion)
                .setControllerAdvice(new ExceptionHandlers())
                .build();
    }

    static Stream<Arguments> inventoryRoutes() {
        return Stream.of(
                Arguments.of(put(MEASURES).contentType(MediaType.APPLICATION_JSON)
                        .content(BUNDLE), 400),
                Arguments.of(get(MEASURES + "/missing"), 404),
                Arguments.of(post(MEASURES + "/missing/$evaluate").contentType(MediaType.APPLICATION_JSON)
                        .content("{\"resourceType\":\"Parameters\"}"), 404),
                Arguments.of(get(MEASURES + "/missing/relatedArtifact"), 404),
                Arguments.of(get(MEASURES + "/missing/library/$cql").accept(MediaType.TEXT_PLAIN), 404),
                Arguments.of(get("/api/measureeval/patient/facility/report/patient"), 404));
    }

    @ParameterizedTest
    @MethodSource("inventoryRoutes")
    void inventoryRouteReturnsProblemDetails(RequestBuilder request, int expectedStatus) throws Exception {
        mvc.perform(request)
                .andExpect(status().is(expectedStatus))
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(expectedStatus))
                .andExpect(jsonPath("$.title").isNotEmpty())
                .andExpect(jsonPath("$.traceId").isNotEmpty());
    }

    @Test
    void preservesValidationErrors() throws Exception {
        mvc.perform(put(MEASURES).contentType(MediaType.APPLICATION_JSON).content(BUNDLE))
                .andExpect(jsonPath("$.errors[0]").value("A library is required"));
    }

    @Test
    void unexpectedFailureReturnsRedactedProblemDetails() throws Exception {
        mvc.perform(get(MEASURES + "/broken").accept(MediaType.TEXT_HTML))
                .andExpect(status().isInternalServerError())
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(500))
                .andExpect(jsonPath("$.detail").value(ApiProblems.SERVER_ERROR_DETAIL))
                .andExpect(jsonPath("$.traceId").isNotEmpty());
    }

    @Test
    void routingErrorsReturnProblemDetailsAndPreserveAllowHeader() throws Exception {
        mvc.perform(get("/api/measureeval/unknown").accept(MediaType.TEXT_HTML))
                .andExpect(status().isNotFound())
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(404));

        mvc.perform(delete(MEASURES))
                .andExpect(status().isMethodNotAllowed())
                .andExpect(header().string(HttpHeaders.ALLOW, containsString("GET")))
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(405));
    }
}
