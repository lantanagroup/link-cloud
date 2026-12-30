package com.lantanagroup.link.validation.models;

import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.records.RubricSearch;
import jakarta.validation.constraints.Max;
import jakarta.validation.constraints.NotBlank;
import jakarta.validation.constraints.NotNull;
import jakarta.validation.constraints.Positive;
import jakarta.validation.constraints.PositiveOrZero;
import jakarta.validation.constraints.Size;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;

/**
 * The body of {@code POST /rubrics/$search}. Every field is optional: an empty body returns every rubric, first page.
 *
 * @param status    keep versions in any of these statuses; empty means any
 * @param dimension keep versions that declare any of these dimensions; empty means any
 * @param owner     keep versions whose own owner is any of these, exactly but case ignored; empty means any
 * @param noOwner   true keeps versions that have no owner too; on its own, only those
 * @param search    text to find in the rubric's id or in a version's own owner, at most
 *                  {@link #MAX_SEARCH_LENGTH} characters. The rubric's owner and descriptions are not searched
 * @param page      zero-based page index, default 0, at most {@link #MAX_PAGE}
 * @param size      page size, default 20, larger values are capped at 100
 * @param sort      "field,direction" on rubricId or updatedAt; default "updatedAt,desc"
 */
public record RubricSearchRequest(
        @Size(max = MAX_FILTER_VALUES) List<@NotNull RubricVersionStatus> status,
        @Size(max = MAX_FILTER_VALUES) List<@NotNull PiqiDimension> dimension,
        @Size(max = MAX_FILTER_VALUES)
        List<@NotBlank @Size(max = RubricVersionPayloadDto.OWNER_MAX_LENGTH) String> owner,
        Boolean noOwner,
        @Size(max = MAX_SEARCH_LENGTH) String search,
        @PositiveOrZero @Max(MAX_PAGE) Integer page,
        @Positive Integer size,
        @Size(max = MAX_SORT_LENGTH) String sort) {

    public static final int MAX_FILTER_VALUES = 20;
    public static final int MAX_SEARCH_LENGTH = 256;
    public static final int MAX_SORT_LENGTH = 64;
    // paged by the same rules as every paged rubric read
    public static final int MAX_PAGE = PageParams.MAX_PAGE;

    public static final int DEFAULT_SIZE = PageParams.DEFAULT_SIZE;
    public static final int MAX_SIZE = PageParams.MAX_SIZE;
    public static final String DEFAULT_SORT = "updatedAt,desc";

    public static final RubricSearchRequest EMPTY =
            new RubricSearchRequest(null, null, null, null, null, null, null, null);

    // the lists are copied, so the record cannot be changed through the lists it was built from. A null element is
    // kept, for validation to report.
    public RubricSearchRequest {
        status = status == null ? null : Collections.unmodifiableList(new ArrayList<>(status));
        dimension = dimension == null ? null : Collections.unmodifiableList(new ArrayList<>(dimension));
        owner = owner == null ? null : Collections.unmodifiableList(new ArrayList<>(owner));
    }

    /** The search this request asks for. It does not search the rubric's owner or descriptions. */
    public RubricSearch toSearch() {
        return new RubricSearch(status == null ? null : new HashSet<>(status),
                dimension == null ? null : new HashSet<>(dimension), search, null,
                owner == null ? null : new HashSet<>(owner),
                Boolean.TRUE.equals(noOwner), false);
    }

    public int pageOrDefault() {
        return new PageParams(page, size).pageOrDefault();
    }

    /** The page size to use: the default when none was given, never more than {@link #MAX_SIZE}. */
    public int sizeOrDefault() {
        return new PageParams(page, size).sizeOrDefault();
    }

    public String sortOrDefault() {
        return sort == null || sort.isBlank() ? DEFAULT_SORT : sort;
    }
}
