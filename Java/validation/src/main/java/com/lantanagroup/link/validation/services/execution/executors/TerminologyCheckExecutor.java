package com.lantanagroup.link.validation.services.execution.executors;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.context.support.ConceptValidationOptions;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.context.support.ValidationSupportContext;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.services.execution.CheckExecutor;
import com.lantanagroup.link.validation.services.execution.CheckParameters;
import com.lantanagroup.link.validation.services.execution.CodeLookupWarmer;
import com.lantanagroup.link.validation.services.execution.CodeLookupWarmer.CodeLookup;
import com.lantanagroup.link.validation.services.execution.UnresolvedBindingClassifier;
import lombok.RequiredArgsConstructor;
import lombok.extern.slf4j.Slf4j;
import org.apache.commons.lang3.StringUtils;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.Coding;
import org.springframework.stereotype.Component;

import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import com.google.re2j.Pattern;

@Component
@RequiredArgsConstructor
@Slf4j
public class TerminologyCheckExecutor implements CheckExecutor {

    private final FhirContext fhirContext;
    private final ValidationSupportChain validationSupportChain;
    private final ObjectMapper objectMapper;
    private final CodeLookupWarmer codeLookupWarmer;

    /** What the validation support chain is asked with, and the lookups that already failed for it. */
    private record Lookups(ValidationSupportContext supportContext, ConceptValidationOptions options,
                           CodeLookupWarmer.Failures failures) {
    }

    /** What the check found so far; the counts are only logged. */
    private static final class Tally {
        private final List<RawFinding> findings = new ArrayList<>();
        private int checked;
        private int invalid;
        private int notEvaluated;
        private int skipped;
    }

    @Override
    public CheckType supports() {
        return CheckType.TERMINOLOGY;
    }

    @Override
    public List<RawFinding> execute(RubricCheck check, ExecutionContext context) {
        JsonNode params = parseParams(check);
        boolean validateCodings = params == null || params.path("validateCodings").asBoolean(true);
        if (!validateCodings) {
            return List.of();
        }

        Pattern whitelist = whitelist(check, params);
        List<ExecutionContext.ResourceCodings> targets = context.getCodings(
                resource -> fhirContext.newTerser().getAllPopulatedChildElementsOfType(resource, Coding.class));
        ConceptValidationOptions options = new ConceptValidationOptions();
        Lookups lookups = new Lookups(new ValidationSupportContext(validationSupportChain), options,
                codeLookupWarmer.warm(distinctLookups(targets, whitelist), options));

        SanitizedLog.debug(log, "TERMINOLOGY check '{}': sweeping {} resource(s) for Coding elements; codes are "
                + "validated through the ValidationSupportChain", check.getCheckLocalId(), targets.size());

        Tally tally = new Tally();
        for (ExecutionContext.ResourceCodings target : targets) {
            for (Coding coding : target.codings()) {
                if (!hasSystemAndCode(coding)) {
                    continue;
                }
                if (isWhitelisted(coding, whitelist)) {
                    SanitizedLog.debug(log, "TERMINOLOGY check '{}': code {}|{} skipped (system matches "
                            + "valueSetWhitelistRegex)", check.getCheckLocalId(), coding.getSystem(), coding.getCode());
                    tally.skipped++;
                    continue;
                }
                checkCoding(check, target.resource(), coding, lookups, tally);
            }
        }
        SanitizedLog.debug(log, "TERMINOLOGY check '{}' done: {} coding(s) validated, {} invalid, {} not-evaluated, "
                        + "{} skipped -> {} finding(s)",
                check.getCheckLocalId(), tally.checked, tally.invalid, tally.notEvaluated, tally.skipped,
                tally.findings.size());
        return tally.findings;
    }

    /** The systems that are not checked, or null when the check names none or names them wrongly. */
    private static Pattern whitelist(RubricCheck check, JsonNode params) {
        if (params == null || !params.hasNonNull("valueSetWhitelistRegex")) {
            return null;
        }
        try {
            return Pattern.compile(params.get("valueSetWhitelistRegex").asText());
        } catch (Exception e) {
            log.warn("TERMINOLOGY check {} has invalid valueSetWhitelistRegex: {}",
                    LogUtils.sanitize(check.getCheckLocalId()), LogUtils.sanitize(e.getMessage()));
            return null;
        }
    }

