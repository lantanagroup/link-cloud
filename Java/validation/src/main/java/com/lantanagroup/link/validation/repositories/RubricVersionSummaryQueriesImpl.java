package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.RubricVersion;
import jakarta.persistence.EntityManager;
import jakarta.persistence.PersistenceContext;
import jakarta.persistence.criteria.CriteriaBuilder;
import jakarta.persistence.criteria.CriteriaQuery;
import jakarta.persistence.criteria.Predicate;
import jakarta.persistence.criteria.Root;
import org.springframework.data.jpa.domain.Specification;

import java.util.List;

/** Spring Data fragment behind {@link RubricVersionSummaryQueries}; found by its name. */
class RubricVersionSummaryQueriesImpl implements RubricVersionSummaryQueries {

    @PersistenceContext
    private EntityManager entityManager;

    @Override
    public List<RubricVersion> findSummaries(Specification<RubricVersion> specification) {
        CriteriaBuilder builder = entityManager.getCriteriaBuilder();
        CriteriaQuery<RubricVersion> query = builder.createQuery(RubricVersion.class);
        Root<RubricVersion> v = query.from(RubricVersion.class);
        // the same columns, in the same order, as RubricVersionRepository.SUMMARY_SELECT
        query.select(builder.construct(RubricVersion.class,
                v.get("rubricVersionId"), v.get("rubricId"), v.get("semver"), v.get("status"),
                v.get("publishedAt"), v.get("publishedBy"), v.get("retiredAt"), v.get("retiredBy"),
                v.get("dryRunCompletedAt"), v.get("dryRunStatus"), v.get("title"), v.get("owner"),
                v.get("checksum"), v.get("dimensionsJson"), v.get("applicableContextJson"),
                v.get("scoringPolicyJson"), v.get("createdAt"), v.get("createdBy"), v.get("updatedAt"),
                v.get("updatedBy")));
        Predicate where = specification != null ? specification.toPredicate(v, query, builder) : null;
        if (where != null) {
            query.where(where);
        }
        return entityManager.createQuery(query).getResultList();
    }
}
