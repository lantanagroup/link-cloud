package com.lantanagroup.link.validation.models;

import com.lantanagroup.link.validation.services.RubricDefinitionValidator;
import jakarta.validation.Valid;
import jakarta.validation.constraints.NotNull;
import lombok.AllArgsConstructor;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.util.List;

/**
 * The checks to try against the sample. Each check is written as it is in a rubric. That there is at least one, and
 * no more than the limit, is checked with the rest of the checks' rules, by
 * {@link RubricDefinitionValidator#validateChecks}.
 */
@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
public class CheckTestRequestDto {

    @Valid
    private List<@NotNull CheckDto> checks;
}
