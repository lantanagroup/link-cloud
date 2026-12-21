package com.lantanagroup.link.validation.enums;

import com.fasterxml.jackson.databind.ObjectMapper;
import org.junit.jupiter.api.Test;

import java.util.Arrays;

import static org.assertj.core.api.Assertions.assertThat;

class EnumLabelsTest {

    @Test
    void everyCheckTypeHasALabelAndADescription() {
        for (CheckType type : CheckType.values()) {
            assertThat(type.getLabel()).as(type + " label").isNotBlank();
            assertThat(type.getDescription()).as(type + " description").isNotBlank().endsWith(".");
        }
        assertThat(Arrays.stream(CheckType.values()).map(CheckType::getLabel)).doesNotHaveDuplicates();
    }

    @Test
    void everyDimensionHasALabelAndADescription() {
        for (PiqiDimension dimension : PiqiDimension.values()) {
            assertThat(dimension.getLabel()).as(dimension + " label").isNotBlank();
            assertThat(dimension.getDescription()).as(dimension + " description").isNotBlank().endsWith(".");
        }
        assertThat(Arrays.stream(PiqiDimension.values()).map(PiqiDimension::getLabel)).doesNotHaveDuplicates();
    }

    // the label and description are for the settings only: a rubric still names a type or a dimension by its constant
    @Test
    void anEnumIsStillWrittenAndReadByItsName() throws Exception {
        var mapper = new ObjectMapper();

        assertThat(mapper.writeValueAsString(CheckType.FHIR_CONFORMANCE)).isEqualTo("\"FHIR_CONFORMANCE\"");
        assertThat(mapper.readValue("\"CURRENCY\"", PiqiDimension.class)).isEqualTo(PiqiDimension.CURRENCY);
    }
}
