package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.models.Semver;
import com.lantanagroup.link.validation.services.execution.executors.CustomCheckExecutor;
import com.lantanagroup.link.validation.utils.BoundedErrors;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Service;

import java.net.URI;
import java.util.Arrays;
import java.util.EnumSet;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import com.google.re2j.Pattern;
import com.google.re2j.PatternSyntaxException;

import static com.lantanagroup.link.validation.utils.BoundedErrors.shown;


@Service
public class RubricDefinitionValidator {

    public static final int MAX_CODE_LENGTH = 128;
    // A finding repeats the check's text (failureMessage, expression, path), once for every resource that fails it
    public static final int MAX_TEXT_PARAMETER_LENGTH = 4000;
    public static final int MAX_PROFILES = 20;
    private static final int MAX_SEMVER_LENGTH = RubricVersionPayloadDto.SEMVER_MAX_LENGTH;
    // the form of an id: a rubric's, a check's, and a combinator's checks'
    private static final Pattern ID = Pattern.compile(RubricVersionPayloadDto.ID_PATTERN);
    public static final int MAX_COMBINATOR_CHECKS = 20;
    public static final int MAX_COMBINATOR_DEPTH = 5;
    public static final Set<String> COMBINATOR_MATCH_MODES = Set.of("ANY", "ALL");
    /** The message when checks that are not part of a rubric break a rule ({@link #validateChecks}). */
    public static final String INVALID_CHECKS = "Invalid checks";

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

    // Self-named types must use their namesake dimension; FHIRPATH/CUSTOM are dimension-agnostic.
    private static final Map<CheckType, PiqiDimension> REQUIRED_DIMENSION_BY_TYPE = Map.of(
            CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE,
            CheckType.TERMINOLOGY, PiqiDimension.TERMINOLOGY,
            CheckType.VALUESET, PiqiDimension.TERMINOLOGY,
            CheckType.COMPLETENESS, PiqiDimension.COMPLETENESS,
            CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY,
            CheckType.CURRENCY, PiqiDimension.CURRENCY
    );

    private final CustomCheckExecutor customCheckExecutor;
    private final IFhirPath fhirPath;
    private final ScoringPolicyValidator scoringPolicyValidator;
    private final ApplicableContextValidator applicableContextValidator;
    private final int maxChecks;

    public RubricDefinitionValidator(CustomCheckExecutor customCheckExecutor,
                                     IFhirPath fhirPath,
                                     ScoringPolicyValidator scoringPolicyValidator,
                                     ApplicableContextValidator applicableContextValidator,
                                     @Value("${link.rubric.max-checks:200}") int maxChecks) {
        this.customCheckExecutor = customCheckExecutor;
        this.fhirPath = fhirPath;
        this.scoringPolicyValidator = scoringPolicyValidator;
        this.applicableContextValidator = applicableContextValidator;
        this.maxChecks = maxChecks;
    }

    /** The parameter keys a check of this type accepts; any other key is rejected. */
    public static Set<String> allowedParameterKeys(CheckType type) {
        return ALLOWED_PARAMETER_KEYS.getOrDefault(type, Set.of());
    }

    /** The dimension a check of this type must use, or null when it may use any the rubric declares. */
    public static PiqiDimension requiredDimension(CheckType type) {
        return REQUIRED_DIMENSION_BY_TYPE.get(type);
    }

    public int getMaxChecks() {
        return maxChecks;
    }

    /**
     * True when the id meets the rules for a rubric's id, which a check's id and the ids of a combinator's checks
     * meet too: {@link RubricVersionPayloadDto#ID_MIN_LENGTH} to {@link RubricVersionPayloadDto#ID_MAX_LENGTH}
     * characters in the form {@link RubricVersionPayloadDto#ID_PATTERN}, nothing trimmed.
     */
    public static boolean isValidId(String id) {
        return id != null
                && id.length() >= RubricVersionPayloadDto.ID_MIN_LENGTH
                && id.length() <= RubricVersionPayloadDto.ID_MAX_LENGTH
                && ID.matcher(id).matches();
    }

