package com.lantanagroup.link.validation.utils;

/**
 * Free text a person types, such as a rubric's description or owner, in the one form it is stored and compared in.
 */
public final class FreeText {

    private FreeText() {
    }

    /**
     * The text with every line break written as {@code \n} ({@code \r\n} and a lone {@code \r} become {@code \n}) and
     * the white space at its start and end removed. Every other character is kept, line breaks inside it included.
     *
     * @return the cleaned text, or null when the text is null or nothing is left of it
     */
    public static String clean(String text) {
        if (text == null) {
            return null;
        }
        String cleaned = text.replace("\r\n", "\n").replace('\r', '\n').strip();
        return cleaned.isEmpty() ? null : cleaned;
    }
}
