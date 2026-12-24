package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.RubricVersion;
import org.springframework.data.jpa.domain.Specification;

import java.util.List;

/**
 * Summary reads that take a {@link Specification}, which a {@code @Query} cannot. Implemented by
 * {@link RubricVersionSummaryQueriesImpl} and mixed into {@link RubricVersionRepository}.
 */
public interface RubricVersionSummaryQueries {

    /**
     * The versions the specification matches, without their definition JSON (see
     * {@link RubricVersionRepository#SUMMARY_SELECT}). The results are not managed: for reading only. Soft deleted
     * versions are not left out here: the specification must leave them out, as
     * {@link RubricSpecifications#listedVersionsOf} does.
     */
    List<RubricVersion> findSummaries(Specification<RubricVersion> specification);
}
