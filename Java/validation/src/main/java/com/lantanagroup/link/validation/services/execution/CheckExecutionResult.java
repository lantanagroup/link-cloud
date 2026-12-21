package com.lantanagroup.link.validation.services.execution;

import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
public class CheckExecutionResult {
    private String checkLocalId;
    private PiqiDimension dimension;
    private RubricResultStatus status;

    // only used by numeric scoring
    @Builder.Default
    private int weight = 1;

    // true when the executor threw (check-execution-error finding). numeric scoring leaves these checks out,
    // status is not changed
    private boolean executionError;
}
