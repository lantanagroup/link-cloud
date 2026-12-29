package com.lantanagroup.link.validation.services.execution.executors;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.context.support.ConceptValidationOptions;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.context.support.ValidationSupportContext;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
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

        Pattern whitelist = null;
        if (params != null && params.hasNonNull("valueSetWhitelistRegex")) {
            try {
                whitelist = Pattern.compile(params.get("valueSetWhitelistRegex").asText());
            } catch (Exception e) {
                log.warn("TERMINOLOGY check {} has invalid valueSetWhitelistRegex: {}",
                        check.getCheckLocalId(), e.getMessage());
            }
        }

        Severity severity = check.getSeverityOverride() != null ? check.getSeverityOverride() : Severity.WARNING;
        ValidationSupportContext supportContext = new ValidationSupportContext(validationSupportChain);
        ConceptValidationOptions options = new ConceptValidationOptions();

        List<ExecutionContext.ResourceCodings> targets = context.getCodings(
                resource -> fhirContext.newTerser().getAllPopulatedChildElementsOfType(resource, Coding.class));
        CodeLookupWarmer.Failures failures = codeLookupWarmer.warm(lookups(targets, whitelist), options);

        log.debug("TERMINOLOGY check '{}': sweeping {} resource(s) for Coding elements; codes are validated through the ValidationSupportChain",
                check.getCheckLocalId(), targets.size());

        int checked = 0;
        int invalid = 0;
        int notEvaluated = 0;
        int skipped = 0;
        List<RawFinding> findings = new ArrayList<>();
        for (ExecutionContext.ResourceCodings target : targets) {
            IBaseResource resource = target.resource();
            for (Coding coding : target.codings()) {
                String system = coding.getSystem();
                String code = coding.getCode();
                if (system == null || system.isBlank() || code == null || code.isBlank()) {
                    continue;
                }
                if (whitelist != null && whitelist.matcher(system).matches()) {
                    log.debug("TERMINOLOGY check '{}': code {}|{} skipped (system matches valueSetWhitelistRegex)",
                            check.getCheckLocalId(), system, code);
                    skipped++;
                    continue;
                }

                checked++;
                IValidationSupport.CodeValidationResult result;
                try {
                    failures.throwOnce(new CodeLookup(system, code, coding.getDisplay(), null));
                    result = validationSupportChain.validateCode(supportContext, options, system, code, coding.getDisplay(), null);
                } catch (Exception e) {
                    log.debug("TERMINOLOGY check '{}': validateCode threw for {}|{} — skipping this code: {}",
                            check.getCheckLocalId(), system, code, e.getMessage());
                    skipped++;
                    continue;
                }
                if (result == null) {
                    log.debug("TERMINOLOGY check '{}': no validation support could answer for system {} (code {}) — SKIPPED (counts as pass)",
                            check.getCheckLocalId(), system, code);
                    skipped++;
                    continue;
                }
                if (result.isOk()) {
                    log.debug("TERMINOLOGY check '{}': code {}|{} (display '{}') on {} -> VALID",
                            check.getCheckLocalId(), system, code, coding.getDisplay(), FindingLocation.of(resource));
                } else if (UnresolvedBindingClassifier.isUnresolvable(result) && !validationSupportChain.isCodeSystemSupported(supportContext, system)) {
                    notEvaluated++;
                    log.debug("TERMINOLOGY check '{}': code system {} could not be resolved for code {} on {} -> NOT EVALUATED: {}",
                            check.getCheckLocalId(), system, code, FindingLocation.of(resource), result.getMessage());
                    findings.add(RawFinding.builder()
                            .checkLocalId(check.getCheckLocalId())
                            .dimension(check.getDimension())
                            .severity(Severity.INFORMATION)
                            .notEvaluated(true)
                            .code("binding-not-evaluated")
                            .message(String.format("Code system '%s' could not be resolved; code '%s' was not evaluated", system, code))
                            .location(FindingLocation.of(resource))
                            .expression(system + "|" + code)
                            .build());
                } else {
                    invalid++;
                    log.debug("TERMINOLOGY check '{}': code {}|{} (display '{}') on {} -> INVALID: {}",
                            check.getCheckLocalId(), system, code, coding.getDisplay(), FindingLocation.of(resource), result.getMessage());
                    String detail = result.getMessage() != null ? ": " + result.getMessage() : "";
                    findings.add(RawFinding.builder()
                            .checkLocalId(check.getCheckLocalId())
                            .dimension(check.getDimension())
                            .severity(severity)
                            .code("terminology-code-invalid")
                            .message(String.format("Code '%s' in system '%s' is not valid%s", code, system, detail))
                            .location(FindingLocation.of(resource))
                            .expression(system + "|" + code)
                            .build());
                }
            }
        }
        log.debug("TERMINOLOGY check '{}' done: {} coding(s) validated, {} invalid, {} not-evaluated, {} skipped -> {} finding(s)",
                check.getCheckLocalId(), checked, invalid, notEvaluated, skipped, findings.size());
        return findings;
    }

    /** The distinct codes the loop in execute asks the chain about; keep the two conditions in step. */
    private static Set<CodeLookup> lookups(List<ExecutionContext.ResourceCodings> targets, Pattern whitelist) {
        Set<CodeLookup> lookups = new LinkedHashSet<>();
        for (ExecutionContext.ResourceCodings target : targets) {
            for (Coding coding : target.codings()) {
                String system = coding.getSystem();
                String code = coding.getCode();
                if (system == null || system.isBlank() || code == null || code.isBlank()
                        || (whitelist != null && whitelist.matcher(system).matches())) {
                    continue;
                }
                lookups.add(new CodeLookup(system, code, coding.getDisplay(), null));
            }
        }
        return lookups;
    }

    private JsonNode parseParams(RubricCheck check) {
        if (check.getParametersJson() == null) return null;
        try {
            return CheckParameters.parse(objectMapper, check.getParametersJson());
        } catch (Exception e) {
            log.warn("TERMINOLOGY check {} has invalid parameters JSON: {}", check.getCheckLocalId(), e.getMessage());
            return null;
        }
    }

}
