package com.lantanagroup.link.validation.services.execution.spi;

import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.services.execution.CheckParameters;
import com.lantanagroup.link.validation.services.execution.executors.ExpressionTargets;
import org.hl7.fhir.instance.model.api.IBase;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.slf4j.Logger;

import java.util.List;

/** What the custom checks that test each value at a {@code path} have in common. */
final class PathValues {

    private PathValues() {
    }

    /** The check's parameters, or null when they can't be read or have no path: the check then finds nothing. */
    static JsonNode parameters(ObjectMapper objectMapper, RubricCheck check, String customCheckId, Logger logger) {
        if (check.getParametersJson() == null) {
            return null;
        }
        final JsonNode params;
        try {
            params = CheckParameters.parse(objectMapper, check.getParametersJson());
        } catch (Exception e) {
            logger.warn("{} check {} has invalid parameters JSON",
                    customCheckId, LogUtils.sanitize(check.getCheckLocalId()));
            return null;
        }
        String path = path(params);
        if (path == null || path.isBlank()) {
            logger.warn("{} check {} missing required 'path' parameter",
                    customCheckId, LogUtils.sanitize(check.getCheckLocalId()));
            return null;
        }
        return params;
    }

    static String path(JsonNode params) {
        return params.path("path").asText(null);
    }

    /** The resources the path is evaluated on: only those of the type it selects from, when that is certain. */
    static List<IBaseResource> targets(ExecutionContext context, String path) {
        if (context.getBundleEntries().isEmpty()) {
            return context.getResource() != null ? List.of(context.getResource()) : List.of();
        }
        String onlyType = ExpressionTargets.typeSelectedFromExclusively(path);
        return onlyType != null ? context.getBundleEntriesOfType(onlyType) : context.getBundleEntries();
    }

    /** What the path selects from the resource; nothing when it can't be evaluated on it. */
    static List<IBase> select(IFhirPath fhirPath, IBaseResource resource, String path, String customCheckId,
                              Logger logger) {
        try {
            return fhirPath.evaluate(resource, path, IBase.class);
        } catch (Exception e) {
            logger.debug("{} path '{}' did not evaluate on {}: {}",
                    customCheckId, LogUtils.sanitize(path), resource.fhirType(), LogUtils.sanitize(e.getMessage()));
            return List.of();
        }
    }

    /** A value that failed the check, with the check's own code and message when it has them. */
    static RawFinding finding(RubricCheck check, JsonNode params, String defaultCode, String defaultMessage,
                              Object observed, IBaseResource resource) {
        return RawFinding.builder()
                .checkLocalId(check.getCheckLocalId())
                .dimension(check.getDimension())
                .severity(check.getSeverityOverride() != null ? check.getSeverityOverride() : Severity.WARNING)
                .code(params.path("code").asText(defaultCode))
                .message(String.format("%s (observed %s)",
                        params.path("failureMessage").asText(defaultMessage), observed))
                .location(resource.fhirType())
                .expression(path(params))
                .build();
    }
}
