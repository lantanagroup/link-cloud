package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.node.ObjectNode;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import jakarta.validation.Validation;
import jakarta.validation.Validator;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * The title and owner of a definition as they are read, in JSON or YAML: cleaned before anything else sees them.
 */
class RubricVersionPayloadDtoTest {

    private static final ObjectMapper JSON = new ObjectMapper();
    private static final Validator VALIDATOR = Validation.buildDefaultValidatorFactory().getValidator();

    private static RubricVersionPayloadDto read(String title, String owner) throws Exception {
        ObjectNode body = JSON.createObjectNode().put("id", "piqi.core").put("semver", "1.0.0");
        body.put("description", title);
        body.put("owner", owner);
        return JSON.treeToValue(body, RubricVersionPayloadDto.class);
    }

    // the properties a save would refuse, of title and owner
    private static List<String> violations(RubricVersionPayloadDto payload) {
        return VALIDATOR.validate(payload).stream().map(v -> v.getPropertyPath().toString())
                .filter(p -> p.equals("description") || p.equals("owner")).distinct().sorted().toList();
    }

    @Test
    @DisplayName("a title of several lines keeps its lines, each break written as \\n, with the ends trimmed")
    void titleOfSeveralLines() throws Exception {
        RubricVersionPayloadDto payload = read("  Checks the vitals.\r\nRuns nightly.\rOwned by QA.\n  ", " QA team\r\n ");

        assertThat(payload.getDescription()).isEqualTo("Checks the vitals.\nRuns nightly.\nOwned by QA.");
        assertThat(payload.getOwner()).isEqualTo("QA team");
    }

    @Test
    @DisplayName("a title or owner that is only white space is none: the rubric is then titled by its id")
    void blankIsNone() throws Exception {
        RubricVersionPayloadDto payload = read(" \r\n\t ", "   ");

        assertThat(payload.getDescription()).isNull();
        assertThat(payload.getOwner()).isNull();
        assertThat(violations(payload)).isEmpty();
    }

    @Test
    @DisplayName("an owner of several lines is kept, not refused")
    void ownerOfSeveralLines() throws Exception {
        RubricVersionPayloadDto payload = read("t", "Team A\r\nTeam B");

        assertThat(payload.getOwner()).isEqualTo("Team A\nTeam B");
        assertThat(violations(payload)).isEmpty();
    }

    @Test
    @DisplayName("600 characters is the most a title takes, counted once cleaned: \\r\\n counts as one character")
    void titleLimitAfterCleaning() throws Exception {
        assertThat(violations(read("t".repeat(600), "o"))).isEmpty();
        assertThat(violations(read("t".repeat(601), "o"))).containsExactly("description");
        // 300 lines of "t\r\n" is 900 characters as sent, 599 once cleaned (the last break is trimmed)
        assertThat(violations(read("t\r\n".repeat(300), "o"))).isEmpty();
        assertThat(violations(read("  " + "t".repeat(600) + "  ", "o"))).isEmpty();
    }

    @Test
    @DisplayName("128 characters is the most an owner takes, counted once cleaned")
    void ownerLimitAfterCleaning() throws Exception {
        assertThat(violations(read("t", "o".repeat(128)))).isEmpty();
        assertThat(violations(read("t", "o".repeat(129)))).containsExactly("owner");
        assertThat(violations(read("t", "  " + "o".repeat(128) + "\r\n"))).isEmpty();
    }

    @Test
    @DisplayName("YAML is cleaned the same way, and a definition written out holds the cleaned title")
    void yamlAndWrittenOut() throws Exception {
        RubricVersionPayloadDto payload = new YAMLMapper().readValue("""
                id: piqi.core
                semver: "1.0.0"
                description: "  First line\\r\\nSecond line  "
                owner: " qa "
                """, RubricVersionPayloadDto.class);

        assertThat(payload.getDescription()).isEqualTo("First line\nSecond line");
        assertThat(payload.getOwner()).isEqualTo("qa");
        assertThat(JSON.writeValueAsString(payload)).contains("\"description\":\"First line\\nSecond line\"",
                "\"owner\":\"qa\"");
    }
}
