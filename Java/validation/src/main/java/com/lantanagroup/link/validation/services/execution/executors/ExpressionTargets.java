package com.lantanagroup.link.validation.services.execution.executors;

import java.util.Set;
import java.util.regex.Pattern;

/** Which resources a check's FHIRPath expression can select anything from. */
public final class ExpressionTargets {

    /**
     * Abstract types an expression may start with. FHIRPath matches a leading type name against the resource's type
     * and every type it derives from, so {@code Resource.meta} selects from every resource and
     * {@code DomainResource.text} from nearly every one: neither names one type to narrow the entries to.
     */
    private static final Set<String> ABSTRACT_TYPES = Set.of("Resource", "DomainResource", "MetadataResource");

    /** Operators and functions whose operands can each start from a different type. */
    private static final Pattern COMBINES_EXPRESSIONS = Pattern.compile("\\||\\b(?:union|combine|iif)\\s*\\(");

    /** Functions that give nothing when they are called on nothing; {@code count()} or {@code exists()} do not. */
    private static final Set<String> NOTHING_FROM_NOTHING = Set.of("where", "ofType", "as", "extension", "first",
            "last", "tail", "skip", "take", "single", "resolve");

    private ExpressionTargets() {
    }

    /**
     * The resource type a path starts with, when the path is certain to give no value at all on any other type;
     * otherwise null. Stricter than {@link #onlyResourceType}: {@code Patient.name.count()} gives 0 on a Condition and
     * {@code Patient.active or true} gives true, so neither qualifies. Only a plain chain of elements, indexes and the
     * functions above does.
     */
    public static String typeSelectedFromExclusively(String path) {
        String text = path.trim();
        String type = leadingResourceType(text);
        if (type == null || !text.startsWith(type)) {
            return null;
        }
        int i = type.length();
        while (i < text.length()) {
            if (text.charAt(i) != '.') {
                return null;
            }
            int start = ++i;
            while (i < text.length() && (Character.isLetterOrDigit(text.charAt(i)) || text.charAt(i) == '_')) {
                i++;
            }
            if (i == start) {
                return null;
            }
            if (i < text.length() && text.charAt(i) == '(') {
                if (!NOTHING_FROM_NOTHING.contains(text.substring(start, i))) {
                    return null;
                }
                i = afterClosingParenthesis(text, i);
                if (i < 0) {
                    return null;
                }
            }
            if (i < text.length() && text.charAt(i) == '[') {
                int digits = ++i;
                while (i < text.length() && Character.isDigit(text.charAt(i))) {
                    i++;
                }
                if (i == digits || i >= text.length() || text.charAt(i) != ']') {
                    return null;
                }
                i++;
            }
        }
        return type;
    }

    /** The index after the parenthesis that closes the one at {@code open}, or -1; those inside quotes don't count. */
    private static int afterClosingParenthesis(String text, int open) {
        int depth = 0;
        char quote = 0;
        for (int i = open; i < text.length(); i++) {
            char c = text.charAt(i);
            if (quote != 0) {
                if (c == '\\') {
                    i++;
                } else if (c == quote) {
                    quote = 0;
                }
            } else if (c == '\'' || c == '"' || c == '`') {
                quote = c;
            } else if (c == '(') {
                depth++;
            } else if (c == ')' && --depth == 0) {
                return i + 1;
            }
        }
        return -1;
    }

    /**
     * The resource type an expression starts with ({@code Observation} for {@code Observation.code} or
     * {@code (Observation.code)}), or null when it doesn't start with one ({@code code}, {@code %resource.code}) or
     * starts with an abstract type ({@code Resource.meta}), which does not narrow it to one type.
     */
    static String leadingResourceType(String expression) {
        int i = 0;
        while (i < expression.length()
                && (Character.isWhitespace(expression.charAt(i)) || expression.charAt(i) == '(')) {
            i++;
        }
        int start = i;
        while (i < expression.length()
                && (Character.isLetterOrDigit(expression.charAt(i)) || expression.charAt(i) == '_')) {
            i++;
        }

        if (start == i || i >= expression.length() || expression.charAt(i) != '.') {
            return null;
        }
        String token = expression.substring(start, i);
        return Character.isUpperCase(token.charAt(0)) && !ABSTRACT_TYPES.contains(token) ? token : null;
    }

    /**
     * The only resource type a path can select from, or null when it may select from several. A path starting
     * with a type name selects nothing from a resource of another type, unless it combines a second expression
     * ({@code |}, {@code union(}, {@code combine(} or {@code iif(}), which may start from another type.
     */
    static String onlyResourceType(String path) {
        String type = leadingResourceType(path);
        if (type == null) {
            return null;
        }
        String outsideLiterals = path.replaceAll("'(?:[^'\\\\]|\\\\.)*'", "''");
        return COMBINES_EXPRESSIONS.matcher(outsideLiterals).find() ? null : type;
    }
}
