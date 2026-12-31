package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.configs.PipelineRubricConfig;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.RubricDryRunRequiredException;
import com.lantanagroup.link.validation.exceptions.RubricInUseException;
import com.lantanagroup.link.validation.exceptions.RubricLifecycleException;
import com.lantanagroup.link.validation.exceptions.RubricPreconditionFailedException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import com.lantanagroup.link.validation.models.Semver;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.utils.DateTimeUtils;
import com.lantanagroup.link.shared.utils.LogUtils;
import lombok.RequiredArgsConstructor;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.time.OffsetDateTime;
import java.util.Optional;

/**
 * What happens to a rubric version once it is saved: publishing a draft, retiring a published version, and deleting or
 * soft deleting a draft. Each change is a guarded update, so of two made at once only one takes effect.
 */
@Service
@RequiredArgsConstructor
public class RubricLifecycleService {

    private static final Logger logger = LoggerFactory.getLogger(RubricLifecycleService.class);

    private final RubricRepository rubricRepository;
    private final RubricVersionRepository rubricVersionRepository;
    private final RubricCheckRepository rubricCheckRepository;
    private final RubricLifecycleEventRepository lifecycleEventRepository;
    private final RubricDryRunConfig dryRunConfig;
    private final RubricCacheService rubricCacheService;
    private final PipelineRubricConfig pipelineRubricConfig;

    @Transactional
    public RubricVersion publish(String rubricId, String semver, String publishedBy) {
        final String normalizedSemver = Semver.normalize(semver);
        RubricVersion v = rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
        if (v.getStatus() != RubricVersionStatus.DRAFT) {
            throw new RubricLifecycleException(rubricId, normalizedSemver, v.getStatus(), "publish");
        }
        // a completed dry run is required, but its business verdict is not — a rubric that
        // executes cleanly and correctly flags an UNACCEPTABLE test payload must still be
        // publishable. only a dry run that never completed (dryRunCompletedAt == null, e.g. it
        // was never run, or the definition changed since, or execution itself threw) blocks this.
        if (dryRunConfig.isRequiredForPublish() && v.getDryRunCompletedAt() == null) {
            throw new RubricDryRunRequiredException(rubricId, normalizedSemver);
        }
        // the status check above can go stale before we write, so flip it with a guarded update
        // instead of setStatus + save. only one concurrent publish gets a row back.
        OffsetDateTime publishedAt = DateTimeUtils.now();
        // the checksum is guarded as well, so a draft replaced after the dry-run check above is not published
        int updated = rubricVersionRepository.publishIfStatus(v.getRubricVersionId(), RubricVersionStatus.DRAFT,
                v.getChecksum(), RubricVersionStatus.PUBLISHED, publishedAt, publishedBy);
        if (updated == 0) {
            // someone else transitioned or replaced it first — re-read so the 409 reports the real status
            RubricVersion current = rubricVersionRepository
                    .findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                    .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
            if (current.getStatus() == RubricVersionStatus.DRAFT) {
                throw RubricLifecycleException.changedWhilePublishing(rubricId, normalizedSemver);
            }
            throw new RubricLifecycleException(rubricId, normalizedSemver, current.getStatus(), "publish");
        }
        // the update cleared the persistence context; patch the fields on the entity we return
        v.setStatus(RubricVersionStatus.PUBLISHED);
        v.setPublishedAt(publishedAt);
        v.setPublishedBy(publishedBy);
        // drop the stale DRAFT snapshot and the latest pointer — this may be the new latest
        rubricCacheService.evictVersion(rubricId, normalizedSemver);
        lifecycleEventRepository.save(RubricLifecycleEvent.of(rubricId, normalizedSemver,
                RubricLifecycleAction.PUBLISHED, publishedBy, v.getChecksum()));
        logger.info("Published rubric {} v{} by {}",
                LogUtils.sanitize(rubricId), LogUtils.sanitize(normalizedSemver), LogUtils.sanitize(publishedBy));
        return v;
    }