    private static String idRuleBroken(String field) {
        return field + ": must be " + RubricVersionPayloadDto.ID_MIN_LENGTH + " to " + RubricVersionPayloadDto.ID_MAX_LENGTH
                + " characters and " + RubricVersionPayloadDto.ID_RULE;
    }

    public void validate(RubricVersionPayloadDto payload) {
        List<String> errors = new BoundedErrors();

        if (payload.getId() == null || payload.getId().isBlank()) {
            errors.add("id: must not be blank");
        }
        validateSemver(payload.getSemver(), errors);

        validateDimensions(payload.getDimensions(), errors);

        if (payload.getChecks() == null || payload.getChecks().isEmpty()) {
            errors.add("checks: at least one check is required");
            throw new InvalidRubricDefinitionException("Invalid rubric definition", errors);
        }
        if (payload.getChecks().size() > maxChecks) {
            errors.add("checks: at most " + maxChecks + " checks are allowed (got " + payload.getChecks().size() + ")");
        }
        if (payload.getChecks().stream().noneMatch(CheckDto::isEnabled)) {
            errors.add("checks: at least one check must be enabled");
        }

        // (type, dimension, parameters) -> id of the first check seen with that definition.
        // two checks differing only by id/ordinal are almost certainly an authoring mistake
        validateEachCheck(payload.getChecks(), payload.getDimensions(), new HashMap<>(), errors);

        scoringPolicyValidator.validate(payload.getScoringPolicy(), errors);
        scoringPolicyValidator.validateWeights(payload.getScoringPolicy(), payload.getChecks(), errors);
        applicableContextValidator.validate(payload.getApplicableContext(), errors);

        if (!errors.isEmpty()) {
            throw new InvalidRubricDefinitionException("Invalid rubric definition", errors);
        }
    }

    /**
     * Checks a list of checks that is not part of a rubric, and the scoring policy to score them with, with the rules
     * a rubric's checks and policy must meet: how many checks there may be, ids and ordinals unique, the fields each
     * check needs, the dimension its type must use, its parameters, the policy, and the weights the policy allows.
     * The rules that only make sense for a whole rubric are not applied: the dimensions it declares, at least one
     * check enabled, and no two checks with the same definition.
     *
     * @throws InvalidRubricDefinitionException listing every rule broken, the policy's with the checks'
     */
    public void validateChecks(List<CheckDto> checks, JsonNode scoringPolicy) {
        List<String> errors = new BoundedErrors();
        if (checks == null || checks.isEmpty()) {
            errors.add("checks: at least one check is required");
        } else {
            if (checks.size() > maxChecks) {
                errors.add("checks: at most " + maxChecks + " checks are allowed (got " + checks.size() + ")");
            }
            validateEachCheck(checks, null, null, errors);
        }
        scoringPolicyValidator.validate(scoringPolicy, errors);
        scoringPolicyValidator.validateWeights(scoringPolicy, checks, errors);
        if (!errors.isEmpty()) {
            throw new InvalidRubricDefinitionException(INVALID_CHECKS, errors);
        }
    }

