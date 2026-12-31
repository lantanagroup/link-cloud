package com.lantanagroup.link.validation.services.execution.spi;

import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import lombok.RequiredArgsConstructor;
import org.hl7.fhir.instance.model.api.IBase;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.DateTimeType;
import org.hl7.fhir.r4.model.DateType;
import org.hl7.fhir.r4.model.InstantType;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.stereotype.Component;

import java.time.Instant;
import java.time.LocalDate;
import java.time.ZoneOffset;
import java.util.ArrayList;
import java.util.List;

/**
 * Flags any date/dateTime/instant value (located via a FHIRPath expression) that lies
 * in the future.  This is a plausibility check — recorded clinical dates should not
 * be later than the evaluation timestamp.
 * <p>
 * Required parametersJson fields:
 *   "path"           – FHIRPath expression selecting the date nodes to inspect
 * <p>
 * Optional parametersJson fields:
 *   "code"           – finding code (default: "future-date")
 *   "failureMessage" – human-readable message prefix (default: "Date at <path> must not be in the future")
 */
@Component
@RequiredArgsConstructor
public class FutureDateCustomCheck implements CustomCheck {

    private static final Logger logger = LoggerFactory.getLogger(FutureDateCustomCheck.class);

    private final IFhirPath fhirPath;
    private final ObjectMapper objectMapper;

    @Override
    public String id() {
        return "future-date";
    }

    @Override
    public List<RawFinding> run(RubricCheck check, ExecutionContext context) {
        JsonNode params = PathValues.parameters(objectMapper, check, id(), logger);
        if (params == null) {
            return List.of();
        }

        String path = PathValues.path(params);
        String defaultMessage = "Date at " + path + " must not be in the future";
        Instant now = Instant.now();
        List<RawFinding> findings = new ArrayList<>();
        for (IBaseResource resource : PathValues.targets(context, path)) {
            for (IBase node : PathValues.select(fhirPath, resource, path, id(), logger)) {
                Instant instant = toInstant(node);
                if (instant != null && isFuture(node, instant, now)) {
                    findings.add(PathValues.finding(check, params, "future-date", defaultMessage, instant, resource));
                }
            }
        }
        return findings;
    }

    // dates have no zone, so compare calendar dates from the lexical value — going through an
    // Instant would let the JVM default zone shift the day. Partial dates (year or year-month)
    // compare by their earliest possible day, so they only flag when the whole period is future.
    private boolean isFuture(IBase node, Instant instant, Instant now) {
        if (node instanceof DateType d) {
            if (d.getYear() == null) {
                return false;
            }
            int month = d.getMonth() != null ? d.getMonth() + 1 : 1;
            int day = d.getDay() != null ? d.getDay() : 1;
            LocalDate date = LocalDate.of(d.getYear(), month, day);
            return date.isAfter(now.atZone(ZoneOffset.UTC).toLocalDate());
        }
        return instant.isAfter(now);
    }

    private Instant toInstant(IBase node) {
        if (node instanceof DateTimeType dt) return dt.getValue() != null ? dt.getValue().toInstant() : null;
        if (node instanceof InstantType it) return it.getValue() != null ? it.getValue().toInstant() : null;
        if (node instanceof DateType d) return d.getValue() != null ? d.getValue().toInstant() : null;
        return null;
    }
}
