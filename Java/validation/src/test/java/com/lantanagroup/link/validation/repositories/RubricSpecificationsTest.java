package com.lantanagroup.link.validation.repositories;

import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

import static org.assertj.core.api.Assertions.assertThat;

class RubricSpecificationsTest {

    // every character a LIKE reads as a wildcard, on SQL Server or H2, is escaped so the text matches as typed
    @ParameterizedTest(name = "[{0}] becomes [{1}]")
    @CsvSource(delimiter = '|', value = {
            "abc       | %abc%",
            "ABC       | %abc%",
            "100%      | %100\\%%",
            "a_b       | %a\\_b%",
            "[a-z]     | %\\[a-z]%",
            "a\\b      | %a\\\\b%",
            "\\%_[     | %\\\\\\%\\_\\[%"
    })
    void containsPatternEscapesWildcards(String text, String pattern) {
        assertThat(RubricSpecifications.containsPattern(text)).isEqualTo(pattern);
    }
}