    @Transactional
    public RubricVersion retire(String rubricId, String semver, String retiredBy) {
        final String normalizedSemver = Semver.normalize(semver);
        // while the pipeline decides on this rubric, retires of it run one at a time, so two retires of its
        // last two published versions can't each count the other as the one left
        boolean pipelineRubric = pipelineRubricConfig.decidesOn(rubricId);
        if (pipelineRubric) {
            rubricRepository.lockById(rubricId);
        }
        RubricVersion v = rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
        // only a published version is retired: a draft that is not wanted is deleted, and re-retiring is blocked so
        // retiredAt/retiredBy and the audit trail stay intact
        if (v.getStatus() == RubricVersionStatus.DRAFT) {
            throw RubricLifecycleException.draftNotRetirable(rubricId, normalizedSemver);
        }
        if (v.getStatus() != RubricVersionStatus.PUBLISHED) {
            throw new RubricLifecycleException(rubricId, normalizedSemver, v.getStatus(), "retire");
        }
        // the pipeline evaluates the newest published version; with none left every ReadyForValidation
        // fails, retries and ends on the error topic, and no ValidationComplete is sent
        if (pipelineRubric
                && rubricVersionRepository.countByRubricIdAndStatusAndRubricVersionIdNot(
                        rubricId, RubricVersionStatus.PUBLISHED, v.getRubricVersionId()) == 0) {
            throw new RubricInUseException(rubricId, normalizedSemver);
        }
        // guarded update like publish — if it was retired between our read and here we get 0 rows
        OffsetDateTime retiredAt = DateTimeUtils.now();
        int updated = rubricVersionRepository.retireIfPublished(
                v.getRubricVersionId(), RubricVersionStatus.PUBLISHED, RubricVersionStatus.RETIRED, retiredAt,
                retiredBy);
        if (updated == 0) {
            RubricVersion current = rubricVersionRepository
                    .findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                    .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
            throw new RubricLifecycleException(rubricId, normalizedSemver, current.getStatus(), "retire");
        }
        v.setStatus(RubricVersionStatus.RETIRED);
        v.setRetiredAt(retiredAt);
        v.setRetiredBy(retiredBy);
        // drop the cached entry and the latest pointer so nothing keeps evaluating this version
        rubricCacheService.evictVersion(rubricId, normalizedSemver);
        lifecycleEventRepository.save(RubricLifecycleEvent.of(rubricId, normalizedSemver,
                RubricLifecycleAction.RETIRED, retiredBy, v.getChecksum()));
        logger.info("Retired rubric {} v{} by {}",
                LogUtils.sanitize(rubricId), LogUtils.sanitize(normalizedSemver), LogUtils.sanitize(retiredBy));
        return v;
    }

    /**
     * Deletes a version that is still a DRAFT, with its checks. A draft was never published, so nothing
     * was ever evaluated against it and no result refers to it. When it was the rubric's only version the
     * rubric goes with it, history included; otherwise the deletion is recorded in the rubric's history.
     */
    @Transactional
    public void deleteDraft(String rubricId, String semver, String deletedBy) {
        deleteDraft(rubricId, semver, deletedBy, null);
    }

    /**
     * Deletes a draft as {@link #deleteDraft(String, String, String)} does, but given an expected checksum,
     * only while the draft is still the one the caller read: one saved again since then, by anyone, is kept
     * and the delete refused with {@link RubricPreconditionFailedException}. A draft that is already gone is
     * still not found; there is nothing left to lose.
     */
    @Transactional
    public void deleteDraft(String rubricId, String semver, String deletedBy, String expectedChecksum) {
        final String normalizedSemver = Semver.normalize(semver);
        RubricVersion v = draftToDelete(rubricId, normalizedSemver, expectedChecksum);
        String checksum = v.getChecksum();
        rubricCheckRepository.deleteByRubricVersionId(v.getRubricVersionId());
        // guarded like publish and retire: if it stopped being a DRAFT between our read and here, or was saved
        // again when the caller made that a condition, nothing is deleted, and throwing rolls the checks'
        // deletion back with the transaction
        int deleted = expectedChecksum != null
                ? rubricVersionRepository.deleteIfStatusAndChecksum(
                        v.getRubricVersionId(), RubricVersionStatus.DRAFT, checksum)
                : rubricVersionRepository.deleteIfStatus(v.getRubricVersionId(), RubricVersionStatus.DRAFT);
        if (deleted == 0) {
            throw lostDeleteRace(rubricId, normalizedSemver, expectedChecksum);
        }
        boolean lastVersion = rubricVersionRepository.countByRubricId(rubricId) == 0;
        if (lastVersion) {
            // a rubric with no versions is nothing; its history goes first, the events reference it
            lifecycleEventRepository.deleteByRubricId(rubricId);
            rubricRepository.deleteById(rubricId);
        } else {
            lifecycleEventRepository.save(RubricLifecycleEvent.of(rubricId, normalizedSemver,
                    RubricLifecycleAction.DELETED, deletedBy, checksum));
        }
        rubricCacheService.evictVersion(rubricId, normalizedSemver);
        logger.info("Deleted draft rubric {} v{} by {}{}",
                LogUtils.sanitize(rubricId), LogUtils.sanitize(normalizedSemver), LogUtils.sanitize(deletedBy),
                lastVersion ? " (its only version; the rubric was removed)" : "");
    }

