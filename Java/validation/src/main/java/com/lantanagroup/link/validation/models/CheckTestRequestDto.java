package com.lantanagroup.link.validation.models;

import com.lantanagroup.link.validation.services.CheckTestInputReader;
import com.lantanagroup.link.validation.services.RubricDefinitionValidator;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.annotation.JsonDeserialize;
import com.lantanagroup.link.validation.utils.ExactNumberDeserializer;
import jakarta.validation.Valid;
import jakarta.validation.constraints.NotNull;
import lombok.AllArgsConstructor;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.util.List;

/**
 * The checks to try, and what to try them against. Each check is written as it is in a rubric. That there is at least
 * one, and no more than the limit, is checked with the rest of the checks' rules, by
 * {@link RubricDefinitionValidator#validateChecks}.
 */
@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
public class CheckTestRequestDto {

    @Valid
    private List<@NotNull CheckDto> checks;

    /**
     * The scoring policy to score the checks with: the one of the rubric being edited, as its definition gives it.
     * Required, and held to a save's rules with the rest of the checks' rules.
     */
    @JsonDeserialize(using = ExactNumberDeserializer.class)
    private JsonNode scoringPolicy;

    /**
     * The text of a JSON or YAML file holding the FHIR resource to try the checks against, as the file holds it;
     * null to try them against the stored sample. Read by {@link CheckTestInputReader}.
     */
    private String bundle;
}
