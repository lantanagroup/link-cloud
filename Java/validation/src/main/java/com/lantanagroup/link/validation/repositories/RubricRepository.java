package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import jakarta.persistence.LockModeType;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.Pageable;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.JpaSpecificationExecutor;
import org.springframework.data.jpa.repository.Lock;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;
import org.springframework.stereotype.Repository;
import org.springframework.transaction.annotation.Transactional;

import java.time.OffsetDateTime;
import java.util.List;
import java.util.Optional;

@Repository
public interface RubricRepository extends JpaRepository<Rubric, String>, JpaSpecificationExecutor<Rubric> {

    // A rubric whose versions are all soft deleted keeps its row, so a new version can reuse it, but it is not shown:
    // the reads below find only rubrics with a live version. findById still finds every row.
    // A live version of the rubric r; a query adds its own conditions on v after it
    String LIVE_VERSION = "select 1 from RubricVersion v where v.rubricId = r.rubricId and v.deleted = false";

    // rubrics that have at least one live version, paged like findAll
    @Query("select r from Rubric r where exists (" + LIVE_VERSION + ")")
    Page<Rubric> findWithLiveVersion(Pageable pageable);

    // the rubric, while it has at least one live version
    @Query("select r from Rubric r where r.rubricId = :rubricId and exists (" + LIVE_VERSION + ")")
    Optional<Rubric> findWithLiveVersionById(@Param("rubricId") String rubricId);

    // whether the rubric has at least one live version. Only reads whether one exists
    @Query("select case when count(r) > 0 then true else false end from Rubric r "
            + "where r.rubricId = :rubricId and exists (" + LIVE_VERSION + ")")
    boolean existsWithLiveVersionById(@Param("rubricId") String rubricId);

    // rubrics that have at least one live version in the given status, paged like findAll
    @Query("select r from Rubric r where exists (" + LIVE_VERSION + " and v.status = :status)")
    Page<Rubric> findByVersionStatus(@Param("status") RubricVersionStatus status, Pageable pageable);

    // the rubrics whose id is like :pattern and that have at least one live version. The escape is
    // RubricSpecifications.ESCAPE, so the pattern comes from RubricSpecifications.containsPattern
    String ID_LIKE_WITH_VERSION = "from Rubric r where lower(r.rubricId) like :pattern escape '\\' "
            + "and exists (" + LIVE_VERSION + ")";

    // one page of the ids of those rubrics, in id order. Only the id is read
    @Query(value = "select r.rubricId " + ID_LIKE_WITH_VERSION + " order by r.rubricId",
            countQuery = "select count(r) " + ID_LIKE_WITH_VERSION)
    Page<String> findIdsLike(@Param("pattern") String pattern, Pageable pageable);

    // every owner a rubric has, for the list's owner filter. rubrics without one are left out, and so are rubrics
    // without a live version: the list never returns those, so their owners would filter to nothing
    @Query("select distinct r.owner from Rubric r where r.owner is not null and r.owner <> '' "
            + "and exists (" + LIVE_VERSION + ") order by r.owner")
    List<String> findDistinctOwners();

    // locks the rubric's row until the transaction ends, so lifecycle changes that depend on its other
    // versions (retiring the pipeline rubric's last published one) run one at a time
    @Lock(LockModeType.PESSIMISTIC_WRITE)
    @Query("select r from Rubric r where r.rubricId = :rubricId")
    Optional<Rubric> lockById(@Param("rubricId") String rubricId);

    // sets the title, owner and updatedAt as given. A bulk update, so the entity's @PreUpdate does not replace
    // updatedAt with the current time
    @Transactional
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("update Rubric r set r.title = :title, r.owner = :owner, r.updatedAt = :updatedAt "
            + "where r.rubricId = :rubricId")
    int updateTitleOwnerAndUpdatedAt(@Param("rubricId") String rubricId, @Param("title") String title,
                                     @Param("owner") String owner, @Param("updatedAt") OffsetDateTime updatedAt);
}
