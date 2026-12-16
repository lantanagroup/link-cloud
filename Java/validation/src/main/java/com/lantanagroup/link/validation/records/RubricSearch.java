package com.lantanagroup.link.validation.records;

import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;

import java.util.Collection;
import java.util.Collections;
import java.util.EnumSet;
import java.util.Set;

/**
 * Which rubrics, and which of their versions, the list is asked for. Every part is optional; empty, null or blank
 * means "any".
 * <p>
 * A version is <em>listed</em> when it matches every part given: its status is one of {@code statuses}, it declares
 * one of {@code dimensions}, and {@code search} is found either in its rubric's id, title or owner or in the
 * version's own title or owner. A rubric is returned when it has a listed version.
 *
 * @param statuses   versions in any of these statuses
 * @param dimensions versions that declare any of these dimensions
 * @param search     text found, whatever its case, in the rubric's id, title or owner, or in a version's own title
 *                   or owner
 * @param owner      only rubrics with exactly this owner
 */
public record RubricSearch(Set<RubricVersionStatus> statuses, Set<PiqiDimension> dimensions, String search,
                           String owner) {

    public static final RubricSearch ANY = new RubricSearch(Set.of(), Set.of(), null, null);

    public RubricSearch {
        statuses = copyOf(statuses, RubricVersionStatus.class);
        dimensions = copyOf(dimensions, PiqiDimension.class);
        search = blankToNull(search);
        owner = blankToNull(owner);
    }

    /**
     * One status at most and no dimensions: the filters of the {@code GET /rubrics} list.
     */
    public RubricSearch(RubricVersionStatus status, String search, String owner) {
        this(status == null ? Set.of() : Set.of(status), Set.of(), search, owner);
    }

    /**
     * Whether only some versions are listed. When false, every version of a returned rubric is listed.
     */
    public boolean filtersVersions() {
        return !statuses.isEmpty() || !dimensions.isEmpty() || search != null;
    }

    // an immutable set in the enum's own order, so the SQL built from it is the same every time
    private static <E extends Enum<E>> Set<E> copyOf(Collection<E> values, Class<E> type) {
        if (values == null || values.isEmpty()) {
            return Set.of();
        }
        EnumSet<E> copy = EnumSet.noneOf(type);
        copy.addAll(values);
        return Collections.unmodifiableSet(copy);
    }

    private static String blankToNull(String value) {
        return value == null || value.isBlank() ? null : value.trim();
    }
}