    /**
     * The rules every check meets, wherever it comes from.
     *
     * @param declaredDimensions the rubric's dimensions, which each check's must be one of; null to not check that
     * @param seenDefinitions    collects each definition seen so a repeat is refused; null to allow repeats
     */
    private void validateEachCheck(List<CheckDto> checks, List<PiqiDimension> declaredDimensions,
                                   Map<List<Object>, String> seenDefinitions, List<String> errors) {
        Set<String> seenIds = new HashSet<>();
        Set<Integer> seenOrdinals = new HashSet<>();
        for (CheckDto check : checks) {
            String label = check.getId() != null ? check.getId() : "<no id>";
            if (check.getId() == null || check.getId().isBlank()) {
                errors.add("checks[" + label + "]: id must not be blank");
            } else {
                if (!isValidId(check.getId())) {
                    errors.add(idRuleBroken("checks[" + label + "].id"));
                }
                if (!seenIds.add(check.getId())) {
                    errors.add("checks[" + label + "]: duplicate check id");
                }
            }
            // ordinal is optional (any number of checks can omit it) but explicit ones must be
            // unique, execution order is by ordinal and duplicates make it nondeterministic
            if (check.getOrdinal() != null) {
                if (check.getOrdinal() < 0) {
                    errors.add("checks[" + label + "]: ordinal must be >= 0");
                } else if (!seenOrdinals.add(check.getOrdinal())) {
                    errors.add("checks[" + label + "]: duplicate ordinal " + check.getOrdinal());
                }
            }
            if (check.getSeverityOverride() == null) {
                errors.add("checks[" + label + "]: severityOverride is required");
            }
            if (check.getType() == null) {
                errors.add("checks[" + label + "]: type is required");
                continue;
            }
            if (check.getDimension() == null) {
                errors.add("checks[" + label + "]: dimension is required");
            } else {
                if (declaredDimensions != null && !declaredDimensions.contains(check.getDimension())) {
                    errors.add("checks[" + label + "]: dimension " + check.getDimension()
                            + " is not declared in the rubric's dimensions");
                }
                PiqiDimension required = REQUIRED_DIMENSION_BY_TYPE.get(check.getType());
                if (required != null && check.getDimension() != required) {
                    errors.add("checks[" + label + "]: type " + check.getType()
                            + " must use dimension " + required + ", got " + check.getDimension());
                }
                if (seenDefinitions != null) {
                    String first = seenDefinitions.putIfAbsent(
                            Arrays.asList(check.getType(), check.getDimension(), check.getParameters()), label);
                    if (first != null) {
                        errors.add("checks[" + label + "]: duplicate of check '" + first
                                + "' (same type, dimension, and parameters)");
                    }
                }
            }
            validateParameters(check, label, errors);
        }
    }

    // checked explicitly (rather than relying solely on the DTO's @Size/@Pattern) so this
    // validator gives the same clear errors no matter how it's invoked
    private void validateSemver(String semver, List<String> errors) {
        if (semver == null || semver.isBlank()) {
            errors.add("semver: must not be blank");
            return;
        }
        if (semver.length() > MAX_SEMVER_LENGTH) {
            errors.add("semver: must be at most " + MAX_SEMVER_LENGTH + " characters (got " + semver.length() + ")");
            return;
        }
        try {
            if (Semver.parse(semver).isZero()) {
                errors.add("semver: '" + semver + "' is not allowed — 0.0.0 is reserved and cannot be registered");
            }
        } catch (IllegalArgumentException e) {
            errors.add("semver: " + e.getMessage());
        }
    }

    private void validateDimensions(List<PiqiDimension> dimensions, List<String> errors) {
        if (dimensions == null || dimensions.isEmpty()) {
            errors.add("dimensions: at least one dimension is required");
            return;
        }
        // immutable List.of collections throw NPE on contains(null), so probe by iteration
        boolean nullReported = false;
        Set<PiqiDimension> seen = EnumSet.noneOf(PiqiDimension.class);
        for (PiqiDimension dimension : dimensions) {
            if (dimension == null) {
                if (!nullReported) {
                    errors.add("dimensions: must not contain null entries");
                    nullReported = true;
                }
            } else if (!seen.add(dimension)) {
                errors.add("dimensions: duplicate dimension " + dimension);
            }
        }
    }

    public static final int MAX_WHITELIST_REGEX_LENGTH = 512;

    private void validateParameters(CheckDto check, String label, List<String> errors) {
        validateParameters(check, label, errors, 0);
    }

