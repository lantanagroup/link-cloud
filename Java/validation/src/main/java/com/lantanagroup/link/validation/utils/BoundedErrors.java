package com.lantanagroup.link.validation.utils;

import java.util.AbstractList;
import java.util.ArrayList;
import java.util.List;

/**
 * The problems found in a request, held to a size that can be returned and logged whatever was sent. The first
 * {@link #MAX_ERRORS} are kept, each cut to {@link #MAX_LENGTH} characters; the rest are only counted, and the last
 * entry says how many there were.
 */
public final class BoundedErrors extends AbstractList<String> {

    public static final int MAX_ERRORS = 200;
    public static final int MAX_LENGTH = 1000;

    private final List<String> kept = new ArrayList<>();
    private long notShown;

    /** These errors within the limits; null when there are none to hold. */
    public static List<String> of(List<String> errors) {
        if (errors == null || errors instanceof BoundedErrors) {
            return errors;
        }
        BoundedErrors bounded = new BoundedErrors();
        errors.forEach(bounded::add);
        return bounded;
    }

    /** The message, cut when it is longer than {@link #MAX_LENGTH}, with its full length given. */
    public static String shorten(String message) {
        if (message == null || message.length() <= MAX_LENGTH) {
            return message;
        }
        // not between the two halves of one character
        int end = Character.isHighSurrogate(message.charAt(MAX_LENGTH - 1)) ? MAX_LENGTH - 1 : MAX_LENGTH;
        return message.substring(0, end) + "... (" + message.length() + " characters in all)";
    }

    @Override
    public boolean add(String error) {
        if (kept.size() < MAX_ERRORS) {
            kept.add(shorten(error));
        } else {
            notShown++;
        }
        return true;
    }

    @Override
    public String get(int index) {
        return notShown > 0 && index == kept.size() ? "and " + notShown + " more not shown" : kept.get(index);
    }

    @Override
    public int size() {
        return kept.size() + (notShown > 0 ? 1 : 0);
    }
}
