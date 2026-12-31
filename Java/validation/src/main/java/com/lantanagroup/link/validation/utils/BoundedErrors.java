package com.lantanagroup.link.validation.utils;

import java.util.AbstractList;
import java.util.ArrayList;
import java.util.List;

/**
 * The problems found in a request, held to a size that can be returned and logged whatever was sent. The first
 * {@link #MAX_ERRORS} are kept; the rest are only counted, and the last entry says how many there were. A message
 * quotes what was sent through {@link #shown}, so a long value is shortened and the message around it stays whole.
 * {@link #shorten} is the fallback for a message that is still longer than {@link #MAX_LENGTH}.
 */
public final class BoundedErrors extends AbstractList<String> {

    public static final int MAX_ERRORS = 200;
    public static final int MAX_LENGTH = 1000;
    public static final int MAX_VALUE_LENGTH = 100;
    private static final int VALUE_START = 30;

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

    /** A value that was sent, for a message to quote: whole, or only its start and its length when it is long. */
    public static String shown(Object value) {
        String text = String.valueOf(value);
        return text.length() <= MAX_VALUE_LENGTH ? text
                : start(text, VALUE_START) + "... [" + text.length() + " characters]";
    }

    /**
     * The message, without its middle when it is longer than {@link #MAX_LENGTH}: its start and end say what is wrong.
     */
    public static String shorten(String message) {
        if (message == null || message.length() <= MAX_LENGTH) {
            return message;
        }
        int half = MAX_LENGTH / 2;
        int end = message.length() - half;
        if (Character.isLowSurrogate(message.charAt(end))) {
            end++;
        }
        String start = start(message, half);
        return start + "... [" + (end - start.length()) + " characters left out] ..." + message.substring(end);
    }

    // not between the two halves of one character
    private static String start(String text, int length) {
        return text.substring(0, Character.isHighSurrogate(text.charAt(length - 1)) ? length - 1 : length);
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
