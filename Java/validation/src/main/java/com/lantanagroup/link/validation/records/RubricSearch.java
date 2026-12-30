package com.lantanagroup.link.validation.records;

import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.utils.FreeText;

import java.util.Collection;
import java.util.Collections;
import java.util.EnumSet;
import java.util.Locale;
import java.util.Objects;
import java.util.Set;
import java.util.TreeSet;

/**
 * Which rubrics, and which of their versions, the list is asked for. Every part is optional; empty, null or blank
 * means "any".
 * <p>
 * A version is <em>listed</em> when it matches every part given: its status is one of {@code statuses}, it declares
 * one of {@code dimensions}, its own owner is one of {@code versionOwners} or it has none and {@code noOwner} is
 * set, and {@code search} is found either in its rubric's id or in the version's own owner, or, when
 * {@code wideTextSearch}, also in the rubric's owner or description or the version's description. A rubric is returned when it has
 * a listed version.
 *
 * @param statuses      versions in any of these statuses
 * @param dimensions    versions that declare any of these dimensions
 * @param search        text found, whatever its case, in the rubric's id or in a version's own owner, and in the
 *                      rubric's owner and the descriptions too when {@code wideTextSearch}
 * @param owner         only rubrics with exactly this owner (the {@code GET /rubrics} list's filter)
 * @param versionOwners versions whose own owner is one of these, case ignored. Kept cleaned as an owner is saved
 *                      ({@link FreeText#clean}) and in lowercase
 * @param noOwner       also versions with no owner; on its own, only those
 * @param wideTextSearch whether {@code search} also looks in the rubric's owner and in the descriptions, as the
 *                       {@code GET /rubrics} list does; {@code $search} does not
 */
public record RubricSearch(Set<RubricVersionStatus> statuses, Set<PiqiDimension> dimensions, String search,
                           String owner, Set<String> versionOwners, boolean noOwner, boolean wideTextSearch) {

    public static final RubricSearch ANY = new RubricSearch(Set.of(), Set.of(), null, null);

    public RubricSearch {
        statuses = copyOf(statuses, RubricVersionStatus.class);
        dimensions = copyOf(dimensions, PiqiDimension.class);
        search = blankToNull(search);
        owner = blankToNull(owner);
        versionOwners = ownersOf(versionOwners);
    }

    /**
     * No owner filter on versions, and the wide text search: the filters as they were before the version owner filter.
     */
    public RubricSearch(Set<RubricVersionStatus> statuses, Set<PiqiDimension> dimensions, String search,
                        String owner) {
        this(statuses, dimensions, search, owner, Set.of(), false, true);
    }

    /**
     * One status at most and no dimensions: the filters of the {@code GET /rubrics} list.
     */
    public RubricSearch(RubricVersionStatus status, String search, String owner) {
        this(status == null ? Set.of() : Set.of(status), Set.of(), search, owner);
    }

    /** Whether versions are filtered on their own owner at all. */
    public boolean versionOwnerFiltered() {
        return !versionOwners.isEmpty() || noOwner;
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

    // cleaned as a saved owner is, in lowercase and sorted, so the SQL built from it is the same every time
    private static Set<String> ownersOf(Collection<String> owners) {
        if (owners == null || owners.isEmpty()) {
            return Set.of();
        }
        TreeSet<String> copy = new TreeSet<>();
        owners.stream().map(FreeText::clean).filter(Objects::nonNull)
                .map(o -> o.toLowerCase(Locale.ROOT)).forEach(copy::add);
        return Collections.unmodifiableSet(copy);
    }

    private static String blankToNull(String value) {
        return value == null || value.isBlank() ? null : value.trim();
    }
}
