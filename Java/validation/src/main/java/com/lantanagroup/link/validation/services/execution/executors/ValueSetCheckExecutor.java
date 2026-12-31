package com.lantanagroup.link.validation.services.execution.executors;

import java.util.Locale;
import ca.uhn.fhir.context.support.ConceptValidationOptions;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.context.support.ValidationSupportContext;
import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.services.execution.CheckExecutor;
import com.lantanagroup.link.validation.services.execution.CheckExecutorRegistry;
import com.lantanagroup.link.validation.services.execution.CheckParameters;
import com.lantanagroup.link.validation.services.execution.CodeLookupWarmer;
import com.lantanagroup.link.validation.services.execution.CodeLookupWarmer.CodeLookup;
import com.lantanagroup.link.validation.services.execution.UnresolvedBindingClassifier;
import lombok.RequiredArgsConstructor;
import lombok.extern.slf4j.Slf4j;
import org.apache.commons.lang3.StringUtils;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.hl7.fhir.instance.model.api.IBase;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.instance.model.api.IPrimitiveType;
import org.hl7.fhir.r4.model.CodeableConcept;
import org.hl7.fhir.r4.model.Coding;
import org.springframework.beans.factory.ObjectProvider;
import org.springframework.stereotype.Component;

import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.stream.Collectors;

/**
 * VALUESET carries two modes in the same check type. Direct mode (path + valueSet) does the
 * original FHIRPath-then-membership check. Combinator mode (parameters.checks + matchMode) instead
 * combines several child checks — of any type, VALUESET included — into a single logical OR
 * (matchMode ANY) or AND (matchMode ALL), dispatching each child back through the same
 * {@link CheckExecutorRegistry}. This is how "or"/"and" across checks (e.g. a VALUESET branch that
 * may be unresolvable, OR'd with a literal-code FHIRPATH workaround) becomes expressible in a
 * rubric without a dedicated combinator check type.
 */
@Component
@RequiredArgsConstructor
@Slf4j
public class ValueSetCheckExecutor implements CheckExecutor {

    private final IFhirPath fhirPath;
    private final ValidationSupportChain validationSupportChain;
    private final ObjectMapper objectMapper;
    // ObjectProvider breaks the cycle: registry <- executors (including this one) <- registry
    private final ObjectProvider<CheckExecutorRegistry> registryProvider;
    private final CodeLookupWarmer codeLookupWarmer;

    /** A direct mode check, with its parameters read. */
    private record Membership(RubricCheck check, String path, String valueSet, String fallbackSystem,
                              Severity severity) {
    }

    /** What the path selected from one resource. */
    private record Selected(IBaseResource resource, List<String[]> codes) {
    }

    /** What the validation support chain is asked with, and the lookups that already failed for it. */
    private record Lookups(ValidationSupportContext supportContext, ConceptValidationOptions options,
                           CodeLookupWarmer.Failures failures) {
    }

    /** What a direct mode check found so far; the counts are only logged. */
    private static final class Tally {
        private final List<RawFinding> findings = new ArrayList<>();
        private int checked;
        private int notMember;
        private int notEvaluated;
        private int skipped;
    }

    private enum MatchMode { ANY, ALL }

    private enum BranchOutcome { PASSED, FAILED, INCONCLUSIVE }

    @Override
    public CheckType supports() {
        return CheckType.VALUESET;
    }

    @Override
    public List<RawFinding> execute(RubricCheck check, ExecutionContext context) {
        JsonNode params = parseParams(check);
        if (params == null) {
            log.warn("VALUESET check {} missing parameters", LogUtils.sanitize(check.getCheckLocalId()));
            return List.of();
        }
        JsonNode checksNode = params.path("checks");
        if (checksNode.isArray() && !checksNode.isEmpty()) {
            return executeCombinator(check, context, params, checksNode);
        }
        return executeDirect(check, context, params);
    }

