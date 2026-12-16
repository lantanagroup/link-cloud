package com.lantanagroup.link.validation.services.scoring;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.ValidationPolicyConfig;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.models.ScoringPolicyDto;
import lombok.RequiredArgsConstructor;
import org.springframework.stereotype.Component;

@Component
@RequiredArgsConstructor
public class ScoringPolicyResolver {

    private final ValidationPolicyConfig config;
    private final ObjectMapper objectMapper;

    public ScoringPolicyDto resolve(String scoringPolicyJson) {
        return resolve(ScoringPolicyDto.from(scoringPolicyJson, objectMapper));
    }

    public ScoringPolicyDto resolve(ScoringPolicyDto policy) {
        ScoringPolicyDto safe = policy != null ? policy : ScoringPolicyDto.defaultPolicy();
        ScoringPolicyType type = safe.getType() != null ? safe.getType() : ScoringPolicyType.PIQI_DIMENSION_SCORECARD;
        if (type.isNumeric()) {
            // no rollup for numeric types, thresholds and warningCredit are passed through as-is
            return ScoringPolicyDto.builder()
                    .type(type)
                    .acceptableThreshold(safe.getAcceptableThreshold())
                    .acceptableWithWarningsThreshold(safe.getAcceptableWithWarningsThreshold())
                    .warningCredit(safe.getWarningCredit())
                    .build();
        }
        return ScoringPolicyDto.builder()
                .type(type)
                .rollup(resolveRollup(safe.getRollup()))
                .build();
    }

    private RollupStrategy resolveRollup(RollupStrategy fromRubric) {
        if (fromRubric != null) {
            return fromRubric;
        }
        RollupStrategy fromConfig = config.getScoring().getRollup();
        return fromConfig != null ? fromConfig : RollupStrategy.WORST_OF;
    }
}
