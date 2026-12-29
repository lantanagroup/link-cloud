package com.lantanagroup.link.validation.utils;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

import static org.assertj.core.api.Assertions.assertThat;

class DecimalYamlFactoryTest {

    private final ObjectMapper mapper = new YAMLMapper(new DecimalYamlFactory());

    @ParameterizedTest
    @CsvSource({"010,10", "0100,100", "08,8", "-010,-10", "+010,10", "00,0", "0,0", "10,10", "!!int 010,10"})
    @DisplayName("a whole number that starts with a zero is decimal")
    void decimal(String yaml, int expected) throws Exception {
        JsonNode value = mapper.readTree("v: " + yaml).get("v");
        assertThat(value.isIntegralNumber()).isTrue();
        assertThat(value.intValue()).isEqualTo(expected);
        assertThat(mapper.copy().readTree("v: " + yaml).get("v")).isEqualTo(value);
    }

    @Test
    @DisplayName("text, dates, versions and decimals are read as before")
    void others() throws Exception {
        for (String yaml : new String[]{"\"010\"", "'010'", "!!str 010", "01.2.3", "007.5", "2026-01-02", "0.5", "abc"}) {
            assertThat(mapper.readTree("v: " + yaml)).as(yaml).isEqualTo(new YAMLMapper().readTree("v: " + yaml));
        }
    }
}