    private List<RawFinding> executeDirect(RubricCheck check, ExecutionContext context, JsonNode params) {
        String path = params.path("path").asText(null);
        String valueSet = params.path("valueSet").asText(null);
        if (StringUtils.isBlank(path) || StringUtils.isBlank(valueSet)) {
            log.warn("VALUESET check {} requires both 'path' and 'valueSet'",
                    LogUtils.sanitize(check.getCheckLocalId()));
            return List.of();
        }
        Membership membership = new Membership(check, path, valueSet, params.path("system").asText(null),
                check.getSeverityOverride() != null ? check.getSeverityOverride() : Severity.ERROR);

        List<IBaseResource> targets = targets(context, path);
        SanitizedLog.debug(log, "VALUESET check '{}': evaluating FHIRPath '{}' on {} resource(s), then checking "
                        + "membership in value set {} via the ValidationSupportChain",
                check.getCheckLocalId(), path, targets.size(), valueSet);

        List<Selected> selected = new ArrayList<>();
        Set<CodeLookup> distinctLookups = new LinkedHashSet<>();
        for (IBaseResource resource : targets) {
            List<String[]> codes = selectCodes(membership, resource);
            codes.forEach(code -> distinctLookups.add(new CodeLookup(code[0], code[1], null, valueSet)));
            selected.add(new Selected(resource, codes));
        }

        ConceptValidationOptions options = new ConceptValidationOptions().setInferSystem(true);
        Lookups lookups = new Lookups(new ValidationSupportContext(validationSupportChain), options,
                codeLookupWarmer.warm(distinctLookups, options));
        Tally tally = new Tally();
        for (Selected selection : selected) {
            for (String[] code : selection.codes()) {
                checkMembership(membership, selection.resource(), code[0], code[1], lookups, tally);
            }
        }
        SanitizedLog.debug(log, "VALUESET check '{}' done: {} code(s) checked against {}, {} not-a-member, "
                        + "{} not-evaluated, {} skipped -> {} finding(s)",
                check.getCheckLocalId(), tally.checked, valueSet, tally.notMember, tally.notEvaluated, tally.skipped,
                tally.findings.size());
        return tally.findings;
    }

    /** The codes the path selects from the resource, as extractCodes gives them; those without a code are left out. */
    private List<String[]> selectCodes(Membership membership, IBaseResource resource) {
        String path = membership.path();
        List<IBase> nodes;
        try {
            nodes = fhirPath.evaluate(resource, path, IBase.class);
        } catch (Exception e) {
            SanitizedLog.debug(log, "VALUESET path '{}' did not evaluate on {}: {}",
                    path, resource.fhirType(), e.getMessage());
            return List.of();
        }
        if (!nodes.isEmpty()) {
            SanitizedLog.debug(log, "VALUESET check '{}': FHIRPath '{}' matched {} node(s) on {}",
                    membership.check().getCheckLocalId(), path, nodes.size(), resource.fhirType());
        }
        return nodes.stream()
                .flatMap(node -> extractCodes(node, membership.fallbackSystem()).stream())
                .filter(code -> StringUtils.isNotBlank(code[1]))
                .toList();
    }

