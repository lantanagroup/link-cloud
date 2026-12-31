package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.google.re2j.Pattern;
import com.google.re2j.PatternSyntaxException;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.services.execution.executors.CustomCheckExecutor;

import java.net.URI;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

import static com.lantanagroup.link.validation.utils.BoundedErrors.shown;

/**
 * The rules a check's {@code parameters} meet, which depend on its type. {@link RubricDefinitionValidator} applies
 * them to each check, and they are applied again to every check nested in a VALUESET combinator.
 */
class CheckParametersValidator {

    // Allowed parameter keys per check type (Rubric JSON Field Reference §6); unknown keys rejected.
    private static final Map<CheckType, Set<String>> ALLOWED_PARAMETER_KEYS = Map.of(
            CheckType.FHIR_CONFORMANCE, Set.of("profiles"),
            CheckType.FHIRPATH, Set.of("expression", "failureMessage", "code"),
            CheckType.COMPLETENESS, Set.of("expression", "failureMessage", "code"),
            CheckType.PLAUSIBILITY, Set.of("expression", "failureMessage", "code"),
            CheckType.CURRENCY, Set.of("expression", "failureMessage", "code"),
            CheckType.TERMINOLOGY, Set.of("validateCodings", "valueSetWhitelistRegex"),
            CheckType.VALUESET, Set.of("path", "valueSet", "system", "checks", "matchMode", "failureMessage", "code"),
            CheckType.CUSTOM, Set.of("customCheckId", "className", "path", "min", "max", "code", "failureMessage")
    );

    // The fields of a check (CheckDto), which a combinator's child may have; weight is refused with the policy's rules.
    private static final Set<String> CHILD_CHECK_KEYS = Set.of("id", "type", "dimension", "parameters",
            "severityOverride", "ordinal", "enabled", "weight");

    // Parameters whose value is text. A number or true/false there is refused, not read as text.
    private static final Set<String> TEXT_PARAMETER_KEYS = Set.of("expression", "failureMessage", "code",
            "valueSetWhitelistRegex", "path", "valueSet", "system", "matchMode", "customCheckId", "className");

    private static final String CANONICAL_URL_RULE =
            "must be a canonical URL (absolute URI, optionally versioned with |version)";

    private final CustomCheckExecutor customCheckExecutor;
    private final IFhirPath fhirPath;

    CheckParametersValidator(CustomCheckExecutor customCheckExecutor, IFhirPath fhirPath) {
        this.customCheckExecutor = customCheckExecutor;
        this.fhirPath = fhirPath;
    }

    static Set<String> allowedKeys(CheckType type) {
        return ALLOWED_PARAMETER_KEYS.getOrDefault(type, Set.of());
    }

    /** How an error names a check. */
    static String at(String label) {
        return "checks[" + label + "]";
    }

    private static String at(String label, String parameter) {
        return at(label) + ".parameters." + parameter;
    }

    /** @param label the check's id, or for a nested check its place in the checks above it */
    void validate(CheckType type, JsonNode params, String label, List<String> errors) {
        validate(type, params, label, errors, 0);
    }

    private void validate(CheckType type, JsonNode params, String label, List<String> errors, int depth) {
        if (params != null && !params.isNull() && !params.isObject()) {
            errors.add(at(label) + ".parameters: must be a JSON object");
            return;
        }
        rejectUnknownKeys(type, params, label, errors);
        validateTextParameters(params, label, errors);

        switch (type) {
            case FHIRPATH, COMPLETENESS, PLAUSIBILITY, CURRENCY -> validateExpression(type, params, label, errors);
            case FHIR_CONFORMANCE -> validateProfiles(params, label, errors);
            case TERMINOLOGY -> validateTerminology(params, label, errors);
            case VALUESET -> validateValueSet(params, label, errors, depth);
            case CUSTOM -> validateCustom(params, label, errors);
            default -> { }
        }
    }

    private void validateExpression(CheckType type, JsonNode params, String label, List<String> errors) {
        String expression = text(params, "expression");
        if (expression == null) {
            errors.add(at(label) + ": " + type + " requires parameters.expression");
        } else {
            validateFhirPath(expression, at(label, "expression"), errors);
        }
        validateCodeLength(params, label, errors);
    }

