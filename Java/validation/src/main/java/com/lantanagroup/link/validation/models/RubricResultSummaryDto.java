
package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.util.UUID;

@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
@JsonInclude(JsonInclude.Include.NON_NULL)
public class RubricResultSummaryDto {

    private UUID requestId;
    private Long resultId;
    private String rubricId;
    private Long rubricVersionId;
    private String correlationId;
    private SubjectDto subject;
    private RubricResultStatus status;
    private SummaryDto summary;
    private TraceDto trace;
    private boolean hasExecutionErrors;
}