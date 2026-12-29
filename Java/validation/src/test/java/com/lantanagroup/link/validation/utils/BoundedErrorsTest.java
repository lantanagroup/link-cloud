package com.lantanagroup.link.validation.utils;

import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.PayloadParseException;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.util.Collections;
import java.util.List;

import static com.lantanagroup.link.validation.utils.BoundedErrors.MAX_ERRORS;
import static com.lantanagroup.link.validation.utils.BoundedErrors.MAX_LENGTH;
import static org.assertj.core.api.Assertions.assertThat;

class BoundedErrorsTest {

    @Test
    @DisplayName("errors within the limits are kept as they are")
    void withinLimits() {
        assertThat(BoundedErrors.of(List.of("a", "b"))).containsExactly("a", "b");
        assertThat(BoundedErrors.of(List.of())).isEmpty();
        assertThat(BoundedErrors.of(null)).isNull();
        assertThat(BoundedErrors.of(Collections.nCopies(MAX_ERRORS, "a"))).hasSize(MAX_ERRORS).containsOnly("a");
        assertThat(BoundedErrors.shorten("x".repeat(MAX_LENGTH))).hasSize(MAX_LENGTH);
        assertThat(BoundedErrors.shorten(null)).isNull();
    }

    @Test
    @DisplayName("errors past the limit are counted, not kept")
    void tooMany() {
        assertThat(BoundedErrors.of(Collections.nCopies(MAX_ERRORS + 5, "a")))
                .hasSize(MAX_ERRORS + 1).last().isEqualTo("and 5 more not shown");
    }

    @Test
    @DisplayName("a long value is quoted by its start and length, a short one whole")
    void values() {
        assertThat(BoundedErrors.shown("x".repeat(100))).isEqualTo("x".repeat(100));
        assertThat(BoundedErrors.shown("0.5" + "0".repeat(10_000)))
                .isEqualTo("0.5" + "0".repeat(27) + "... [10003 characters]");
        assertThat(BoundedErrors.shown("x".repeat(29) + "\uD83D\uDE00" + "x".repeat(100)))
                .isEqualTo("x".repeat(29) + "... [131 characters]");
        assertThat(BoundedErrors.shown(null)).isEqualTo("null");
    }

    @Test
    @DisplayName("a long message loses its middle, never its start or end, and no character is split")
    void tooLong() {
        assertThat(BoundedErrors.shorten("start " + "x".repeat(5_000) + " end"))
                .startsWith("start xxx").endsWith("xxx end").contains("... [4010 characters left out] ...");
        String emoji = "\uD83D\uDE00".repeat(2_000);
        for (String text : List.of(emoji, "x" + emoji, emoji + "x", "x" + emoji + "x")) {
            assertThat(BoundedErrors.shorten(text).codePoints())
                    .noneMatch(c -> c >= Character.MIN_SURROGATE && c <= Character.MAX_SURROGATE);
        }
    }

    @Test
    @DisplayName("every exception that carries request text applies the limits")
    void exceptions() {
        String text = "x".repeat(1_000_000);
        List<String> errors = Collections.nCopies(1_000, text);
        assertThat(new PayloadParseException(text, null).getMessage()).hasSizeLessThan(MAX_LENGTH + 50);
        assertThat(new InvalidRubricRequestException(text).getMessage()).hasSizeLessThan(MAX_LENGTH + 50);
        assertThat(new InvalidRubricRequestException("m", errors).getErrors()).hasSize(MAX_ERRORS + 1)
                .allSatisfy(e -> assertThat(e).hasSizeLessThan(MAX_LENGTH + 50));
        assertThat(new InvalidRubricDefinitionException("m", errors).getErrors()).hasSize(MAX_ERRORS + 1)
                .allSatisfy(e -> assertThat(e).hasSizeLessThan(MAX_LENGTH + 50));
    }
}
