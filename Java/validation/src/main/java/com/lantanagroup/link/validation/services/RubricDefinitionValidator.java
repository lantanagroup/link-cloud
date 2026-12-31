package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.models.Semver;
import com.lantanagroup.link.validation.services.execution.executors.CustomCheckExecutor;
import com.lantanagroup.link.validation.utils.BoundedErrors;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Service;

import java.util.Arrays;
import java.util.EnumSet;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import com.google.re2j.Pattern;

import static com.lantanagroup.link.validation.services.CheckParametersValidator.at;


@Service
public class RubricDefinitionValidator {

    public static final int MAX_CODE_LENGTH = 128;
    // A finding repeats the check's text (failureMessage, expression, path), once for every resource that fails it
    public static final int MAX_TEXT_PARAMETER_LENGTH = 4000;
    public static final int MAX_PROFILES = 20;
    public static final int MAX_WHITELIST_REGEX_LENGTH = 512;
    private static final int MAX_SEMVER_LENGTH = RubricVersionPayloadDto.SEMVER_MAX_LENGTH;
    // the form of an id: a rubric's, a check's, and a combinator's checks'
    private static final Pattern ID = Pattern.compile(RubricVersionPayloadDto.ID_PATTERN);
    public static final int MAX_COMBINATOR_CHECKS = 20;
    public static final int MAX_COMBINATOR_DEPTH = 5;
    public static final Set<String> COMBINATOR_MATCH_MODES = Set.of("ANY", "ALL");
    /** The message when checks that are not part of a rubric break a rule ({@link #validateChecks}). */
    public static final String INVALID_CHECKS = "Invalid checks";

    // Self-named types must use their namesake dimension; FHIRPATH/CUSTOM are dimension-agnostic.
    private static final Map<CheckType, PiqiDimension> REQUIRED_DIMENSION_BY_TYPE = Map.of(
            CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE,
            CheckType.TERMINOLOGY, PiqiDimension.TERMINOLOGY,
            CheckType.VALUESET, PiqiDimension.TERMINOLOGY,
            CheckType.COMPLETENESS, PiqiDimension.COMPLETENESS,
            CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY,
            CheckType.CURRENCY, PiqiDimension.CURRENCY
    );

    private final CheckParametersValidator parametersValidator;
    private final ScoringPolicyValidator scoringPolicyValidator;
    private final ApplicableContextValidator applicableContextValidator;
    private final int maxChecks;

    public RubricDefinitionValidator(CustomCheckExecutor customCheckExecutor,
                                     IFhirPath fhirPath,
                                     ScoringPolicyValidator scoringPolicyValidator,
                                     ApplicableContextValidator applicableContextValidator,
                                     @Value("${link.rubric.max-checks:200}") int maxChecks) {
        this.parametersValidator = new CheckParametersValidator(customCheckExecutor, fhirPath);
        this.scoringPolicyValidator = scoringPolicyValidator;
        this.applicableContextValidator = applicableContextValidator;
        this.maxChecks = maxChecks;
    }

    /** The parameter keys a check of this type accepts; any other key is rejected. */
    public static Set<String> allowedParameterKeys(CheckType type) {
        return CheckParametersValidator.allowedKeys(type);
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

    static String idRuleBroken(String field) {
        return field + ": must be " + RubricVersionPayloadDto.ID_MIN_LENGTH + " to "
                + RubricVersionPayloadDto.ID_MAX_LENGTH + " characters and " + RubricVersionPayloadDto.ID_RULE;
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
            validateId(check.getId(), label, seenIds, errors);
            validateOrdinal(check.getOrdinal(), label, seenOrdinals, errors);
            if (check.getSeverityOverride() == null) {
                errors.add(at(label) + ": severityOverride is required");
            }
            if (check.getType() == null) {
                errors.add(at(label) + ": type is required");
                continue;
            }
            if (check.getDimension() == null) {
                errors.add(at(label) + ": dimension is required");
            } else {
                validateDimension(check, label, declaredDimensions, errors);
                rejectRepeatedDefinition(check, label, seenDefinitions, errors);
            }
            parametersValidator.validate(check.getType(), check.getParameters(), label, errors);
        }
    }

    private static void validateId(String id, String label, Set<String> seenIds, List<String> errors) {
        if (id == null || id.isBlank()) {
            errors.add(at(label) + ": id must not be blank");
            return;
        }
        if (!isValidId(id)) {
            errors.add(idRuleBroken(at(label) + ".id"));
        }
        if (!seenIds.add(id)) {
            errors.add(at(label) + ": duplicate check id");
        }
    }

    // ordinal is optional (any number of checks can omit it) but explicit ones must be
    // unique, execution order is by ordinal and duplicates make it nondeterministic
    private static void validateOrdinal(Integer ordinal, String label, Set<Integer> seenOrdinals,
                                        List<String> errors) {
        if (ordinal == null) {
            return;
        }
        if (ordinal < 0) {
            errors.add(at(label) + ": ordinal must be >= 0");
        } else if (!seenOrdinals.add(ordinal)) {
            errors.add(at(label) + ": duplicate ordinal " + ordinal);
        }
    }

    private static void validateDimension(CheckDto check, String label, List<PiqiDimension> declaredDimensions,
                                          List<String> errors) {
        PiqiDimension dimension = check.getDimension();
        if (declaredDimensions != null && !declaredDimensions.contains(dimension)) {
            errors.add(at(label) + ": dimension " + dimension + " is not declared in the rubric's dimensions");
        }
        PiqiDimension required = REQUIRED_DIMENSION_BY_TYPE.get(check.getType());
        if (required != null && dimension != required) {
            errors.add(at(label) + ": type " + check.getType()
                    + " must use dimension " + required + ", got " + dimension);
        }
    }

    private static void rejectRepeatedDefinition(CheckDto check, String label,
                                                 Map<List<Object>, String> seenDefinitions, List<String> errors) {
        if (seenDefinitions == null) {
            return;
        }
        String first = seenDefinitions.putIfAbsent(
                Arrays.asList(check.getType(), check.getDimension(), check.getParameters()), label);
        if (first != null) {
            errors.add(at(label) + ": duplicate of check '" + first + "' (same type, dimension, and parameters)");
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
}
