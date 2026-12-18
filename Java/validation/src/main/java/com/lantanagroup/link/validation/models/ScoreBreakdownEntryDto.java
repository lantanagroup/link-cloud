package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.annotation.JsonPropertyOrder;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.math.BigDecimal;

/**
 * One row of the numeric score breakdown, per check or per dimension depending on the policy type.
 * earned is null for INCONCLUSIVE rows, and weight is null too for a dimension where every check was
 * INCONCLUSIVE. The UI shows points lost as weight - earned.
 */
@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
@JsonInclude(JsonInclude.Include.NON_NULL)
@JsonPropertyOrder({"checkId", "dimension", "weight", "status", "earned"})
public class ScoreBreakdownEntryDto {
    private String checkId;
    private PiqiDimension dimension;
    private Integer weight;
    private RubricResultStatus status;
    private BigDecimal earned;
}
