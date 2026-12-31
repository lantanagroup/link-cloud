package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.records.RubricVersionKey;
import com.lantanagroup.link.validation.records.RubricVersionRef;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.JpaSpecificationExecutor;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;
import org.springframework.stereotype.Repository;
import org.springframework.transaction.annotation.Transactional;

import java.time.OffsetDateTime;
import java.util.Collection;
import java.util.List;
import java.util.Optional;

@Repository
public interface RubricVersionRepository extends JpaRepository<RubricVersion, Long>,
        JpaSpecificationExecutor<RubricVersion>, RubricVersionSummaryQueries {

    /**
     * Every column a version summary shows, which is all but definition_json (up to 256 KB a row, and read only by
     * the single-version read, the export and the evaluation path). The result is not managed: for reading only.
     * The summary reads below find live versions only, as the reads further down do: a soft deleted version is hidden.
     */
    String SUMMARY_SELECT = "select new com.lantanagroup.link.validation.entities.RubricVersion("
            + "v.rubricVersionId, v.rubricId, v.semver, v.status, v.publishedAt, v.publishedBy, v.retiredAt, "
            + "v.retiredBy, v.dryRunCompletedAt, v.dryRunStatus, v.title, v.owner, v.checksum, v.dimensionsJson, "
            + "v.applicableContextJson, v.scoringPolicyJson, v.createdAt, v.createdBy, v.updatedAt, v.updatedBy) "
            + "from RubricVersion v ";

    @Query(SUMMARY_SELECT + "where v.rubricId = :rubricId and v.deleted = false")
    List<RubricVersion> findSummariesByRubricId(@Param("rubricId") String rubricId);

    @Query(SUMMARY_SELECT + "where v.rubricId = :rubricId and v.status = :status and v.deleted = false")
    List<RubricVersion> findSummariesByRubricIdAndStatus(@Param("rubricId") String rubricId,
                                                         @Param("status") RubricVersionStatus status);

    @Query(SUMMARY_SELECT + "where v.rubricId in :rubricIds and v.deleted = false")
    List<RubricVersion> findSummariesByRubricIdIn(@Param("rubricIds") Collection<String> rubricIds);

    @Query(SUMMARY_SELECT + "where v.rubricId in :rubricIds and v.status = :status and v.deleted = false")
    List<RubricVersion> findSummariesByRubricIdInAndStatus(@Param("rubricIds") Collection<String> rubricIds,
                                                           @Param("status") RubricVersionStatus status);

    // Every read below finds live versions only: a soft deleted version (deleted = true) is hidden from all of them.
    // The exceptions say so.

    // Semver ordering is semantic, not lexical — callers sort with Semver.versionComparator()
    List<RubricVersion> findByRubricIdAndDeletedFalse(String rubricId);

    // the live version saved most recently: the latest updatedAt, the newest row on a tie
    Optional<RubricVersion> findFirstByRubricIdAndDeletedFalseOrderByUpdatedAtDescRubricVersionIdDesc(String rubricId);

    List<RubricVersion> findByRubricIdAndStatusAndDeletedFalse(String rubricId, RubricVersionStatus status);

    // the semver and status of each version of a rubric, and nothing else: no definition JSON is read
    @Query("select new com.lantanagroup.link.validation.records.RubricVersionKey(v.semver, v.status) "
            + "from RubricVersion v where v.rubricId = :rubricId and v.deleted = false")
    List<RubricVersionKey> findKeysByRubricId(@Param("rubricId") String rubricId);

    // the id, semver and description of every version of these rubrics, and nothing else: no definition JSON is read.
    // Callers pass one page of ids (at most PageParams.MAX_SIZE), well inside SQL Server's limit of 2,100 parameters
    @Query("select new com.lantanagroup.link.validation.records.RubricVersionRef(v.rubricId, v.semver, v.title) "
            + "from RubricVersion v where v.rubricId in :rubricIds and v.deleted = false")
    List<RubricVersionRef> findRefsByRubricIdIn(@Param("rubricIds") Collection<String> rubricIds);

    // at most one: (rubric_id, semver) is unique among live versions (uq_rv_rubric_semver_live)
    Optional<RubricVersion> findByRubricIdAndSemverAndDeletedFalse(String rubricId, String semver);

    // Batch-load versions for a page of rubrics (avoids N+1 in the rubric list endpoint)
    List<RubricVersion> findByRubricIdInAndDeletedFalse(Collection<String> rubricIds);

    List<RubricVersion> findByRubricIdInAndStatusAndDeletedFalse(Collection<String> rubricIds,
                                                                RubricVersionStatus status);

    // only touch the dry-run columns, a full entity save could clobber a concurrent publish/retire
    @Transactional
    @Modifying
    @Query("update RubricVersion v set v.dryRunCompletedAt = :completedAt, v.dryRunStatus = :status "
            + "where v.rubricVersionId = :rubricVersionId")
    int recordDryRun(@Param("rubricVersionId") Long rubricVersionId,
                     @Param("status") RubricResultStatus status,
                     @Param("completedAt") OffsetDateTime completedAt);

    // guarded DRAFT->PUBLISHED: keep the status check in the WHERE so it runs under the update's
    // row lock. two concurrent publishes can't both win — the first flips the row (1), the rest
    // see it's no longer DRAFT and touch nothing (0). returns rows affected.
    @Transactional
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    // the checksum is guarded too, so the definition published is the one the caller checked (its dry run);
    // a draft replaced in between changes the checksum and this touches nothing. So is deleted: a draft soft deleted
    // in between is not published
    @Query("update RubricVersion v set v.status = :target, v.publishedAt = :publishedAt, v.publishedBy = :publishedBy "
            + "where v.rubricVersionId = :rubricVersionId and v.status = :expected and v.checksum = :checksum "
            + "and v.deleted = false")
    int publishIfStatus(@Param("rubricVersionId") Long rubricVersionId,
                        @Param("expected") RubricVersionStatus expected,
                        @Param("checksum") String checksum,
                        @Param("target") RubricVersionStatus target,
                        @Param("publishedAt") OffsetDateTime publishedAt,
                        @Param("publishedBy") String publishedBy);

    // guarded draft replacement, like publish: the status (and, when the caller sent If-Match, the checksum it
    // read) is checked under the update's row lock, so a save made on a stale read touches nothing (0 rows)
    // instead of writing a DRAFT back over a version published in between, or over another person's save.
    // The dry run is cleared only when the definition changes; the CASE reads the row's checksum before the
    // update, so a dry run recorded since the caller's read survives a save that changes nothing.
    // updatedAt/updatedBy move the same way, only when the definition changes. createdBy is never touched: it
    // stays whoever first registered the version. A draft soft deleted since the caller's read is not written to.
    @Transactional
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("update RubricVersion v set v.checksum = :checksum, v.definitionJson = :definitionJson, "
            + "v.dimensionsJson = :dimensionsJson, v.applicableContextJson = :applicableContextJson, "
            + "v.scoringPolicyJson = :scoringPolicyJson, v.title = :title, v.owner = :owner, "
            + "v.updatedAt = case when v.checksum = :checksum then v.updatedAt else :updatedAt end, "
            + "v.updatedBy = case when v.checksum = :checksum then v.updatedBy else :updatedBy end, "
            + "v.dryRunCompletedAt = case when v.checksum = :checksum then v.dryRunCompletedAt else null end, "
            + "v.dryRunStatus = case when v.checksum = :checksum then v.dryRunStatus else null end "
            + "where v.rubricVersionId = :rubricVersionId and v.status = :draft and v.deleted = false "
            + "and (:expectedChecksum is null or v.checksum = :expectedChecksum)")
    int replaceDraftIfUnchanged(@Param("rubricVersionId") Long rubricVersionId,
                                @Param("draft") RubricVersionStatus draft,
                                @Param("expectedChecksum") String expectedChecksum,
                                @Param("checksum") String checksum,
                                @Param("definitionJson") String definitionJson,
                                @Param("dimensionsJson") String dimensionsJson,
                                @Param("applicableContextJson") String applicableContextJson,
                                @Param("scoringPolicyJson") String scoringPolicyJson,
                                @Param("title") String title,
                                @Param("owner") String owner,
                                @Param("updatedAt") OffsetDateTime updatedAt,
                                @Param("updatedBy") String updatedBy);

    // same trick for retire: only a PUBLISHED version is retired, so a double retire is a no-op (0 rows) and we
    // don't overwrite retiredAt/retiredBy or record a second event
    @Transactional
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("update RubricVersion v set v.status = :retired, v.retiredAt = :retiredAt, v.retiredBy = :retiredBy "
            + "where v.rubricVersionId = :rubricVersionId and v.status = :published and v.deleted = false")
    int retireIfPublished(@Param("rubricVersionId") Long rubricVersionId,
                          @Param("published") RubricVersionStatus published,
                          @Param("retired") RubricVersionStatus retired,
                          @Param("retiredAt") OffsetDateTime retiredAt,
                          @Param("retiredBy") String retiredBy);

    // guarded delete of a draft: the status check runs under the delete's row lock, so a version that
    // was published or retired between the caller's read and here is left alone (0 rows)
    @Transactional
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("delete from RubricVersion v where v.rubricVersionId = :rubricVersionId and v.status = :expected")
    int deleteIfStatus(@Param("rubricVersionId") Long rubricVersionId,
                       @Param("expected") RubricVersionStatus expected);

    // for a delete made on condition that the draft is the one the caller read: a draft saved in between
    // changes the checksum and this touches nothing
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("delete from RubricVersion v where v.rubricVersionId = :rubricVersionId and v.status = :expected "
            + "and v.checksum = :checksum")
    int deleteIfStatusAndChecksum(@Param("rubricVersionId") Long rubricVersionId,
                                  @Param("expected") RubricVersionStatus expected,
                                  @Param("checksum") String checksum);

    // guarded soft delete of a draft, like the delete above: the status (and, when the caller sent If-Match, the
    // checksum it read) is checked under the update's row lock, so a version published, retired, saved again or
    // already soft deleted between the caller's read and here is left alone (0 rows)
    @Transactional
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("update RubricVersion v set v.deleted = true, v.deletedAt = :deletedAt, v.deletedBy = :deletedBy "
            + "where v.rubricVersionId = :rubricVersionId and v.status = :expected and v.deleted = false "
            + "and (:expectedChecksum is null or v.checksum = :expectedChecksum)")
    int softDeleteIfStatus(@Param("rubricVersionId") Long rubricVersionId,
                           @Param("expected") RubricVersionStatus expected,
                           @Param("expectedChecksum") String expectedChecksum,
                           @Param("deletedAt") OffsetDateTime deletedAt,
                           @Param("deletedBy") String deletedBy);

    // every owner a live version has, for the list's version owner filter. Versions without one are left out
    @Query("select distinct v.owner from RubricVersion v where v.deleted = false and v.owner is not null")
    List<String> findDistinctLiveVersionOwners();

    // live versions per status, as [status, count] rows in one grouped query. a status with no versions has no row
    @Query("select v.status, count(v) from RubricVersion v where v.deleted = false group by v.status")
    List<Object[]> countGroupedByStatus();

    // every version row of the rubric, soft deleted ones included: they still refer to the rubric's row
    long countByRubricId(String rubricId);

    // a count, not entities, so it reads the database and not versions this transaction already loaded
    long countByRubricIdAndStatusAndRubricVersionIdNot(String rubricId, RubricVersionStatus status,
                                                       Long rubricVersionId);
}