    private void checkMembership(Membership membership, IBaseResource resource, String system, String code,
                                 Lookups lookups, Tally tally) {
        String checkId = membership.check().getCheckLocalId();
        String valueSet = membership.valueSet();
        tally.checked++;
        IValidationSupport.CodeValidationResult result = validateCode(membership, system, code, lookups);
        if (result == null) {
            tally.skipped++;
        } else if (result.isOk()) {
            SanitizedLog.debug(log, "VALUESET check '{}': code {}|{} -> IS a member of {}",
                    checkId, system, code, valueSet);
        } else if (UnresolvedBindingClassifier.isUnresolvable(result)
                && !validationSupportChain.isCodeSystemSupported(lookups.supportContext(), system)) {
            // The value set (or the code system behind it) could not be resolved, so
            // membership was never actually tested (HAPI issue coding NOT_FOUND, or a
            // resolution-failure message). Emit a "not evaluated" finding (INCONCLUSIVE,
            // ignored by scoring) instead of a false membership error.
            tally.notEvaluated++;
            SanitizedLog.debug(log, "VALUESET check '{}': value set {} could not be resolved for code {}|{} "
                            + "-> NOT EVALUATED{}",
                    checkId, valueSet, system, code, inBrackets(result.getMessage()));
            tally.findings.add(membershipFinding(membership, resource)
                    .severity(Severity.INFORMATION)
                    .notEvaluated(true)
                    .code("binding-not-evaluated")
                    .message(String.format(
                            "Value set %s could not be resolved; membership of code '%s'%s was not evaluated",
                            valueSet, code, inBrackets(system)))
                    .build());
        } else {
            tally.notMember++;
            SanitizedLog.debug(log, "VALUESET check '{}': code {}|{} -> NOT a member of {}{}",
                    checkId, system, code, valueSet, inBrackets(result.getMessage()));
            tally.findings.add(membershipFinding(membership, resource)
                    .severity(membership.severity())
                    .code("valueset-membership-failed")
                    .message(String.format("Code '%s'%s is not in value set %s", code, inBrackets(system), valueSet))
                    .build());
        }
    }

    /** The chain's answer, or null when it has none or failed: the code is then skipped, which counts as a pass. */
    private IValidationSupport.CodeValidationResult validateCode(Membership membership, String system, String code,
                                                                 Lookups lookups) {
        String checkId = membership.check().getCheckLocalId();
        String valueSet = membership.valueSet();
        try {
            // Membership is a question about system and code; the display is not sent. Given a display,
            // $validate-code asks whether the code *and* the display are valid, and a terminology server
            // answers result=false for a member code whose display differs from its own (FHIR R4), which
            // this check would report as "not in value set". HAPI's own default is the same:
            // ConceptValidationOptions doesn't validate displays unless asked.
            lookups.failures().throwOnce(new CodeLookup(system, code, null, valueSet));
            IValidationSupport.CodeValidationResult result = validationSupportChain.validateCode(
                    lookups.supportContext(), lookups.options(), system, code, null, valueSet);
            if (result == null) {
                SanitizedLog.debug(log, "VALUESET check '{}': no validation support could answer for code {}|{} "
                        + "against {} — SKIPPED (counts as pass)", checkId, system, code, valueSet);
            }
            return result;
        } catch (Exception e) {
            SanitizedLog.debug(log, "VALUESET check '{}': validateCode threw for {}|{} in {} "
                            + "— skipping this code: {}",
                    checkId, system, code, valueSet, e.getMessage());
            return null;
        }
    }

    private static RawFinding.RawFindingBuilder membershipFinding(Membership membership, IBaseResource resource) {
        return RawFinding.builder()
                .checkLocalId(membership.check().getCheckLocalId())
                .dimension(membership.check().getDimension())
                .location(FindingLocation.of(resource))
                .expression(membership.path());
    }

    private static String inBrackets(String text) {
        return text != null ? " (" + text + ")" : "";
    }

    /**
     * The resources the path is evaluated on. In a bundle, only entries of the type the path starts with: the path
     * selects nothing from any other entry, and evaluating it on every entry made each check cost as much as the
     * whole bundle.
     */
    private static List<IBaseResource> targets(ExecutionContext context, String path) {
        if (context.getBundleEntries().isEmpty()) {
            return List.of(context.getResource());
        }
        String type = ExpressionTargets.onlyResourceType(path);
        if (type == null) {
            return context.getBundleEntries();
        }
        return context.getBundleEntriesOfType(type);
    }

    private List<String[]> extractCodes(IBase node, String fallbackSystem) {
        if (node instanceof Coding coding) {
            return List.<String[]>of(new String[]{coding.getSystem(), coding.getCode(), coding.getDisplay()});
        }
        if (node instanceof CodeableConcept cc) {
            List<String[]> out = new ArrayList<>();
            for (Coding coding : cc.getCoding()) {
                out.add(new String[]{coding.getSystem(), coding.getCode(), coding.getDisplay()});
            }
            return out;
        }
        if (node instanceof IPrimitiveType<?> primitive) {
            return List.<String[]>of(new String[]{fallbackSystem, primitive.getValueAsString(), null});
        }
        return Collections.emptyList();
    }