    private void validateParameters(CheckDto check, String label, List<String> errors, int depth) {
        JsonNode params = check.getParameters();
        if (params != null && !params.isNull() && !params.isObject()) {
            errors.add("checks[" + label + "].parameters: must be a JSON object");
            return;
        }
        rejectUnknownParameterKeys(check.getType(), params, label, errors);
        validateTextParameters(params, label, errors);

        switch (check.getType()) {
            case FHIRPATH, COMPLETENESS, PLAUSIBILITY, CURRENCY -> {
                String expression = text(params, "expression");
                if (expression == null) {
                    errors.add("checks[" + label + "]: " + check.getType() + " requires parameters.expression");
                } else {
                    validateFhirPath(expression, "checks[" + label + "].parameters.expression", errors);
                }
                validateCodeLength(params, label, errors);
            }
            case FHIR_CONFORMANCE -> validateProfiles(params, label, errors);
            case TERMINOLOGY -> {
                JsonNode validateCodings = params != null ? params.get("validateCodings") : null;
                if (validateCodings != null && !validateCodings.isBoolean()) {
                    errors.add("checks[" + label + "].parameters.validateCodings: must be a boolean");
                }
                String regex = text(params, "valueSetWhitelistRegex");
                if (regex != null) {
                    if (regex.length() > MAX_WHITELIST_REGEX_LENGTH) {
                        errors.add("checks[" + label + "].parameters.valueSetWhitelistRegex: must be at most "
                                + MAX_WHITELIST_REGEX_LENGTH + " characters");
                    } else {
                        try {
                            Pattern.compile(regex);
                        } catch (PatternSyntaxException e) {
                            errors.add("checks[" + label + "].parameters.valueSetWhitelistRegex: invalid regular expression: "
                                    + firstLine(e.getMessage()));
                        }
                    }
                }
            }
            case VALUESET -> validateValueSet(check, params, label, errors, depth);
            case CUSTOM -> {
                String customCheckId = text(params, "customCheckId");
                String className = text(params, "className");
                if (customCheckId == null && className == null) {
                    errors.add("checks[" + label + "]: CUSTOM requires parameters.customCheckId or parameters.className");
                } else if (!customCheckExecutor.canResolve(customCheckId, className)) {
                    errors.add("checks[" + label + "]: no CustomCheck plug-in found for "
                            + (customCheckId != null ? "customCheckId '" + shown(customCheckId) + "'" : "className '" + shown(className) + "'"));
                }
                String path = text(params, "path");
                if (path != null) {
                    validateFhirPath(path, "checks[" + label + "].parameters.path", errors);
                }
                validateMinMax(params, label, errors);
                validateCodeLength(params, label, errors);
            }
            default -> { }
        }
    }

    /**
     * VALUESET carries two mutually exclusive modes in the same check type: direct mode (path +
     * valueSet, the original membership check) and combinator mode (parameters.checks + matchMode,
     * which combines child checks ΓÇö of any type, VALUESET included ΓÇö into a logical OR/AND without
     * needing a separate check type).
     */
    private void validateValueSet(CheckDto check, JsonNode params, String label, List<String> errors, int depth) {
        JsonNode children = params != null ? params.get("checks") : null;
        if (children != null) {
            if (params.has("path") || params.has("valueSet") || params.has("system")) {
                errors.add("checks[" + label + "].parameters: cannot combine 'checks' (combinator mode) with "
                        + "'path'/'valueSet'/'system' (direct mode) in the same VALUESET check");
            }
            validateValueSetCombinator(check, params, children, label, errors, depth);
            return;
        }

        String path = text(params, "path");
        if (path == null) {
            errors.add("checks[" + label + "]: VALUESET requires parameters.path");
        } else {
            validateFhirPath(path, "checks[" + label + "].parameters.path", errors);
        }
        String valueSet = text(params, "valueSet");
        if (valueSet == null) {
            errors.add("checks[" + label + "]: VALUESET requires parameters.valueSet");
        } else if (!isCanonicalUrl(valueSet)) {
            errors.add("checks[" + label + "].parameters.valueSet: must be a canonical URL (absolute URI, optionally versioned with |version)");
        }
        String system = text(params, "system");
        if (system != null && !isCanonicalUrl(system)) {
            errors.add("checks[" + label + "].parameters.system: must be a canonical URL (absolute URI, optionally versioned with |version)");
        }
    }

