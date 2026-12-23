package com.lantanagroup.link.validation.models;

import jakarta.validation.constraints.Max;
import jakarta.validation.constraints.Positive;
import jakarta.validation.constraints.PositiveOrZero;

/**
 * The page a paged rubric read asks for, with the rules every such read keeps to, so a client pages each list the
 * same way: a zero-based page, default 0 and at most {@link #MAX_PAGE}, and a page size, default
 * {@link #DEFAULT_SIZE}, at least 1, and capped at {@link #MAX_SIZE} rather than refused when larger.
 *
 * @param page zero-based page index; null means the first page
 * @param size page size; null means {@link #DEFAULT_SIZE}
 */
public record PageParams(@PositiveOrZero @Max(MAX_PAGE) Integer page, @Positive Integer size) {

    public static final int MAX_PAGE = 10_000;
    public static final int DEFAULT_SIZE = 20;
    public static final int MAX_SIZE = 100;

    public int pageOrDefault() {
        return page == null ? 0 : page;
    }

    /** The page size to use: the default when none was given, never more than {@link #MAX_SIZE}. */
    public int sizeOrDefault() {
        return size == null ? DEFAULT_SIZE : Math.min(size, MAX_SIZE);
    }
}
