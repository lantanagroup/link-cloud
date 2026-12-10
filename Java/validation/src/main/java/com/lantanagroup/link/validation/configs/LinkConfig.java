package com.lantanagroup.link.validation.configs;

import com.lantanagroup.link.shared.auth.JwtService;
import com.lantanagroup.link.shared.services.ReportClient;
import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import lombok.Getter;
import lombok.Setter;
import org.springframework.boot.context.properties.ConfigurationProperties;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.web.client.RestClient;

import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicInteger;

@Configuration
@ConfigurationProperties("link")
public class LinkConfig {
    @Bean
    @ConfigurationProperties("link.report")
    public ReportClient reportClient(JwtService jwtService, RestClient restClient) {
        return new ReportClient(jwtService, restClient);
    }

    @Bean
    public ReportRetentionGuard reportRetentionGuard(ReportClient reportClient) {
        return new ReportRetentionGuard(reportClient);
    }

    /**
     * The root URL of the Link terminology service.
     */
    @Getter @Setter
    private String terminologyServiceUrl;

    /**
     * The root URL of a FHIR terminology service; to use in place of the Link terminology service.
     */
    @Getter @Setter
    private String fhirTerminologyServiceUrl;

    @Getter @Setter
    private List<String> whiteListCodeSystemRegex = new ArrayList<>();

    @Getter @Setter
    private List<String> whiteListValueSetRegex = new ArrayList<>();

    /**
     * Configured validation-result rules whose matches should be dropped before categorization,
     * persistence, and downstream validity calculations.
     */
    @Getter @Setter
    private List<ValidationResultIgnoreRuleConfig> validationResultIgnoreRules = new ArrayList<>();

    /**
     * Resource types the legacy (HAPI) validator leaves out of a patient bundle, matched ignoring case; empty validates
     * every entry. Typically {@code MeasureReport}: validating it costs more than the rest of the patient and its
     * findings aren't used. Findings still name each entry's position in the bundle as submitted. The rubric engine
     * isn't affected; its checks choose the resources they apply to.
     */
    @Getter @Setter
    private List<String> validationExcludedResourceTypes = new ArrayList<>();

    /**
     * How many bundle entries HAPI validates at once. Passed to
     * {@code FhirValidator.setExecutorService} with concurrent bundle validation enabled,
     * so only this many InstanceValidator runs are in flight.
     */
    @Getter @Setter
    private int bundleValidationParallelism = 4;

    @Bean(name = "bundleValidationExecutor", destroyMethod = "shutdown")
    public ExecutorService bundleValidationExecutor() {
        int parallelism = Math.max(1, bundleValidationParallelism);
        AtomicInteger threadIndex = new AtomicInteger();
        return Executors.newFixedThreadPool(parallelism, runnable ->
                new Thread(runnable, "hapi-bundle-validation-" + threadIndex.incrementAndGet()));
    }
}
