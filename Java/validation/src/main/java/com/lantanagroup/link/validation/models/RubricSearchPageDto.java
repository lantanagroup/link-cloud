package com.lantanagroup.link.validation.models;

import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.records.PagedData;

import java.util.List;
import java.util.Map;

/**
 * The page {@code POST /rubrics/$search} returns: the usual paging fields, and {@code statusCounts}.
 *
 * @param statusCounts the number of versions in each status across all rubrics. It ignores the filters, the
 *                     paging and the sort. Every status is present, 0 when it has none
 */
public record RubricSearchPageDto(List<RubricSearchResultDto> content,
                                  int page,
                                  int size,
                                  long totalElements,
                                  int totalPages,
                                  Map<RubricVersionStatus, Long> statusCounts) {

    public static RubricSearchPageDto of(PagedData<RubricSearchResultDto> page,
                                         Map<RubricVersionStatus, Long> statusCounts) {
        return new RubricSearchPageDto(page.content(), page.page(), page.size(), page.totalElements(),
                page.totalPages(), statusCounts);
    }
}
