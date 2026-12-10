package com.lantanagroup.link.measureeval.configs;

import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.springframework.boot.context.properties.EnableConfigurationProperties;
import org.springframework.boot.test.context.ConfigDataApplicationContextInitializer;
import org.springframework.boot.test.context.runner.ApplicationContextRunner;
import org.springframework.context.annotation.Configuration;

import java.time.Duration;

import static org.assertj.core.api.Assertions.assertThat;

class RetentionSettingsTest {
    private static final RetentionSettings DEFAULTS =
            new RetentionSettings(500, 100, 10, Duration.ofSeconds(30));

    @Configuration
    @EnableConfigurationProperties(RetentionSettings.class)
    static class Config {
    }

    private final ApplicationContextRunner context = new ApplicationContextRunner().withUserConfiguration(Config.class);

    @Test
    void withNothingConfigured_hasDefaults() {
        context.run(started -> assertThat(started.getBean(RetentionSettings.class)).isEqualTo(DEFAULTS));
    }

    @Test
    void applicationYml_statesTheSameDefaults() {
        context.withInitializer(new ConfigDataApplicationContextInitializer())
                .run(started -> assertThat(started.getBean(RetentionSettings.class)).isEqualTo(DEFAULTS));
    }

    @ParameterizedTest
    @CsvSource({
            "delete-batch-size, 0",
            "delete-batch-size, 5001",
            "correlation-page-size, 0",
            "throttle-max-attempts, 0",
            "throttle-max-backoff, PT0S"})
    void valueOutOfRange_stopsTheServiceFromStarting(String key, String value) {
        context.withPropertyValues("link.retention." + key + "=" + value)
                .run(failed -> assertThat(failed).getFailure()
                        .hasStackTraceContaining("link.retention." + key + " must be"));
    }
}
