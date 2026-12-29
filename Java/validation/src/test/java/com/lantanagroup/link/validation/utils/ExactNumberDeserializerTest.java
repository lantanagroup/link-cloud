package com.lantanagroup.link.validation.utils;

import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.annotation.JsonDeserialize;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

import java.math.BigDecimal;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

class ExactNumberDeserializerTest {

    static class Holder {
        @JsonDeserialize(using = ExactNumberDeserializer.class)
        public JsonNode value;
        public String after;
    }

    private static final ObjectMapper JSON = new ObjectMapper();

    private static JsonNode read(ObjectMapper mapper, String value) throws Exception {
        Holder holder = mapper.readValue("{\"value\": " + value + ", \"after\": \"x\"}", Holder.class);
        assertThat(holder.after).isEqualTo("x");
        return holder.value;
    }

    @ParameterizedTest
    @ValueSource(strings = {"0.500000000000000000001", "1e-400", "1e999", "1e999999999", "90.00000000000000001"})
    @DisplayName("a number a double would round is kept as sent, in JSON and YAML")
    void exact(String number) throws Exception {
        for (ObjectMapper mapper : new ObjectMapper[]{JSON, new YAMLMapper()}) {
            JsonNode value = read(mapper, number.replace("1e", "1.0e+").replace("+-", "-"));
            assertThat(value.isBigDecimal()).isTrue();
            assertThat(value.decimalValue()).isEqualByComparingTo(new BigDecimal(number));
            assertThat(value.toString()).hasSizeLessThan(40);
        }
    }

    @ParameterizedTest
    @ValueSource(strings = {"0.5", "0.50", "90.0", "1e2", "90", "null", "true", "\"x\"", "[]", "{}", "[1,[0.1,null]]",
            "{\"type\":\"t\",\"thresholds\":{\"acceptable\":90.5,\"b\":null},\"list\":[{\"c\":1}]}"})
    @DisplayName("anything else is read as a tree always is")
    void same(String json) throws Exception {
        assertThat(read(JSON, json)).isEqualTo(JSON.readTree(json));
    }

    @Test
    @DisplayName("a value that is not well-formed is a parsing error")
    void malformed() {
        for (String json : new String[]{"[1", "{\"a\":}", "1e99999999999", "010"}) {
            assertThatThrownBy(() -> read(JSON, json)).as(json).isInstanceOf(JsonProcessingException.class);
        }
    }
}