    private void validateValueSetCombinator(CheckDto check, JsonNode params, JsonNode children, String label,
                                             List<String> errors, int depth) {
        String matchMode = text(params, "matchMode");
        if (matchMode != null && !COMBINATOR_MATCH_MODES.contains(matchMode)) {
            errors.add("checks[" + label + "].parameters.matchMode: must be one of " + COMBINATOR_MATCH_MODES
                    + " (got '" + shown(matchMode) + "')");
        }
        validateCodeLength(params, label, errors);

        if (!children.isArray() || children.isEmpty()) {
            errors.add("checks[" + label + "]: VALUESET combinator mode requires a non-empty parameters.checks array");
            return;
        }
        if (depth >= MAX_COMBINATOR_DEPTH) {
            errors.add("checks[" + label + "].parameters.checks: nesting depth exceeds max of " + MAX_COMBINATOR_DEPTH);
            return;
        }
        if (children.size() > MAX_COMBINATOR_CHECKS) {
            errors.add("checks[" + label + "].parameters.checks: at most " + MAX_COMBINATOR_CHECKS + " branches are allowed");
        }
        for (int i = 0; i < children.size(); i++) {
            String childLabel = label + ".checks[" + i + "]";
            JsonNode child = children.get(i);
            if (!child.isObject()) {
                errors.add("checks[" + childLabel + "]: must be a JSON object");
                continue;
            }
            child.fieldNames().forEachRemaining(key -> {
                if (!CHILD_CHECK_KEYS.contains(key)) {
                    errors.add("checks[" + childLabel + "]: unknown property '" + shown(key) + "'");
                }
            });
            validateChildName(child, "dimension", PiqiDimension.values(), childLabel, errors);
            validateChildName(child, "severityOverride", Severity.values(), childLabel, errors);
            String childTypeText = child.path("type").asText(null);
            if (childTypeText == null || childTypeText.isBlank()) {
                errors.add("checks[" + childLabel + "]: type is required");
                continue;
            }
            CheckType childType;
            try {
                childType = CheckType.valueOf(childTypeText);
            } catch (IllegalArgumentException e) {
                errors.add("checks[" + childLabel + "]: unknown type '" + shown(childTypeText) + "'");
                continue;
            }
            String childId = child.path("id").asText(null);
            if (!isTextOrAbsent(child.get("id"))) {
                errors.add("checks[" + childLabel + "].id: must be text (got " + shown(child.get("id")) + ")");
            } else if (childId == null || childId.isBlank()) {
                errors.add("checks[" + childLabel + "]: id is required");
            } else if (!isValidId(childId)) {
                // the same rule as a top-level check's own id; this id becomes part of the synthetic
                // checkLocalId ValueSetCheckExecutor builds for logging and finding traceability
                // (parent.id + "." + childId), so keep it consistent
                errors.add(idRuleBroken("checks[" + childLabel + "].id"));
            }

            CheckDto syntheticChild = new CheckDto();
            syntheticChild.setId(check.getId() + "." + (childId != null ? childId : i));
            syntheticChild.setType(childType);
            syntheticChild.setParameters(child.get("parameters"));
            validateParameters(syntheticChild, childLabel, errors, depth + 1);
        }
    }

    // Optional on a child, which otherwise takes its parent's. The executor also takes the parent's when it does not
    // know the name, so a wrong one has to be refused here.
    private void validateChildName(JsonNode child, String field, Enum<?>[] names, String childLabel, List<String> errors) {
        if (child.hasNonNull(field)
                && Arrays.stream(names).noneMatch(name -> name.name().equals(child.get(field).asText()))) {
            errors.add("checks[" + childLabel + "]." + field + ": must be one of " + Arrays.toString(names)
                    + " (got " + shown(child.get(field)) + ")");
        }
    }

    private void rejectUnknownParameterKeys(CheckType type, JsonNode params, String label, List<String> errors) {
        if (params == null || !params.isObject()) {
            return;
        }
        Set<String> allowed = ALLOWED_PARAMETER_KEYS.get(type);
        if (allowed == null) {
            return;
        }
        params.fieldNames().forEachRemaining(key -> {
            if (!allowed.contains(key)) {
                errors.add("checks[" + label + "].parameters: unknown property '" + shown(key) + "'");
            }
        });
    }