    private void validateTerminology(JsonNode params, String label, List<String> errors) {
        JsonNode validateCodings = params != null ? params.get("validateCodings") : null;
        if (validateCodings != null && !validateCodings.isBoolean()) {
            errors.add(at(label, "validateCodings") + ": must be a boolean");
        }
        String regex = text(params, "valueSetWhitelistRegex");
        if (regex != null) {
            validateWhitelistRegex(regex, at(label, "valueSetWhitelistRegex"), errors);
        }
    }

    private void validateWhitelistRegex(String regex, String path, List<String> errors) {
        if (regex.length() > RubricDefinitionValidator.MAX_WHITELIST_REGEX_LENGTH) {
            errors.add(path + ": must be at most " + RubricDefinitionValidator.MAX_WHITELIST_REGEX_LENGTH
                    + " characters");
            return;
        }
        try {
            Pattern.compile(regex);
        } catch (PatternSyntaxException e) {
            errors.add(path + ": invalid regular expression: " + firstLine(e.getMessage()));
        }
    }

    private void validateCustom(JsonNode params, String label, List<String> errors) {
        String customCheckId = text(params, "customCheckId");
        String className = text(params, "className");
        if (customCheckId == null && className == null) {
            errors.add(at(label) + ": CUSTOM requires parameters.customCheckId or parameters.className");
        } else if (!customCheckExecutor.canResolve(customCheckId, className)) {
            errors.add(at(label) + ": no CustomCheck plug-in found for " + (customCheckId != null
                    ? "customCheckId '" + shown(customCheckId) + "'"
                    : "className '" + shown(className) + "'"));
        }
        String path = text(params, "path");
        if (path != null) {
            validateFhirPath(path, at(label, "path"), errors);
        }
        validateMinMax(params, label, errors);
        validateCodeLength(params, label, errors);
    }

    /**
     * VALUESET carries two mutually exclusive modes in the same check type: direct mode (path +
     * valueSet, the original membership check) and combinator mode (parameters.checks + matchMode,
     * which combines child checks — of any type, VALUESET included — into a logical OR/AND without
     * needing a separate check type).
     */
    private void validateValueSet(JsonNode params, String label, List<String> errors, int depth) {
        JsonNode children = params != null ? params.get("checks") : null;
        if (children == null) {
            validateMembership(params, label, errors);
            return;
        }
        if (params.has("path") || params.has("valueSet") || params.has("system")) {
            errors.add(at(label) + ".parameters: cannot combine 'checks' (combinator mode) with "
                    + "'path'/'valueSet'/'system' (direct mode) in the same VALUESET check");
        }
        validateCombinator(params, children, label, errors, depth);
    }

    private void validateMembership(JsonNode params, String label, List<String> errors) {
        String path = text(params, "path");
        if (path == null) {
            errors.add(at(label) + ": VALUESET requires parameters.path");
        } else {
            validateFhirPath(path, at(label, "path"), errors);
        }
        String valueSet = text(params, "valueSet");
        if (valueSet == null) {
            errors.add(at(label) + ": VALUESET requires parameters.valueSet");
        } else if (!isCanonicalUrl(valueSet)) {
            errors.add(at(label, "valueSet") + ": " + CANONICAL_URL_RULE);
        }
        String system = text(params, "system");
        if (system != null && !isCanonicalUrl(system)) {
            errors.add(at(label, "system") + ": " + CANONICAL_URL_RULE);
        }
    }

