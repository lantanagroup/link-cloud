package com.lantanagroup.link.measureeval.controllers;

import ca.uhn.fhir.context.FhirContext;
import ch.qos.logback.classic.Logger;
import ch.qos.logback.classic.spi.ILoggingEvent;
import ch.qos.logback.core.read.ListAppender;
import com.azure.security.keyvault.secrets.SecretClient;
import com.jayway.jsonpath.JsonPath;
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
import com.lantanagroup.link.shared.auth.JwtAuthenticationFilter;
import com.lantanagroup.link.shared.auth.JwtService;
import com.lantanagroup.link.shared.config.AuthenticationConfig;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.http.ApiExceptionHandler;
import com.lantanagroup.link.shared.http.ApiProblems;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.Arguments;
import org.junit.jupiter.params.provider.MethodSource;
import org.slf4j.LoggerFactory;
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
import org.springframework.test.web.servlet.setup.StandaloneMockMvcBuilder;
import org.springframework.web.servlet.HandlerExceptionResolver;
import org.springframework.web.server.ResponseStatusException;

import java.util.Optional;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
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
        mvc = mvcBuilder().build();
    }

    private StandaloneMockMvcBuilder mvcBuilder() {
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
                mock(PatientStatusBundler.class), mock(com.lantanagroup.link.shared.services.ReportRetentionGuard.class));
        var fhirModule = new JacksonConfig().fhirModule(FhirContext.forR4Cached());
        var mapper = new LinkConfig().objectMapper(Jackson2ObjectMapperBuilder.json().modulesToInstall(fhirModule));
        var conversion = new DefaultFormattingConversionService();
        new WebMvcConfig(new DebugSectionsConverter()).addFormatters(conversion);
        return MockMvcBuilders.standaloneSetup(measures, patients)
                .setCustomArgumentResolvers(new AuthenticationPrincipalArgumentResolver())
                .setMessageConverters(new MappingJackson2HttpMessageConverter(mapper))
                .setConversionService(conversion)
                .setControllerAdvice(new ExceptionHandlers());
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
    void keyVaultFailureReturnsRedactedProblemDetailsAndLogsItsCause() throws Exception {
        var vault = mock(SecretClient.class);
        var cause = new IllegalStateException("Vault unavailable\nConnection refused");
        when(vault.getSecret(JwtService.Link_Bearer_Key))
                .thenThrow(new RuntimeException("Signing-key lookup failed", cause));
        var config = new AuthenticationConfig();
        var filter = new JwtAuthenticationFilter(config, new JwtService(config),
                (request, response, handler, exception) -> mvc.getDispatcherServlet().getWebApplicationContext()
                        .getBean("handlerExceptionResolver", HandlerExceptionResolver.class)
                        .resolveException(request, response, handler, exception), Optional.of(vault));
        mvc = mvcBuilder().addFilters(filter).build();

        var logger = (Logger) LoggerFactory.getLogger(ApiExceptionHandler.class);
        var logs = new ListAppender<ILoggingEvent>();
        logs.start();
        logger.addAppender(logs);
        try {
            var response = mvc.perform(get(MEASURES + "/missing").header(HttpHeaders.AUTHORIZATION, "Bearer test-token"))
                    .andExpect(status().isInternalServerError())
                    .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                    .andExpect(jsonPath("$.detail").value(ApiProblems.SERVER_ERROR_DETAIL))
                    .andExpect(jsonPath("$.traceId").isNotEmpty())
                    .andReturn().getResponse().getContentAsString();

            String traceId = JsonPath.read(response, "$.traceId");
            assertThat(response).doesNotContain("Signing-key lookup failed", "Vault unavailable");
            assertThat(logs.list).singleElement().satisfies(event -> {
                assertThat(event.getFormattedMessage()).isEqualTo("Unhandled API exception (traceId=" + traceId + ")");
                var throwable = event.getThrowableProxy();
                assertThat(throwable).isNotNull();
                assertThat(throwable.getMessage()).isEqualTo("Signing-key lookup failed");
                assertThat(throwable.getCause().getClassName()).isEqualTo(IllegalStateException.class.getName());
                assertThat(throwable.getCause().getMessage()).isEqualTo(cause.getMessage());
                assertThat(throwable.getStackTraceElementProxyArray()).anySatisfy(frame -> {
                    assertThat(frame.getStackTraceElement().getClassName()).isEqualTo(JwtAuthenticationFilter.class.getName());
                    assertThat(frame.getStackTraceElement().getMethodName()).isEqualTo("authenticate");
                });
            });
        } finally {
            logger.detachAppender(logs);
            logs.stop();
        }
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
