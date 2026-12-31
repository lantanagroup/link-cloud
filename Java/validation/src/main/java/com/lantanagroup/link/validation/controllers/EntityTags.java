package com.lantanagroup.link.validation.controllers;

import com.lantanagroup.link.validation.records.RubricSavePrecondition;

/** Reads the conditional request headers, If-Match and If-None-Match, and the entity tags they carry. */
final class EntityTags {

    private EntityTags() {
    }

    // True when the If-None-Match header names the current ETag: any of the tags it lists, as a strong or weak tag or
    // bare, or "*". The weak comparison is the one HTTP uses for a conditional read.
    static boolean matches(String ifNoneMatch, String etag) {
        if (ifNoneMatch == null || ifNoneMatch.isBlank()) {
            return false;
        }
        if ("*".equals(ifNoneMatch.trim())) {
            return true;
        }
        String current = unquote(etag);
        for (String tag : ifNoneMatch.split(",")) {
            if (unquote(tag).equals(current)) {
                return true;
            }
        }
        return false;
    }

    // If-Match carries the checksum of the draft the caller read, as an entity tag ("abc", or W/"abc") or bare.
    // If-None-Match is only meaningful as "*": the caller is creating the version. "If-Match: *" asks for
    // nothing this endpoint can check, so it is no precondition.
    static RubricSavePrecondition precondition(String ifMatch, String ifNoneMatch) {
        String expected = null;
        if (ifMatch != null && !ifMatch.isBlank() && !"*".equals(ifMatch.trim())) {
            expected = unquote(ifMatch);
        }
        boolean mustNotExist = ifNoneMatch != null && "*".equals(ifNoneMatch.trim());
        return new RubricSavePrecondition(expected, mustNotExist);
    }

    private static String unquote(String tag) {
        String t = tag.trim();
        if (t.startsWith("W/")) {
            t = t.substring(2);
        }
        if (t.length() >= 2 && t.startsWith("\"") && t.endsWith("\"")) {
            t = t.substring(1, t.length() - 1);
        }
        return t;
    }
}
