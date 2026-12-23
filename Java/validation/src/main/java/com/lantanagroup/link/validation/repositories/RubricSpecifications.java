package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.records.RubricSearch;
import jakarta.persistence.criteria.CriteriaBuilder;
import jakarta.persistence.criteria.Expression;
import jakarta.persistence.criteria.Path;
import jakarta.persistence.criteria.Predicate;
import jakarta.persistence.criteria.Root;
import jakarta.persistence.criteria.Subquery;
import org.springframework.data.domain.Sort;
import org.springframework.data.jpa.domain.Specification;

import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.Collection;
import java.util.List;
import java.util.Locale;
import java.util.function.Supplier;

/**
 * The rubric list's filters as a query. Built from criteria rather than written as one JPQL string with
 * optional parameters, because a null parameter in {@code :p is null or ...} reaches SQL Server without a
 * type, and each filter that is not asked for is simply left out here.
 * <p>
 * Which rubrics are returned, which of their versions are shown, and the sort on the newest version update all
 * use the same conditions for a version to be listed (see {@link RubricSearch}), so the three always agree. A soft
 * deleted version is never listed, so a rubric whose versions are all soft deleted is never returned.
 */
public final class RubricSpecifications {

    /** The escape character of a pattern from {@link #containsPattern}. A JPQL query names it as {@code escape '\'}. */
    public static final char ESCAPE = '\\';

    private RubricSpecifications() {
    }

    /**
     * The rubrics the search returns: those with a listed version, and the owner asked for.
     */
    public static Specification<Rubric> matching(RubricSearch search) {
        return (root, query, builder) -> {
            List<Predicate> predicates = new ArrayList<>();

            // checked even when the search filters no versions: a rubric whose versions are all soft deleted keeps
            // its row, and has none to list
            Subquery<Long> listed = query.subquery(Long.class);
            Root<RubricVersion> version = listed.from(RubricVersion.class);
            listed.select(version.get("rubricVersionId")).where(listedUnder(root, version, search, builder));
            predicates.add(builder.exists(listed));

            if (search.owner() != null) {
                predicates.add(builder.equal(root.get("owner"), search.owner()));
            }

            return builder.and(predicates.toArray(Predicate[]::new));
        };
    }

    /**
     * The listed versions of these rubrics.
     */
    public static Specification<RubricVersion> listedVersionsOf(Collection<String> rubricIds, RubricSearch search) {
        return (version, query, builder) -> {
            List<Predicate> predicates = new ArrayList<>();
            predicates.add(version.get("rubricId").in(rubricIds));
            predicates.addAll(versionFilters(version, search, builder, () -> {
                Subquery<String> matchingRubric = query.subquery(String.class);
                Root<Rubric> rubric = matchingRubric.from(Rubric.class);
                matchingRubric.select(rubric.get("rubricId"))
                        .where(builder.equal(rubric.get("rubricId"), version.get("rubricId")),
                                rubricTextMatches(rubric, search.search(), builder));
                return builder.exists(matchingRubric);
            }));
            return builder.and(predicates.toArray(Predicate[]::new));
        };
    }

    /**
     * Orders rubrics by the newest {@code updatedAt} among their listed versions, then by id so rubrics that tie
     * keep one order from page to page. Only orders: it filters nothing, and leaves a count query unordered.
     */
    public static Specification<Rubric> orderedByLatestListedVersionUpdate(RubricSearch search,
                                                                           Sort.Direction direction) {
        return (root, query, builder) -> {
            if (!Long.class.equals(query.getResultType())) {
                Subquery<OffsetDateTime> latest = query.subquery(OffsetDateTime.class);
                Root<RubricVersion> version = latest.from(RubricVersion.class);
                latest.select(builder.greatest(version.<OffsetDateTime>get("updatedAt")))
                        .where(listedUnder(root, version, search, builder));
                query.orderBy(direction.isAscending() ? builder.asc(latest) : builder.desc(latest),
                        builder.asc(root.get("rubricId")));
            }
            return null;
        };
    }

    // a version of this rubric that the search lists
    private static Predicate[] listedUnder(Root<Rubric> rubric, Root<RubricVersion> version, RubricSearch search,
                                           CriteriaBuilder builder) {
        List<Predicate> predicates = new ArrayList<>();
        predicates.add(builder.equal(version.get("rubricId"), rubric.get("rubricId")));
        predicates.addAll(versionFilters(version, search, builder,
                () -> rubricTextMatches(rubric, search.search(), builder)));
        return predicates.toArray(Predicate[]::new);
    }

    // the version is live; status and dimension are each "any of"; the text is found in the version's rubric
    // (rubricMatches) or in the version's own title or owner. rubricMatches is only built when there is text to find.
    private static List<Predicate> versionFilters(Root<RubricVersion> version, RubricSearch search,
                                                  CriteriaBuilder builder, Supplier<Predicate> rubricMatches) {
        List<Predicate> predicates = new ArrayList<>();
        predicates.add(builder.isFalse(version.get("deleted")));
        if (!search.statuses().isEmpty()) {
            predicates.add(version.get("status").in(search.statuses()));
        }
        if (!search.dimensions().isEmpty()) {
            Expression<String> dimensions = version.get("dimensionsJson");
            // dimensions_json is a JSON array of names, e.g. ["CONFORMANCE","TERMINOLOGY"]
            predicates.add(builder.or(search.dimensions().stream()
                    .map(dimension -> builder.like(dimensions, "%\"" + dimension.name() + "\"%"))
                    .toArray(Predicate[]::new)));
        }
        if (search.search() != null) {
            String pattern = containsPattern(search.search());
            predicates.add(builder.or(rubricMatches.get(),
                    builder.like(builder.lower(version.get("title")), pattern, ESCAPE),
                    builder.like(builder.lower(version.get("owner")), pattern, ESCAPE)));
        }
        return predicates;
    }

    private static Predicate rubricTextMatches(Path<Rubric> rubric, String text, CriteriaBuilder builder) {
        String pattern = containsPattern(text);
        return builder.or(
                builder.like(builder.lower(rubric.get("rubricId")), pattern, ESCAPE),
                builder.like(builder.lower(rubric.get("title")), pattern, ESCAPE),
                builder.like(builder.lower(rubric.get("owner")), pattern, ESCAPE));
    }

    /**
     * A LIKE pattern that finds the text anywhere in a lowercased column, case ignored. The text is matched as typed:
     * %, _ and [ match themselves, escaped with {@link #ESCAPE}.
     */
    public static String containsPattern(String text) {
        return "%" + escapeLike(text.toLowerCase(Locale.ROOT)) + "%";
    }

    // what the user typed is text to find, not a pattern: % and _ match themselves, and so does [, which SQL Server
    // reads as the start of a character class
    static String escapeLike(String text) {
        return text
                .replace(String.valueOf(ESCAPE), "" + ESCAPE + ESCAPE)
                .replace("%", ESCAPE + "%")
                .replace("_", ESCAPE + "_")
                .replace("[", ESCAPE + "[");
    }
}