    private JsonNode parseParams(RubricCheck check) {
        if (check.getParametersJson() == null) return null;
        try {
            return CheckParameters.parse(objectMapper, check.getParametersJson());
        } catch (Exception e) {
            log.warn("VALUESET check {} has invalid parameters JSON: {}",
                    LogUtils.sanitize(check.getCheckLocalId()), LogUtils.sanitize(e.getMessage()));
            return null;
        }
    }

    private List<RawFinding> executeCombinator(RubricCheck check, ExecutionContext context, JsonNode params,
                                               JsonNode checksNode) {
        MatchMode matchMode = parseMatchMode(params, check);
        String failureMessage = params.path("failureMessage").asText(
                "None of the branches were satisfied for check " + check.getCheckLocalId());
        String code = params.path("code").asText(check.getCheckLocalId());
        Severity severity = check.getSeverityOverride() != null ? check.getSeverityOverride() : Severity.ERROR;

        CheckExecutorRegistry registry = registryProvider.getObject();
        List<RawFinding> reasons = new ArrayList<>();
        boolean anyInconclusive = false;
        for (JsonNode childNode : checksNode) {
            RubricCheck branch = toSyntheticCheck(check, childNode);
            if (branch == null) {
                continue;
            }
            BranchOutcome outcome = runBranch(check, branch, context, registry, reasons);
            if (outcome == BranchOutcome.PASSED && matchMode == MatchMode.ANY) {
                return List.of(); // short-circuit: one satisfied branch is enough for ANY
            }
            anyInconclusive |= outcome == BranchOutcome.INCONCLUSIVE;
        }

        if (reasons.isEmpty()) {
            return anyInconclusive ? List.of(notEvaluatedFinding(check, matchMode)) : List.of();
        }
        return List.of(RawFinding.builder()
                .checkLocalId(check.getCheckLocalId())
                .dimension(check.getDimension())
                .severity(severity)
                .code(code)
                .message(failureMessage + summarise(reasons))
                .location(reasons.get(0).getLocation())
                .expression(reasons.get(0).getExpression())
                .build());
    }

    /** Runs one branch, adding what it found to the reasons when it failed. */
    private BranchOutcome runBranch(RubricCheck check, RubricCheck branch, ExecutionContext context,
                                    CheckExecutorRegistry registry, List<RawFinding> reasons) {
        String checkId = check.getCheckLocalId();
        String branchId = branch.getCheckLocalId();
        List<RawFinding> found;
        try {
            found = registry.get(branch.getType()).execute(branch, context);
        } catch (Exception e) {
            log.error("VALUESET (combinator) check '{}': child '{}' failed during execution",
                    LogUtils.sanitize(checkId), LogUtils.sanitize(branchId), e);
            return BranchOutcome.INCONCLUSIVE;
        }
        if (found.isEmpty()) {
            SanitizedLog.debug(log, "VALUESET (combinator) check '{}': branch '{}' passed", checkId, branchId);
            return BranchOutcome.PASSED;
        }
        if (found.stream().allMatch(RawFinding::isNotEvaluated)) {
            SanitizedLog.debug(log, "VALUESET (combinator) check '{}': branch '{}' could not be evaluated",
                    checkId, branchId);
            return BranchOutcome.INCONCLUSIVE;
        }
        SanitizedLog.debug(log, "VALUESET (combinator) check '{}': branch '{}' failed", checkId, branchId);
        reasons.addAll(found);
        return BranchOutcome.FAILED;
    }

