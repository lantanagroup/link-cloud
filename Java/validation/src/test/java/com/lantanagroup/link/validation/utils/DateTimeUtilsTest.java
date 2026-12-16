package com.lantanagroup.link.validation.utils;

import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.config.YamlPropertiesFactoryBean;
import org.springframework.core.io.ClassPathResource;

import java.time.Duration;
import java.time.OffsetDateTime;
import java.time.ZoneOffset;
import java.util.Properties;
import java.util.TimeZone;

import static org.assertj.core.api.Assertions.assertThat;

class DateTimeUtilsTest {

    @Test
    void keepsNoMoreThanMicroseconds() {
        for (int i = 0; i < 1000; i++) {
            assertThat(DateTimeUtils.now().getNano() % 1000).isZero();
        }
    }

    @Test
    void isTheCurrentTime() {
        OffsetDateTime before = OffsetDateTime.now();
        OffsetDateTime stamped = DateTimeUtils.now();
        OffsetDateTime after = OffsetDateTime.now();
        // cut down, never rounded up: within a microsecond of the clock
        assertThat(stamped).isAfterOrEqualTo(before.minus(Duration.ofNanos(1000))).isBeforeOrEqualTo(after);
    }

    @Test
    void isInUtcWhateverZoneTheMachineIsIn() {
        TimeZone original = TimeZone.getDefault();
        try {
            TimeZone.setDefault(TimeZone.getTimeZone("Asia/Kolkata"));
            assertThat(DateTimeUtils.now().getOffset()).isEqualTo(ZoneOffset.UTC);
        } finally {
            TimeZone.setDefault(original);
        }
    }

    @Test
    void theDatabaseIsToldToUseUtc() {
        YamlPropertiesFactoryBean yaml = new YamlPropertiesFactoryBean();
        yaml.setResources(new ClassPathResource("application.yml"));
        Properties properties = yaml.getObject();
        assertThat(properties).containsEntry("spring.jpa.properties.hibernate.jdbc.time_zone", "UTC");
    }
}