    private void validateCombinator(JsonNode params, JsonNode children, String label, List<String> errors, int depth) {
        String matchMode = text(params, "matchMode");
        if (matchMode != null && !RubricDefinitionValidator.COMBINATOR_MATCH_MODES.contains(matchMode)) {
            errors.add(at(label, "matchMode") + ": must be one of " + RubricDefinitionValidator.COMBINATOR_MATCH_MODES
                    + " (got '" + shown(matchMode) + "')");
        }
        validateCodeLength(params, label, errors);

        if (!children.isArray() || children.isEmpty()) {
            errors.add(at(label) + ": VALUESET combinator mode requires a non-empty parameters.checks array");
            return;
        }
        if (depth >= RubricDefinitionValidator.MAX_COMBINATOR_DEPTH) {
            errors.add(at(label, "checks") + ": nesting depth exceeds max of "
                    + RubricDefinitionValidator.MAX_COMBINATOR_DEPTH);
            return;
        }
        if (children.size() > RubricDefinitionValidator.MAX_COMBINATOR_CHECKS) {
            errors.add(at(label, "checks") + ": at most " + RubricDefinitionValidator.MAX_COMBINATOR_CHECKS
                    + " branches are allowed");
        }
        for (int i = 0; i < children.size(); i++) {
            validateChild(children.get(i), label + ".checks[" + i + "]", errors, depth + 1);
        }
    }

    private void validateChild(JsonNode child, String label, List<String> errors, int depth) {
        if (!child.isObject()) {
            errors.add(at(label) + ": must be a JSON object");
            return;
        }
        child.fieldNames().forEachRemaining(key -> {
            if (!CHILD_CHECK_KEYS.contains(key)) {
                errors.add(at(label) + ": unknown property '" + shown(key) + "'");
            }
        });
        validateChildName(child, "dimension", PiqiDimension.values(), label, errors);
        validateChildName(child, "severityOverride", Severity.values(), label, errors);
        CheckType type = childType(child, label, errors);
        if (type == null) {
            return;
        }
        validateChildId(child, label, errors);
        validate(type, child.get("parameters"), label, errors, depth);
    }

    // Optional on a child, which otherwise takes its parent's. The executor also takes the parent's when it does not
    // know the name, so a wrong one has to be refused here.
    private void validateChildName(JsonNode child, String field, Enum<?>[] names, String label, List<String> errors) {
        if (child.hasNonNull(field)
                && Arrays.stream(names).noneMatch(name -> name.name().equals(child.get(field).asText()))) {
            errors.add(at(label) + "." + field + ": must be one of " + Arrays.toString(names)
                    + " (got " + shown(child.get(field)) + ")");
        }
    }

    /** The child's type, or null when it has none that is known, which is then one of the errors. */
    private CheckType childType(JsonNode child, String label, List<String> errors) {
        String type = text(child, "type");
        if (type == null) {
            errors.add(at(label) + ": type is required");
            return null;
        }
        try {
            return CheckType.valueOf(type);
        } catch (IllegalArgumentException e) {
            errors.add(at(label) + ": unknown type '" + shown(type) + "'");
            return null;
        }
    }

    private void validateChildId(JsonNode child, String label, List<String> errors) {
        String id = text(child, "id");
        if (!isTextOrAbsent(child.get("id"))) {
            errors.add(at(label) + ".id: must be text (got " + shown(child.get("id")) + ")");
        } else if (id == null) {
            errors.add(at(label) + ": id is required");
        } else if (!RubricDefinitionValidator.isValidId(id)) {
            // the same rule as a top-level check's own id; this id becomes part of the synthetic
            // checkLocalId ValueSetCheckExecutor builds for logging and finding traceability
            // (parent.id + "." + childId), so keep it consistent
            errors.add(RubricDefinitionValidator.idRuleBroken(at(label) + ".id"));
        }
    }

    private void rejectUnknownKeys(CheckType type, JsonNode params, String label, List<String> errors) {
        Set<String> allowed = ALLOWED_PARAMETER_KEYS.get(type);
        if (params == null || !params.isObject() || allowed == null) {
            return;
        }
        params.fieldNames().forEachRemaining(key -> {
            if (!allowed.contains(key)) {
                errors.add(at(label) + ".parameters: unknown property '" + shown(key) + "'");
            }
        });
    }

    private void validateTextParameters(JsonNode params, String label, List<String> errors) {
        if (params == null || !params.isObject()) {
            return;
        }
        params.fields().forEachRemaining(field -> {
            if (TEXT_PARAMETER_KEYS.contains(field.getKey())) {
                validateText(field.getValue(), at(label, field.getKey()), errors);
            }
        });
    }

