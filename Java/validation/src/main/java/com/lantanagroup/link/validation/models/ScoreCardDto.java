package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonAlias;
import com.fasterxml.jackson.annotation.JsonInclude;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.math.BigDecimal;
import java.util.List;
import java.util.Map;

@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
@JsonInclude(JsonInclude.Include.NON_NULL)
public class ScoreCardDto {
    private RubricResultStatus interpretation;
    private Map<PiqiDimension, RubricResultStatus> byDimension;
    private Map<String, RubricResultStatus> byCheck;
    // numeric scoring only, the checks that counted; omitted when there is no score
    private Integer totalWeight;
    private BigDecimal totalEarnedWeight;
    // totalEarnedWeight / totalWeight x 100, 2 decimals; results saved before the rename have "value"
    @JsonAlias("value")
    private BigDecimal valueInPercentage;
    // numeric scoring only, sorted by points lost
    private List<ScoreBreakdownEntryDto> breakdown;
}