    private void validateTextParameters(JsonNode params, String label, List<String> errors) {
        if (params == null || !params.isObject()) {
            return;
        }
        params.fields().forEachRemaining(field -> {
            if (TEXT_PARAMETER_KEYS.contains(field.getKey()) && !isTextOrAbsent(field.getValue())) {
                errors.add("checks[" + label + "].parameters." + field.getKey() + ": must be text (got "
                        + shown(field.getValue()) + ")");
            } else if (TEXT_PARAMETER_KEYS.contains(field.getKey())
                    && field.getValue().asText().length() > MAX_TEXT_PARAMETER_LENGTH) {
                errors.add("checks[" + label + "].parameters." + field.getKey() + ": must be at most "
                        + MAX_TEXT_PARAMETER_LENGTH + " characters (got " + field.getValue().asText().length() + ")");
            }
        });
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
        if (!profiles.isArray()) {
            errors.add("checks[" + label + "].parameters.profiles: must be an array of canonical URLs");
            return;
        }
        if (profiles.isEmpty()) {
            errors.add("checks[" + label + "].parameters.profiles: must not be empty when present");
            return;
        }
        if (profiles.size() > MAX_PROFILES) {
            errors.add("checks[" + label + "].parameters.profiles: at most " + MAX_PROFILES + " profiles are allowed");
            return;
        }
        Set<String> seen = new HashSet<>();
        for (int i = 0; i < profiles.size(); i++) {
            JsonNode profile = profiles.get(i);
            if (!profile.isTextual() || !isCanonicalUrl(profile.asText())) {
                errors.add("checks[" + label + "].parameters.profiles[" + i
                        + "]: must be a canonical URL (absolute URI, optionally versioned with |version)");
            } else if (!seen.add(profile.asText())) {
                errors.add("checks[" + label + "].parameters.profiles: duplicate profile '" + shown(profile.asText()) + "'");
            }
        }
    }

    private void validateMinMax(JsonNode params, String label, List<String> errors) {
        JsonNode min = params != null ? params.get("min") : null;
        JsonNode max = params != null ? params.get("max") : null;
        boolean minValid = true;
        boolean maxValid = true;
        if (min != null && !min.isNumber()) {
            errors.add("checks[" + label + "].parameters.min: must be a number");
            minValid = false;
        }
        if (max != null && !max.isNumber()) {
            errors.add("checks[" + label + "].parameters.max: must be a number");
            maxValid = false;
        }
        if (min != null && max != null && minValid && maxValid && min.asDouble() > max.asDouble()) {
            errors.add("checks[" + label + "].parameters: min (" + min.asDouble()
                    + ") must be <= max (" + max.asDouble() + ")");
        }
    }

    private void validateCodeLength(JsonNode params, String label, List<String> errors) {
        // findings persist to rubric_finding.code varchar(128)
        String code = text(params, "code");
        if (code != null && code.length() > MAX_CODE_LENGTH) {
            errors.add("checks[" + label + "].parameters.code: must be at most " + MAX_CODE_LENGTH + " characters");
        }
    }

    // FHIR canonical URLs may carry a version suffix: http://host/ValueSet/x|1.0.0
    private boolean isCanonicalUrl(String value) {
        String[] parts = value.split("\\|", -1);
        if (parts.length > 2) {
            return false;
        }
        if (parts.length == 2 && parts[1].isBlank()) {
            return false;
        }
        try {
            URI uri = URI.create(parts[0]);
            return uri.isAbsolute();
        } catch (IllegalArgumentException e) {
            return false;
        }
    }

    private String firstLine(String message) {
        if (message == null) {
            return "unparseable";
        }
        int newline = message.indexOf('\n');
        return newline >= 0 ? message.substring(0, newline).trim() : message.trim();
    }

    private String text(JsonNode params, String field) {
        if (params == null) return null;
        String value = params.path(field).asText(null);
        return value == null || value.isBlank() ? null : value;
    }
}
