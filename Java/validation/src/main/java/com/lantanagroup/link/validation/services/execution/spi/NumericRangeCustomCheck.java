package com.lantanagroup.link.validation.services.execution.spi;

import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.shared.utils.LogUtils;
import lombok.RequiredArgsConstructor;
import org.hl7.fhir.instance.model.api.IBase;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.instance.model.api.IPrimitiveType;
import org.hl7.fhir.r4.model.DecimalType;
import org.hl7.fhir.r4.model.IntegerType;
import org.hl7.fhir.r4.model.Quantity;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.stereotype.Component;

import java.util.ArrayList;
import java.util.List;

@Component
@RequiredArgsConstructor
public class NumericRangeCustomCheck implements CustomCheck {

    private static final Logger logger = LoggerFactory.getLogger(NumericRangeCustomCheck.class);

    private final IFhirPath fhirPath;
    private final ObjectMapper objectMapper;

    @Override
    public String id() {
        return "numeric-range";
    }

    @Override
    public List<RawFinding> run(RubricCheck check, ExecutionContext context) {
        JsonNode params = PathValues.parameters(objectMapper, check, id(), logger);
        if (params == null) {
            return List.of();
        }
        Double min = numericParam(params, "min");
        Double max = numericParam(params, "max");
        if (min == null && max == null) {
            logger.warn("numeric-range check {} has no usable numeric 'min' or 'max' bound",
                    LogUtils.sanitize(check.getCheckLocalId()));
            return List.of();
        }

        String path = PathValues.path(params);
        String defaultMessage = "Value at " + path + " is outside the plausible range";
        List<RawFinding> findings = new ArrayList<>();
        for (IBaseResource resource : PathValues.targets(context, path)) {
            for (IBase node : PathValues.select(fhirPath, resource, path, id(), logger)) {
                Double value = numericValue(node);
                if (isOutside(value, min, max)) {
                    findings.add(PathValues.finding(
                            check, params, "numeric-out-of-range", defaultMessage, value, resource));
                }
            }
        }
        return findings;
    }

    private static boolean isOutside(Double value, Double min, Double max) {
        return value != null && ((min != null && value < min) || (max != null && value > max));
    }

    // asDouble() coerces strings and other junk to 0, so only accept real JSON numbers
    private Double numericParam(JsonNode params, String field) {
        JsonNode node = params.get(field);
        return node != null && node.isNumber() ? node.asDouble() : null;
    }

    private Double numericValue(IBase node) {
        if (node instanceof Quantity q) return q.getValue() != null ? q.getValue().doubleValue() : null;
        if (node instanceof DecimalType d) return d.getValue() != null ? d.getValue().doubleValue() : null;
        if (node instanceof IntegerType i) return i.getValue() != null ? i.getValue().doubleValue() : null;
        if (node instanceof IPrimitiveType<?> primitive) {
            try { return Double.parseDouble(primitive.getValueAsString()); }
            catch (NumberFormatException e) { return null; }
        }
        return null;
    }
}
