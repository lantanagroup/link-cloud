package com.lantanagroup.link.validation.utils;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.node.ObjectNode;

import java.util.regex.Pattern;

/**
 * A rubric's {@code description} was called {@code title} before, and definitions saved then are stored under the old
 * name. They are left as stored: the name is changed only in what the API gives out.
 */
public final class StoredDefinitions {

    private static final String OLD_NAME = "title";
    private static final String NAME = "description";
    private static final Pattern NAME_KEY = Pattern.compile("\"" + NAME + "\":", Pattern.LITERAL);

    private StoredDefinitions() {
    }

    /** The definition with its old {@code title} key named {@code description}, the order of its keys unchanged. */
    public static JsonNode withDescription(JsonNode definition) {
        if (!(definition instanceof ObjectNode stored) || !stored.has(OLD_NAME)) {
            return definition;
        }
        ObjectNode renamed = stored.objectNode();
        stored.properties().forEach(field -> renamed.set(
                field.getKey().equals(OLD_NAME) ? NAME : field.getKey(), field.getValue()));
        return renamed;
    }

    /**
     * A definition as it was written before the rename, to compare with one stored then. Only for a definition that
     * has a description: the first {@code "description":} in it is then its own, ahead of any in its checks.
     */
    public static String beforeRename(String definitionJson) {
        return NAME_KEY.matcher(definitionJson).replaceFirst("\"" + OLD_NAME + "\":");
    }
}
