package com.lantanagroup.link.validation.records;

import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import org.springframework.data.domain.Page;

import java.util.List;
import java.util.Map;

/**
 * What a rubric search finds.
 *
 * @param rubrics  the page of rubrics, in the order asked for
 * @param versions the versions the search lists for each rubric on the page, newest semver first, by rubric id. A
 *                 rubric with none is absent
 */
public record RubricSearchResult(Page<Rubric> rubrics, Map<String, List<RubricVersion>> versions) {
}
