package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.math.BigDecimal;
import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;

/** JSON round trip of CheckDto.weight. */
class CheckDtoWeightTest {

    private static final ObjectMapper JSON = new ObjectMapper();

    @Test
    @DisplayName("a check without a weight serializes as before, so existing definition checksums are unchanged")
    void noWeight_notSerialized() throws Exception {
        CheckDto check = CheckDto.builder().id("a").type(CheckType.FHIRPATH).dimension(PiqiDimension.CONFORMANCE)
                .severityOverride(Severity.ERROR).build();
        assertThat(JSON.writeValueAsString(check)).doesNotContain("weight");
    }

    @Test
    @DisplayName("weight is written as a plain integer, also through valueToTree as $validate does")
    void weight_writtenAsInteger() throws Exception {
        for (String weight : new String[] {"10", "100", "7", "2.0"}) {
            CheckDto check = CheckDto.builder().id("a").type(CheckType.FHIRPATH).dimension(PiqiDimension.CONFORMANCE)
                    .severityOverride(Severity.ERROR).weight(new BigDecimal(weight)).build();
            String expected = "\"weight\":" + new BigDecimal(weight).stripTrailingZeros().toPlainString();
            assertThat(JSON.writeValueAsString(check)).contains(expected);
            assertThat(JSON.writeValueAsString(JSON.valueToTree(check))).contains(expected);
        }
        // a fractional weight is kept as sent, so the validator can reject it
        CheckDto fractional = CheckDto.builder().id("a").weight(new BigDecimal("2.5")).build();
        assertThat(JSON.writeValueAsString(JSON.valueToTree(fractional))).contains("\"weight\":2.5");
    }

    @Test
    @DisplayName("a check converted for saving keeps its weight; none stays none")
    void toCheck_keepsWeight() {
        CheckDto weighted = CheckDto.builder().id("a").type(CheckType.FHIRPATH).dimension(PiqiDimension.CONFORMANCE)
                .severityOverride(Severity.ERROR).weight(new BigDecimal("7")).build();
        CheckDto unweighted = CheckDto.builder().id("b").type(CheckType.FHIRPATH).dimension(PiqiDimension.CONFORMANCE)
                .severityOverride(Severity.ERROR).build();

        assertThat(weighted.toCheck(1L, null).getWeight()).isEqualTo(7);
        assertThat(unweighted.toCheck(1L, null).getWeight()).isNull();
    }

    @Test
    @DisplayName("the strict YAML mapper reads weight, keeping a fractional one for the validator to reject")
    void yaml_readsWeight() throws Exception {
        YAMLMapper yaml = new YAMLMapper();
        yaml.enable(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES);
        CheckDto whole = yaml.readValue("id: a\ntype: FHIRPATH\ndimension: CONFORMANCE\nseverityOverride: ERROR\nweight: 2\n", CheckDto.class);
        assertThat(whole.getWeight()).isEqualByComparingTo("2");
        CheckDto fractional = yaml.readValue("id: a\ntype: FHIRPATH\ndimension: CONFORMANCE\nseverityOverride: ERROR\nweight: 2.5\n", CheckDto.class);
        assertThat(fractional.getWeight()).isEqualByComparingTo("2.5");
    }

    @Test
    @DisplayName("weight reads back from the stored check and survives the cache snapshot")
    void weight_roundTrips() {
        RubricCheck stored = RubricCheck.builder().checkId(1L).rubricVersionId(1L).checkLocalId("a")
                .type(CheckType.FHIRPATH).dimension(PiqiDimension.CONFORMANCE).weight(7).enabled(true).build();
        RubricVersion version = RubricVersion.builder().rubricVersionId(1L).rubricId("r").semver("1.0.0").build();

        RubricVersionSnapshot snapshot = RubricVersionSnapshot.from(version, List.of(stored));
        assertThat(snapshot.toCheckEntities().get(0).getWeight()).isEqualTo(7);

        RubricCheck unweighted = RubricCheck.builder().checkId(2L).rubricVersionId(1L).checkLocalId("b")
                .type(CheckType.FHIRPATH).dimension(PiqiDimension.CONFORMANCE).enabled(true).build();
        RubricVersionDetailDto detail = RubricVersionDetailDto.from(version, null, List.of(stored, unweighted), JSON);
        assertThat(detail.getChecks().get(0).getWeight()).isEqualTo(new BigDecimal(7));
        assertThat(detail.getChecks().get(1).getWeight()).isNull();
    }
}