    private void validateText(JsonNode value, String path, List<String> errors) {
        if (!isTextOrAbsent(value)) {
            errors.add(path + ": must be text (got " + shown(value) + ")");
        } else if (value.asText().length() > RubricDefinitionValidator.MAX_TEXT_PARAMETER_LENGTH) {
            errors.add(path + ": must be at most " + RubricDefinitionValidator.MAX_TEXT_PARAMETER_LENGTH
                    + " characters (got " + value.asText().length() + ")");
        }
    }

    // null, like a missing value, is left to the rule that says whether the value is required
    private static boolean isTextOrAbsent(JsonNode value) {
        return value == null || value.isNull() || value.isTextual();
    }

    private void validateFhirPath(String expression, String path, List<String> errors) {
        try {
            fhirPath.parse(expression);
        } catch (Exception e) {
            errors.add(path + ": invalid FHIRPath expression: " + firstLine(e.getMessage()));
        }
    }

    private void validateProfiles(JsonNode params, String label, List<String> errors) {
        JsonNode profiles = params != null ? params.get("profiles") : null;
        if (profiles == null) {
            return;
        }
        String path = at(label, "profiles");
        if (!profiles.isArray()) {
            errors.add(path + ": must be an array of canonical URLs");
            return;
        }
        if (profiles.isEmpty()) {
            errors.add(path + ": must not be empty when present");
            return;
        }
        if (profiles.size() > RubricDefinitionValidator.MAX_PROFILES) {
            errors.add(path + ": at most " + RubricDefinitionValidator.MAX_PROFILES + " profiles are allowed");
            return;
        }
        Set<String> seen = new HashSet<>();
        for (int i = 0; i < profiles.size(); i++) {
            JsonNode profile = profiles.get(i);
            if (!profile.isTextual() || !isCanonicalUrl(profile.asText())) {
                errors.add(path + "[" + i + "]: " + CANONICAL_URL_RULE);
            } else if (!seen.add(profile.asText())) {
                errors.add(path + ": duplicate profile '" + shown(profile.asText()) + "'");
            }
        }
    }

    private void validateMinMax(JsonNode params, String label, List<String> errors) {
        JsonNode min = params != null ? params.get("min") : null;
        JsonNode max = params != null ? params.get("max") : null;
        requireNumber(min, at(label, "min"), errors);
        requireNumber(max, at(label, "max"), errors);
        if (isNumber(min) && isNumber(max) && min.asDouble() > max.asDouble()) {
            errors.add(at(label) + ".parameters: min (" + min.asDouble()
                    + ") must be <= max (" + max.asDouble() + ")");
        }
    }

    private static void requireNumber(JsonNode value, String path, List<String> errors) {
        if (value != null && !value.isNumber()) {
            errors.add(path + ": must be a number");
        }
    }

    private static boolean isNumber(JsonNode value) {
        return value != null && value.isNumber();
    }

    private void validateCodeLength(JsonNode params, String label, List<String> errors) {
        // findings persist to rubric_finding.code varchar(128)
        String code = text(params, "code");
        if (code != null && code.length() > RubricDefinitionValidator.MAX_CODE_LENGTH) {
            errors.add(at(label, "code") + ": must be at most " + RubricDefinitionValidator.MAX_CODE_LENGTH
                    + " characters");
        }
    }

    // FHIR canonical URLs may carry a version suffix: http://host/ValueSet/x|1.0.0
    private static boolean isCanonicalUrl(String value) {
        String[] parts = value.split("\\|", -1);
        if (parts.length > 2 || (parts.length == 2 && parts[1].isBlank())) {
            return false;
        }
        try {
            return URI.create(parts[0]).isAbsolute();
        } catch (IllegalArgumentException e) {
            return false;
        }
    }

    private static String firstLine(String message) {
        if (message == null) {
            return "unparseable";
        }
        int newline = message.indexOf('\n');
        return newline >= 0 ? message.substring(0, newline).trim() : message.trim();
    }

    private static String text(JsonNode node, String field) {
        if (node == null) {
            return null;
        }
        String value = node.path(field).asText(null);
        return value == null || value.isBlank() ? null : value;
    }
}
