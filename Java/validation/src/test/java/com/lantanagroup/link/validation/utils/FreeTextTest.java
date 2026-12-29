package com.lantanagroup.link.validation.utils;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

import static org.assertj.core.api.Assertions.assertThat;

class FreeTextTest {

    @Test
    @DisplayName("every line break is written as \\n: \\r\\n and a lone \\r become \\n, and \\n is kept")
    void lineBreaks() {
        assertThat(FreeText.clean("one\r\ntwo\rthree\nfour")).isEqualTo("one\ntwo\nthree\nfour");
        assertThat(FreeText.clean("one\r\n\r\ntwo")).isEqualTo("one\n\ntwo");
    }

    @Test
    @DisplayName("white space at the start and end is removed; inside the text it is kept")
    void trimmed() {
        assertThat(FreeText.clean(" \t\r\n Team  A \n\t ")).isEqualTo("Team  A");
        assertThat(FreeText.clean("  first line\r\n  second line  ")).isEqualTo("first line\n  second line");
    }

    @ParameterizedTest(name = "\"{0}\" is no text")
    @ValueSource(strings = {"", " ", "\t", "\r\n", "\n \r \t", "\u2003"})
    @DisplayName("text that is only white space is no text")
    void blankIsNull(String text) {
        assertThat(FreeText.clean(text)).isNull();
    }

    @Test
    @DisplayName("null stays null")
    void nullIsNull() {
        assertThat(FreeText.clean(null)).isNull();
    }

    @Test
    @DisplayName("every other character is kept as it is")
    void otherCharactersKept() {
        assertThat(FreeText.clean("Vitals — résumé ≥ 1 % _ [x] \"q\"")).isEqualTo("Vitals — résumé ≥ 1 % _ [x] \"q\"");
    }

    @Test
    @DisplayName("cleaning twice gives what cleaning once gives")
    void idempotent() {
        String once = FreeText.clean("  a\r\nb\r ");
        assertThat(FreeText.clean(once)).isEqualTo(once);
    }
}
