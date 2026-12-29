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
    @DisplayName("a long message is cut and gives its full length, without splitting a character")
    void tooLong() {
        assertThat(BoundedErrors.shorten("x".repeat(MAX_LENGTH + 1)))
                .isEqualTo("x".repeat(MAX_LENGTH) + "... (" + (MAX_LENGTH + 1) + " characters in all)");
        assertThat(BoundedErrors.shorten("x".repeat(MAX_LENGTH - 1) + "\uD83D\uDE00"))
                .startsWith("x".repeat(MAX_LENGTH - 1) + "... (");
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
