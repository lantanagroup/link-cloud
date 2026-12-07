package com.lantanagroup.link.validation.services;

import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.Resource;

import java.util.HashMap;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Inserts the entry's resource id into a HAPI validation location, so it names an instance and not just
 * a position: {@code Bundle.entry[14].resource.ofType(Condition).code} becomes
 * {@code Bundle.entry[14].resource.ofType(Condition).where(id = 'cond-1').code}. The entry index is kept
 * because {@code categories.json} rules match on it. Returns the input unchanged when no id is usable.
 */
public final class InstanceAnchoredExpression {

    private static final Pattern ENTRY_PREFIX =
            Pattern.compile("^Bundle\\.entry\\[(\\d{1,9})]\\.resource\\.ofType\\(\\w+\\)");

    /** No quote can match, so splicing an id into the FHIRPath literal below needs no escaping. */
    private static final Pattern FHIR_ID = Pattern.compile("[A-Za-z0-9\\-.]{1,64}");

    /** Must stay a prefix of ID_FILTER_OPEN, or anchoring stops being idempotent. */
    private static final String ID_FILTER_PREFIX = ".where(id ";
    private static final String ID_FILTER_OPEN = ".where(id = '";
    private static final String ID_FILTER_CLOSE = "')";

    private InstanceAnchoredExpression() {
    }

    public static String anchor(String expression, Bundle bundle) {
        if (expression == null || bundle == null) {
            return expression;
        }
        Matcher matcher = ENTRY_PREFIX.matcher(expression);
        if (!matcher.find()) {
            return expression;
        }
        int prefixEnd = matcher.end();
        if (expression.startsWith(ID_FILTER_PREFIX, prefixEnd)) {
            return expression;
        }
        var entries = bundle.getEntry();
        int index = Integer.parseInt(matcher.group(1));
        if (index >= entries.size()) {
            return expression;
        }
        Resource resource = entries.get(index).getResource();
        if (resource == null) {
            return expression;
        }
        // getIdPart(), not getId(): the id element may hold a qualified id or fullUrl.
        String id = resource.getIdElement().getIdPart();
        if (id == null || !FHIR_ID.matcher(id).matches()) {
            return expression;
        }
        return new StringBuilder(
                expression.length() + id.length() + ID_FILTER_OPEN.length() + ID_FILTER_CLOSE.length())
                .append(expression, 0, prefixEnd)
                .append(ID_FILTER_OPEN).append(id).append(ID_FILTER_CLOSE)
                .append(expression, prefixEnd, expression.length())
                .toString();
    }

    /**
     * Maps each entry whose resource has a usable id, keyed {@code Type/id}, to a locator for that instance in
     * the same form {@link #anchor} produces: {@code Bundle.entry[3].resource.ofType(DiagnosticReport).where(id =
     * 'dr-1')}. Entries without a usable id are left out, so a caller finds no locator rather than a dead one.
     */
    public static Map<String, String> locatorsByReference(Bundle bundle) {
        Map<String, String> locators = new HashMap<>();
        if (bundle == null) {
            return locators;
        }
        var entries = bundle.getEntry();
        for (int index = 0; index < entries.size(); index++) {
            Resource resource = entries.get(index).getResource();
            if (resource == null) {
                continue;
            }
            String id = resource.getIdElement().getIdPart();
            if (id == null || !FHIR_ID.matcher(id).matches()) {
                continue;
            }
            String type = resource.fhirType();
            String locator = "Bundle.entry[" + index + "].resource.ofType(" + type + ")"
                    + ID_FILTER_OPEN + id + ID_FILTER_CLOSE;
            locators.putIfAbsent(type + "/" + id, locator);
        }
        return locators;
    }
}
