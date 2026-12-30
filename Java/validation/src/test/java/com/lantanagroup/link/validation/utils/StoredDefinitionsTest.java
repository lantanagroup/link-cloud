package com.lantanagroup.link.validation.utils;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import org.junit.jupiter.api.Test;

import static org.assertj.core.api.Assertions.assertThat;

class StoredDefinitionsTest {

    private final ObjectMapper objectMapper = new ObjectMapper();

    private JsonNode read(String json) throws Exception {
        return objectMapper.readTree(json);
    }

    @Test
    void anOldTitleIsGivenAsDescriptionInTheSamePlace() throws Exception {
        JsonNode renamed = StoredDefinitions.withDescription(read("{\"id\":\"a.b\",\"title\":\"T\",\"owner\":\"o\"}"));

        assertThat(renamed.toString()).isEqualTo("{\"id\":\"a.b\",\"description\":\"T\",\"owner\":\"o\"}");
    }

    @Test
    void aDefinitionWithoutATitleIsLeftAsItIs() throws Exception {
        JsonNode definition = read("{\"id\":\"a.b\",\"description\":\"D\"}");

        assertThat(StoredDefinitions.withDescription(definition)).isSameAs(definition);
        assertThat(StoredDefinitions.withDescription(null)).isNull();
    }

    @Test
    void theOldFormRenamesOnlyTheDefinitionsOwnDescription() {
        assertThat(StoredDefinitions.beforeRename(
                "{\"description\":\"D\",\"checks\":[{\"parameters\":{\"description\":\"x\"}}]}"))
                .isEqualTo("{\"title\":\"D\",\"checks\":[{\"parameters\":{\"description\":\"x\"}}]}");
    }
}
