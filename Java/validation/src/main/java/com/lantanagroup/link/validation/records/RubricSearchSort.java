package com.lantanagroup.link.validation.records;

import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import org.springframework.data.domain.Sort;

import java.util.List;

/**
 * How a rubric search is ordered: one of {@link #FIELDS}, then the direction. Written {@code "field,direction"}, the
 * direction optional (ascending).
 *
 * @param field     one of {@link #FIELDS}
 * @param direction ascending or descending
 */
public record RubricSearchSort(String field, Sort.Direction direction) {

    /** What a search can be sorted by, as the response names the fields. */
    public static final List<String> FIELDS = List.of("rubricId", "rubricTitle", "updatedAt");

    /**
     * @throws InvalidRubricRequestException when the field or the direction is not one the search offers
     */
    public static RubricSearchSort parse(String sort) {
        String[] parts = sort.split(",", -1);
        String field = parts[0].trim();
        if (parts.length > 2 || !FIELDS.contains(field)) {
            throw new InvalidRubricRequestException("Cannot sort by '" + sort.trim() + "'; use one of "
                    + FIELDS + ", optionally followed by ',asc' or ',desc'");
        }
        if (parts.length == 1) {
            return new RubricSearchSort(field, Sort.Direction.ASC);
        }
        String direction = parts[1].trim();
        return new RubricSearchSort(field, Sort.Direction.fromOptionalString(direction).orElseThrow(() ->
                new InvalidRubricRequestException("Cannot sort in direction '" + direction + "'; use asc or desc")));
    }
}