    /**
     * Soft deletes a version that is still a DRAFT, with its checks: both keep their rows, marked deleted, and the
     * version records when and by whom. From then on the version is hidden from every read and from the pipeline,
     * as if it had never been saved, and its semver can be saved again as a new version of the rubric. The rubric
     * keeps its row and history even when this was its last live version; it is shown again once a new version is
     * saved. The soft delete is recorded in the rubric's history. The rubric's title, owner and updatedAt are then
     * taken from its live version saved most recently, so none of them still comes from the deleted one.
     * <p>
     * Given an expected checksum, only while the draft is still the one the caller read, as
     * {@link #deleteDraft(String, String, String, String)} does.
     *
     * @throws RubricVersionNotFoundException     when there is no live version under that semver
     * @throws RubricLifecycleException           when the version is not a DRAFT
     * @throws RubricPreconditionFailedException  when the draft was saved again since the caller read it
     */
    @Transactional
    public void softDeleteDraft(String rubricId, String semver, String deletedBy, String expectedChecksum) {
        final String normalizedSemver = Semver.normalize(semver);
        // the rubric's title, owner and updatedAt are taken again from its live versions below: with its row locked
        // first, soft deletes of one rubric run one at a time, and each reads the versions the other left
        rubricRepository.lockById(rubricId);
        RubricVersion v = draftToDelete(rubricId, normalizedSemver, expectedChecksum);
        String checksum = v.getChecksum();
        // guarded like the delete: if it stopped being a live DRAFT between our read and here, or was saved again
        // when the caller made that a condition, nothing is marked
        int deleted = rubricVersionRepository.softDeleteIfStatus(v.getRubricVersionId(), RubricVersionStatus.DRAFT,
                expectedChecksum != null ? checksum : null, DateTimeUtils.now(), deletedBy);
        if (deleted == 0) {
            throw lostDeleteRace(rubricId, normalizedSemver, expectedChecksum);
        }
        rubricCheckRepository.softDeleteByRubricVersionId(v.getRubricVersionId());
        restoreRubricFromLiveVersions(rubricId);
        lifecycleEventRepository.save(RubricLifecycleEvent.of(rubricId, normalizedSemver,
                RubricLifecycleAction.DELETED, deletedBy, checksum));
        rubricCacheService.evictVersion(rubricId, normalizedSemver);
        logger.info("Soft deleted draft rubric {} v{} by {}",
                LogUtils.sanitize(rubricId), LogUtils.sanitize(normalizedSemver), LogUtils.sanitize(deletedBy));
    }

    // Sets the rubric's title, owner and updatedAt from its live version saved most recently. A rubric with no live
    // version left is hidden, and keeps them until a save brings it back and sets them anew.
    private void restoreRubricFromLiveVersions(String rubricId) {
        rubricVersionRepository.findFirstByRubricIdAndDeletedFalseOrderByUpdatedAtDescRubricVersionIdDesc(rubricId)
                .ifPresent(latest -> rubricRepository.updateTitleOwnerAndUpdatedAt(rubricId,
                        RubricRegistryService.rubricTitle(rubricId, latest.getTitle()), latest.getOwner(),
                        latest.getUpdatedAt()));
    }

    // the live draft a delete or soft delete is asked for, refused unless it is a DRAFT and, given an expected
    // checksum, still the one the caller read
    private RubricVersion draftToDelete(String rubricId, String normalizedSemver, String expectedChecksum) {
        RubricVersion v = rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
        if (v.getStatus() != RubricVersionStatus.DRAFT) {
            throw new RubricLifecycleException(rubricId, normalizedSemver, v.getStatus(), "delete");
        }
        if (expectedChecksum != null && !expectedChecksum.equalsIgnoreCase(v.getChecksum())) {
            throw RubricPreconditionFailedException.changed(rubricId, normalizedSemver);
        }
        return v;
    }

    // why a guarded delete or soft delete touched nothing, read back after the fact: the draft is gone (404), was
    // published or retired (409), or, when the caller made it a condition, was saved again (412)
    private RuntimeException lostDeleteRace(String rubricId, String normalizedSemver, String expectedChecksum) {
        Optional<RubricVersion> current =
                rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver);
        if (current.isEmpty()) {
            return new RubricVersionNotFoundException(rubricId, normalizedSemver);
        }
        if (expectedChecksum != null && current.get().getStatus() == RubricVersionStatus.DRAFT) {
            // still a draft, so only the checksum guard can have stopped it
            return RubricPreconditionFailedException.changed(rubricId, normalizedSemver);
        }
        return new RubricLifecycleException(rubricId, normalizedSemver, current.get().getStatus(), "delete");
    }
}