    private RawFinding notEvaluatedFinding(RubricCheck check, MatchMode matchMode) {
        String branches = matchMode == MatchMode.ALL
                ? "Not every VALUESET (ALL) branch"
                : "No VALUESET (ANY) branch";
        return RawFinding.builder()
                .checkLocalId(check.getCheckLocalId())
                .dimension(check.getDimension())
                .severity(Severity.INFORMATION)
                .notEvaluated(true)
                .code("valueset-combinator-not-evaluated")
                .message(branches + " could be evaluated (unresolved value sets or execution errors)")
                .build();
    }

    private String summarise(List<RawFinding> reasons) {
        return " (" + reasons.stream()
                .map(RawFinding::getMessage)
                .filter(m -> m != null && !m.isBlank())
                .distinct()
                .limit(10)
                .collect(Collectors.joining("; ")) + ")";
    }

    private MatchMode parseMatchMode(JsonNode params, RubricCheck check) {
        String raw = params.path("matchMode").asText("ANY");
        try {
            return MatchMode.valueOf(raw.trim().toUpperCase(Locale.ROOT));
        } catch (IllegalArgumentException e) {
            log.warn("VALUESET (combinator) check {} has invalid matchMode '{}', defaulting to ANY",
                    LogUtils.sanitize(check.getCheckLocalId()), LogUtils.sanitize(raw));
            return MatchMode.ANY;
        }
    }

    /**
     * Builds a transient (not persisted) RubricCheck for a child check definition, inheriting the
     * parent's dimension/severityOverride unless the child explicitly overrides them.
     */
    private RubricCheck toSyntheticCheck(RubricCheck parent, JsonNode childNode) {
        String typeText = childNode.path("type").asText(null);
        if (typeText == null || typeText.isBlank()) {
            log.warn("VALUESET (combinator) check {}: child check missing 'type', skipping",
                    LogUtils.sanitize(parent.getCheckLocalId()));
            return null;
        }
        CheckType childType;
        try {
            childType = CheckType.valueOf(typeText.trim().toUpperCase(Locale.ROOT));
        } catch (IllegalArgumentException e) {
            log.warn("VALUESET (combinator) check {}: child has unknown type '{}', skipping",
                    LogUtils.sanitize(parent.getCheckLocalId()), LogUtils.sanitize(typeText));
            return null;
        }

        String childId = childNode.path("id").asText(null);
        String checkLocalId = parent.getCheckLocalId() + (childId != null && !childId.isBlank() ? "." + childId : "");

        PiqiDimension dimension = parent.getDimension();
        if (childNode.hasNonNull("dimension")) {
            try {
                dimension = PiqiDimension.valueOf(childNode.get("dimension").asText().trim().toUpperCase(Locale.ROOT));
            } catch (IllegalArgumentException e) {
                log.warn("VALUESET (combinator) check {}: child '{}' has unknown dimension override, using parent's",
                        LogUtils.sanitize(parent.getCheckLocalId()), LogUtils.sanitize(checkLocalId));
            }
        }

        Severity severityOverride = parent.getSeverityOverride();
        if (childNode.hasNonNull("severityOverride")) {
            try {
                severityOverride = Severity.valueOf(
                        childNode.get("severityOverride").asText().trim().toUpperCase(Locale.ROOT));
            } catch (IllegalArgumentException e) {
                log.warn("VALUESET (combinator) check {}: child '{}' has unknown severityOverride, using parent's",
                        LogUtils.sanitize(parent.getCheckLocalId()), LogUtils.sanitize(checkLocalId));
            }
        }

        String parametersJson = null;
        if (childNode.has("parameters")) {
            try {
                parametersJson = objectMapper.writeValueAsString(childNode.get("parameters"));
            } catch (Exception e) {
                log.warn("VALUESET (combinator) check {}: child '{}' has unwritable parameters",
                        LogUtils.sanitize(parent.getCheckLocalId()), LogUtils.sanitize(checkLocalId), e);
            }
        }

        return RubricCheck.builder()
                .checkLocalId(checkLocalId)
                .type(childType)
                .dimension(dimension)
                .severityOverride(severityOverride)
                .parametersJson(parametersJson)
                .enabled(true)
                .build();
    }
}