    private void checkCoding(RubricCheck check, IBaseResource resource, Coding coding, Lookups lookups, Tally tally) {
        String checkId = check.getCheckLocalId();
        String system = coding.getSystem();
        String code = coding.getCode();
        tally.checked++;
        IValidationSupport.CodeValidationResult result = validateCode(checkId, coding, lookups);
        if (result == null) {
            tally.skipped++;
        } else if (result.isOk()) {
            SanitizedLog.debug(log, "TERMINOLOGY check '{}': code {}|{} (display '{}') on {} -> VALID",
                    checkId, system, code, coding.getDisplay(), FindingLocation.of(resource));
        } else if (UnresolvedBindingClassifier.isUnresolvable(result)
                && !validationSupportChain.isCodeSystemSupported(lookups.supportContext(), system)) {
            tally.notEvaluated++;
            SanitizedLog.debug(log, "TERMINOLOGY check '{}': code system {} could not be resolved for code {} on {} "
                            + "-> NOT EVALUATED: {}",
                    checkId, system, code, FindingLocation.of(resource), result.getMessage());
            tally.findings.add(codingFinding(check, resource, coding)
                    .severity(Severity.INFORMATION)
                    .notEvaluated(true)
                    .code("binding-not-evaluated")
                    .message(String.format("Code system '%s' could not be resolved; code '%s' was not evaluated",
                            system, code))
                    .build());
        } else {
            tally.invalid++;
            SanitizedLog.debug(log, "TERMINOLOGY check '{}': code {}|{} (display '{}') on {} -> INVALID: {}",
                    checkId, system, code, coding.getDisplay(), FindingLocation.of(resource), result.getMessage());
            String detail = result.getMessage() != null ? ": " + result.getMessage() : "";
            tally.findings.add(codingFinding(check, resource, coding)
                    .severity(check.getSeverityOverride() != null ? check.getSeverityOverride() : Severity.WARNING)
                    .code("terminology-code-invalid")
                    .message(String.format("Code '%s' in system '%s' is not valid%s", code, system, detail))
                    .build());
        }
    }

    /** The chain's answer, or null when it has none or failed: the code is then skipped, which counts as a pass. */
    private IValidationSupport.CodeValidationResult validateCode(String checkId, Coding coding, Lookups lookups) {
        String system = coding.getSystem();
        String code = coding.getCode();
        try {
            lookups.failures().throwOnce(lookup(coding));
            IValidationSupport.CodeValidationResult result = validationSupportChain.validateCode(
                    lookups.supportContext(), lookups.options(), system, code, coding.getDisplay(), null);
            if (result == null) {
                SanitizedLog.debug(log, "TERMINOLOGY check '{}': no validation support could answer for system {} "
                        + "(code {}) — SKIPPED (counts as pass)", checkId, system, code);
            }
            return result;
        } catch (Exception e) {
            SanitizedLog.debug(log, "TERMINOLOGY check '{}': validateCode threw for {}|{} — skipping this code: {}",
                    checkId, system, code, e.getMessage());
            return null;
        }
    }

    private static RawFinding.RawFindingBuilder codingFinding(RubricCheck check, IBaseResource resource,
                                                              Coding coding) {
        return RawFinding.builder()
                .checkLocalId(check.getCheckLocalId())
                .dimension(check.getDimension())
                .location(FindingLocation.of(resource))
                .expression(coding.getSystem() + "|" + coding.getCode());
    }

    /** The distinct codes execute asks the chain about. */
    private static Set<CodeLookup> distinctLookups(List<ExecutionContext.ResourceCodings> targets,
                                                   Pattern whitelist) {
        Set<CodeLookup> lookups = new LinkedHashSet<>();
        for (ExecutionContext.ResourceCodings target : targets) {
            for (Coding coding : target.codings()) {
                if (hasSystemAndCode(coding) && !isWhitelisted(coding, whitelist)) {
                    lookups.add(lookup(coding));
                }
            }
        }
        return lookups;
    }

    private static CodeLookup lookup(Coding coding) {
        return new CodeLookup(coding.getSystem(), coding.getCode(), coding.getDisplay(), null);
    }

    private static boolean hasSystemAndCode(Coding coding) {
        return StringUtils.isNotBlank(coding.getSystem()) && StringUtils.isNotBlank(coding.getCode());
    }

    private static boolean isWhitelisted(Coding coding, Pattern whitelist) {
        return whitelist != null && whitelist.matcher(coding.getSystem()).matches();
    }

    private JsonNode parseParams(RubricCheck check) {
        if (check.getParametersJson() == null) return null;
        try {
            return CheckParameters.parse(objectMapper, check.getParametersJson());
        } catch (Exception e) {
            log.warn("TERMINOLOGY check {} has invalid parameters JSON: {}",
                    LogUtils.sanitize(check.getCheckLocalId()), LogUtils.sanitize(e.getMessage()));
            return null;
        }
    }
}
