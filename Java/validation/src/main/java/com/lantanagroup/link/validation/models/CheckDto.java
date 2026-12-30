package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.core.JsonGenerator;
import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.fasterxml.jackson.databind.JsonSerializer;
import com.fasterxml.jackson.databind.SerializerProvider;
import com.fasterxml.jackson.databind.annotation.JsonSerialize;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import jakarta.validation.constraints.NotBlank;
import jakarta.validation.constraints.NotNull;
import jakarta.validation.constraints.PositiveOrZero;
import jakarta.validation.constraints.Size;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.io.IOException;
import java.math.BigDecimal;

@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder(toBuilder = true)
@JsonInclude(JsonInclude.Include.NON_NULL)
public class CheckDto {

    // mirrors rubric_check.check_local_id varchar(128)
    @NotBlank
    @Size(max = 128)
    private String id;

    @NotNull
    private CheckType type;

    @NotNull
    private PiqiDimension dimension;

    private JsonNode parameters;

    @NotNull
    private Severity severityOverride;

    // optional. explicit ordinals must be unique per rubric (see RubricDefinitionValidator)
    @PositiveOrZero
    private Integer ordinal;

    @Builder.Default
    private boolean enabled = true;

    // optional, numeric scoring only. whole number 1-100, defaults to 1 (see ScoringPolicyValidator).
    // BigDecimal so 2.5 gets rejected instead of truncated to 2
    @JsonSerialize(using = WeightSerializer.class)
    private BigDecimal weight;

    // writes a whole weight as an integer. without this, valueToTree (used by $validate) strips the
    // trailing zeros and 10 comes out as 1E+1
    static class WeightSerializer extends JsonSerializer<BigDecimal> {
        // POST /api/validation/rubrics/$validate also returns weights that were refused. 1e999999999 written out as
        // an integer overflows, so one with more trailing zeros than this keeps its exponent
        private static final int MAX_TRAILING_ZEROS = 20;

        @Override
        public void serialize(BigDecimal value, JsonGenerator gen, SerializerProvider serializers) throws IOException {
            BigDecimal stripped = value.stripTrailingZeros();
            if (stripped.scale() <= 0 && stripped.scale() >= -MAX_TRAILING_ZEROS) {
                gen.writeNumber(stripped.toBigIntegerExact());
            } else {
                gen.writeNumber(value);
            }
        }
    }

    /**
     * This check as the executors take it.
     *
     * @param rubricVersionId the version it is saved under, or null for a check that is only run and never saved
     * @param parametersJson  {@link #getParameters()} written as JSON, or null when there are none
     */
    public RubricCheck toCheck(Long rubricVersionId, String parametersJson) {
        return RubricCheck.builder()
                .rubricVersionId(rubricVersionId)
                .checkLocalId(id)
                .type(type)
                .dimension(dimension)
                .parametersJson(parametersJson)
                .severityOverride(severityOverride)
                .ordinal(ordinal)
                .enabled(enabled)
                .weight(weight != null ? weight.intValueExact() : null)
                .build();
    }
}
