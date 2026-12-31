package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.PipelineRubricConfig;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.RubricDryRunRequiredException;
import com.lantanagroup.link.validation.exceptions.RubricInUseException;
import com.lantanagroup.link.validation.exceptions.RubricLifecycleException;
import com.lantanagroup.link.validation.exceptions.RubricNotFoundException;
import com.lantanagroup.link.validation.exceptions.RubricPreconditionFailedException;
import com.lantanagroup.link.validation.exceptions.RubricVersionConflictException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.PageParams;
import com.lantanagroup.link.validation.models.RubricIdSemverCheckDto;
import com.lantanagroup.link.validation.models.RubricIdVersionsDto;
import com.lantanagroup.link.validation.models.RubricSearchRequest;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.models.Semver;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import com.lantanagroup.link.validation.records.PagedData;
import com.lantanagroup.link.validation.records.RubricSavePrecondition;
import com.lantanagroup.link.validation.records.RubricSearch;
import com.lantanagroup.link.validation.records.RubricSearchResult;
import com.lantanagroup.link.validation.records.RubricSearchSort;
import com.lantanagroup.link.validation.utils.StoredDefinitions;
import com.lantanagroup.link.validation.records.RubricVersionKey;
import com.lantanagroup.link.validation.records.RubricVersionRef;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricSpecifications;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.utils.DateTimeUtils;
import com.lantanagroup.link.validation.utils.Sha256;
import com.lantanagroup.link.shared.utils.LogUtils;
import lombok.RequiredArgsConstructor;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Pageable;
import org.springframework.data.domain.Sort;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.Collection;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.TreeSet;
import java.util.regex.Pattern;
import java.util.stream.Collectors;

@Service
@RequiredArgsConstructor
public class RubricRegistryService {

    private static final Logger logger = LoggerFactory.getLogger(RubricRegistryService.class);

    private static final Pattern SEMVER = Pattern.compile(RubricVersionPayloadDto.SEMVER_PATTERN);

    /** The fewest characters the rubric id search takes, once spaces are trimmed. */
    public static final int ID_SEARCH_MIN_LENGTH = 3;
    /** The most characters the rubric id search takes: the longest a rubric id can be. */
    public static final int ID_SEARCH_MAX_LENGTH = RubricVersionPayloadDto.ID_MAX_LENGTH;

    private final RubricRepository rubricRepository;
    private final RubricVersionRepository rubricVersionRepository;
    private final RubricCheckRepository rubricCheckRepository;
    private final RubricLifecycleEventRepository lifecycleEventRepository;
    private final RubricDefinitionValidator definitionValidator;
    private final ObjectMapper objectMapper;
    private final RubricDryRunConfig dryRunConfig;
    private final RubricCacheService rubricCacheService;
    private final PipelineRubricConfig pipelineRubricConfig;

    @Transactional
    public RubricVersion registerVersion(RubricVersionPayloadDto payload, String actor) {
        return registerVersion(payload, actor, RubricSavePrecondition.NONE);
    }

    /**
     * Registers a version as a DRAFT, or replaces the DRAFT already registered under that semver.
     *
     * @param precondition what the caller says the version's state is. A save made on stale knowledge is
     *                     refused with {@link RubricPreconditionFailedException} instead of replacing a
     *                     draft the caller has not seen. {@link RubricSavePrecondition#NONE} replaces a
     *                     draft whatever it holds
     */
    @Transactional
    public RubricVersion registerVersion(RubricVersionPayloadDto payload, String actor,
                                         RubricSavePrecondition precondition) {
        return register(payload, actor, precondition).version();
    }

    /**
     * What a register did: the version as saved, the rubric as the save left it (so the caller need not read it
     * again), and whether it was created ({@code true}) or an existing
     * draft was replaced in place ({@code false}). The controller answers 201 for the one and 200 for the other.
     */
    public record RegisteredVersion(RubricVersion version, Rubric rubric, boolean created) {
    }

    /**
     * {@link #registerVersion(RubricVersionPayloadDto, String, RubricSavePrecondition)}, also saying whether the
     * version was created or a draft replaced.
     */
    @Transactional
    public RegisteredVersion register(RubricVersionPayloadDto payload, String actor,
                                      RubricSavePrecondition precondition) {
        definitionValidator.validate(payload);
        // "01.2.3" and "1.2.3" are the same version — normalize before it's ever looked up or stored
        payload.setSemver(Semver.normalize(payload.getSemver()));

        // re-registering a DRAFT replaces it in place. published/retired versions are
        // immutable, callers have to bump the semver
        Optional<RubricVersion> existing =
                rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(payload.getId(), payload.getSemver());
        if (existing.isPresent() && existing.get().getStatus() != RubricVersionStatus.DRAFT) {
            throw new RubricVersionConflictException(
                    payload.getId(), payload.getSemver(), existing.get().getStatus());
        }
        checkPrecondition(precondition, payload, existing);
        String definitionJson = definitionToStore(payload, existing);
        String checksum = sha256(definitionJson);

        // The rubric row is identity only (id, title, owner). Declarative metadata (dimensions,
        // applicableContext, scoringPolicy) is version-scoped and lives on the
        // rubric_version row below. Refresh title/owner on each register so they track the newest
        // register instead of freezing at the first version.
        String title = rubricTitle(payload.getId(), payload.getDescription());
        Rubric rubric = rubricRepository.findById(payload.getId()).orElse(null);
        if (rubric == null) {
            rubric = rubricRepository.save(Rubric.builder()
                    .rubricId(payload.getId())
                    .title(title)
                    .owner(payload.getOwner())
                    .build());
        } else {
            if (existing.isEmpty() && !rubricRepository.existsWithLiveVersionById(rubric.getRubricId())) {
                // every version it had was soft deleted, so it was hidden: it comes back as a new rubric would be
                // created, dated by this save (the update moves updatedAt too)
                rubric.setCreatedAt(DateTimeUtils.now());
            }
            rubric.setTitle(title);
            rubric.setOwner(payload.getOwner());
            rubricRepository.save(rubric);
        }

        RubricVersion version;
        if (existing.isPresent()) {
            version = existing.get();
            // guarded update, not a read-modify-save: the checks above read the row without a lock, so they are
            // repeated in the update's WHERE. With If-Match the checksum read is required too; without it a save
            // still replaces whatever the draft holds, but never a version that stopped being a draft. The update
            // also clears the dry run when the definition changes (the old one was against another definition).
            String expectedChecksum = precondition != null && precondition.expectedChecksum() != null
                    ? version.getChecksum()
                    : null;
            String dimensionsJson = writeJson(payload.getDimensions());
            String applicableContextJson = writeJson(payload.getApplicableContext());
            String scoringPolicyJson = writeJson(payload.getScoringPolicy());
            OffsetDateTime updatedAt = DateTimeUtils.now();
            int updated = rubricVersionRepository.replaceDraftIfUnchanged(version.getRubricVersionId(),
                    RubricVersionStatus.DRAFT, expectedChecksum, checksum, definitionJson, dimensionsJson,
                    applicableContextJson, scoringPolicyJson, payload.getDescription(), payload.getOwner(),
                    updatedAt, actor);
            if (updated == 0) {
                throw lostDraftRace(payload, version.getRubricVersionId());
            }
            // the update cleared the persistence context; patch the entity we return to match the row, as publish does
            if (!checksum.equals(version.getChecksum())) {
                version.setDryRunCompletedAt(null);
                version.setDryRunStatus(null);
                version.setUpdatedAt(updatedAt);
                version.setUpdatedBy(actor);
            }
            version.setChecksum(checksum);
            version.setDefinitionJson(definitionJson);
            version.setDimensionsJson(dimensionsJson);
            version.setApplicableContextJson(applicableContextJson);
            version.setScoringPolicyJson(scoringPolicyJson);
            version.setTitle(payload.getDescription());
            version.setOwner(payload.getOwner());
            // soft-delete the old checks, the new payload's checks replace them
            rubricCheckRepository.softDeleteByRubricVersionId(version.getRubricVersionId());
        } else {
            version = RubricVersion.builder()
                    .rubricId(rubric.getRubricId())
                    .semver(payload.getSemver())
                    .status(RubricVersionStatus.DRAFT)
                    .checksum(checksum)
                    .definitionJson(definitionJson)
                    .dimensionsJson(writeJson(payload.getDimensions()))
                    .applicableContextJson(writeJson(payload.getApplicableContext()))
                    .scoringPolicyJson(writeJson(payload.getScoringPolicy()))
                    .title(payload.getDescription())
                    .owner(payload.getOwner())
                    .createdBy(actor)
                    .updatedBy(actor)
                    .build();
            try {
                // flush so a concurrent registration that won the uq_rv_rubric_semver race
                // surfaces here rather than at commit, and reports the same 409 as the pre-check
                version = rubricVersionRepository.saveAndFlush(version);
            } catch (DataIntegrityViolationException e) {
                throw new RubricVersionConflictException(payload.getId(), payload.getSemver());
            }
        }

        List<RubricCheck> checks = new ArrayList<>();
        for (CheckDto c : payload.getChecks()) {
            checks.add(c.toCheck(version.getRubricVersionId(), writeJson(c.getParameters())));
        }
        rubricCheckRepository.saveAll(checks);
        // a draft re-register replaces the definition and checks in place, so drop any
        // cached snapshot of this version
        rubricCacheService.evictVersion(payload.getId(), payload.getSemver());
        recordEvent(rubric.getRubricId(), payload.getSemver(), RubricLifecycleAction.REGISTERED, actor, checksum);
        logger.info("{} rubric {} v{} with {} checks (status=DRAFT)",
                existing.isPresent() ? "Re-registered (draft replaced)" : "Registered",
                LogUtils.sanitize(rubric.getRubricId()), LogUtils.sanitize(payload.getSemver()), checks.size());
        return new RegisteredVersion(version, rubric, existing.isEmpty());
    }

    @Transactional
    public RubricVersion publish(String rubricId, String semver, String publishedBy) {
        final String normalizedSemver = Semver.normalize(semver);
        RubricVersion v = rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
        if (v.getStatus() != RubricVersionStatus.DRAFT) {
            throw new RubricLifecycleException(rubricId, normalizedSemver, v.getStatus(), "publish");
        }
        if (dryRunConfig.isRequiredForPublish()) {
            // a completed dry run is required, but its business verdict is not ΓÇö a rubric that
            // executes cleanly and correctly flags an UNACCEPTABLE test payload must still be
            // publishable. only a dry run that never completed (dryRunCompletedAt == null, e.g. it
            // was never run, or the definition changed since, or execution itself threw) blocks this.
            if (v.getDryRunCompletedAt() == null) {
                throw new RubricDryRunRequiredException(rubricId, normalizedSemver);
            }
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
        recordEvent(rubricId, normalizedSemver, RubricLifecycleAction.PUBLISHED, publishedBy, v.getChecksum());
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
                v.getRubricVersionId(), RubricVersionStatus.PUBLISHED, RubricVersionStatus.RETIRED, retiredAt, retiredBy);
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
        recordEvent(rubricId, normalizedSemver, RubricLifecycleAction.RETIRED, retiredBy, v.getChecksum());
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
                ? rubricVersionRepository.deleteIfStatusAndChecksum(v.getRubricVersionId(), RubricVersionStatus.DRAFT, checksum)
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
            recordEvent(rubricId, normalizedSemver, RubricLifecycleAction.DELETED, deletedBy, checksum);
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
        recordEvent(rubricId, normalizedSemver, RubricLifecycleAction.DELETED, deletedBy, checksum);
        rubricCacheService.evictVersion(rubricId, normalizedSemver);
        logger.info("Soft deleted draft rubric {} v{} by {}",
                LogUtils.sanitize(rubricId), LogUtils.sanitize(normalizedSemver), LogUtils.sanitize(deletedBy));
    }

    // A draft saved while the description was called title is stored under that name. Sent again with nothing changed,
    // it is still that definition: it keeps its stored form and checksum, and with them its dry run.
    private String definitionToStore(RubricVersionPayloadDto payload, Optional<RubricVersion> existing) {
        String definitionJson = writeJson(payload);
        if (payload.getDescription() == null || existing.isEmpty()) {
            return definitionJson;
        }
        String beforeRename = StoredDefinitions.beforeRename(definitionJson);
        return sha256(beforeRename).equalsIgnoreCase(existing.get().getChecksum()) ? beforeRename : definitionJson;
    }

    // a rubric is titled by its version's description, or by its id when the version has none
    private static String rubricTitle(String rubricId, String versionTitle) {
        return versionTitle != null ? versionTitle : rubricId;
    }

    // Sets the rubric's title, owner and updatedAt from its live version saved most recently. A rubric with no live
    // version left is hidden, and keeps them until a save brings it back and sets them anew.
    private void restoreRubricFromLiveVersions(String rubricId) {
        rubricVersionRepository.findFirstByRubricIdAndDeletedFalseOrderByUpdatedAtDescRubricVersionIdDesc(rubricId)
                .ifPresent(latest -> rubricRepository.updateTitleOwnerAndUpdatedAt(rubricId,
                        rubricTitle(rubricId, latest.getTitle()), latest.getOwner(), latest.getUpdatedAt()));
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

    /**
     * What registering this definition would do, without doing it: runs the same rules, and reports the
     * checksum it would be stored with and the version already registered under its id and semver, if any.
     * The payload's semver is put in canonical form, as registering does.
     *
     * @throws com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException when registering would be refused
     */
    @Transactional(readOnly = true)
    public DefinitionPreview preview(RubricVersionPayloadDto payload) {
        definitionValidator.validate(payload);
        payload.setSemver(Semver.normalize(payload.getSemver()));
        Optional<RubricVersion> existing = existingVersion(payload);
        return new DefinitionPreview(sha256(definitionToStore(payload, existing)), existing.orElse(null),
                rubricExists(payload.getId()));
    }

    /**
     * The version already registered under a payload's id and semver, when both are usable enough to look
     * one up. Never throws on a malformed payload: it is also asked about definitions that failed validation.
     */
    @Transactional(readOnly = true)
    public Optional<RubricVersion> existingVersion(RubricVersionPayloadDto payload) {
        if (payload.getId() == null || payload.getId().isBlank() || payload.getSemver() == null) {
            return Optional.empty();
        }
        try {
            return rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(payload.getId(),
                    Semver.normalize(payload.getSemver()));
        } catch (IllegalArgumentException e) {
            return Optional.empty(); // not a semver, so no version can be registered under it
        }
    }

    public boolean rubricExists(String rubricId) {
        return rubricId != null && !rubricId.isBlank() && rubricRepository.existsWithLiveVersionById(rubricId);
    }

    /**
     * Checks an id and a semver being typed for a new version, by the same rules a save applies, and says whether
     * each is already taken. Nothing is created, and a bad form is an answer, not an error.
     *
     * <p>Only a valid id is looked up, and only a valid semver: neither could have been saved otherwise. A valid
     * semver is looked up in the normalised form saves use, so {@code 01.2.3} finds {@code 1.2.3}.
     */
    @Transactional(readOnly = true)
    public RubricIdSemverCheckDto checkIdAndSemver(String rubricId, String semver) {
        // the id rules of a save (RubricVersionPayloadDto): length and form, nothing trimmed
        boolean idValid = RubricDefinitionValidator.isValidId(rubricId);
        boolean idExists = idValid && rubricRepository.existsWithLiveVersionById(rubricId);
        // one query gives both whether the version is taken and the highest version. Only each version's semver and
        // status are read, not its definition
        List<RubricVersionKey> versions = idExists ? rubricVersionRepository.findKeysByRubricId(rubricId) : List.of();

        boolean semverValid = isRegistrableSemver(semver);
        Optional<RubricVersionKey> existing = Optional.empty();
        if (semverValid) {
            String normalized = Semver.normalize(semver);
            existing = versions.stream().filter(v -> normalized.equals(v.semver())).findFirst();
        }

        return new RubricIdSemverCheckDto(
                new RubricIdSemverCheckDto.IdCheck(rubricId, idValid, idExists),
                new RubricIdSemverCheckDto.SemverCheck(semver, semverValid, existing.isPresent(),
                        existing.map(RubricVersionKey::status).orElse(null)),
                suggestSemver(versions));
    }

    // the semver rules of a save (RubricVersionPayloadDto and RubricDefinitionValidator): at most 32 characters,
    // MAJOR.MINOR.PATCH with nothing around it, each number in range, and not 0.0.0
    private static boolean isRegistrableSemver(String semver) {
        return semver != null
                && semver.length() <= RubricVersionPayloadDto.SEMVER_MAX_LENGTH
                && SEMVER.matcher(semver).matches()
                && Semver.tryParse(semver).map(v -> !v.isZero()).orElse(false);
    }

    // The highest version with its patch number plus one; 1.0.0 when there is none. Stored values that are not
    // versions are skipped. Should that bump not be a registrable version (the patch is at its largest, or the
    // result is over 32 characters), the minor is bumped instead, then the major: each is still higher than every
    // version there is, so still free. Null only if even the major cannot be bumped.
    private static String suggestSemver(List<RubricVersionKey> versions) {
        Optional<Semver> highest = versions.stream()
                .map(v -> Semver.tryParse(v.semver()))
                .flatMap(Optional::stream)
                .max(Comparator.naturalOrder());
        if (highest.isEmpty()) {
            return "1.0.0";
        }
        Semver h = highest.get();
        List<String> candidates = new ArrayList<>(3);
        if (h.patch() < Long.MAX_VALUE) {
            candidates.add(h.major() + "." + h.minor() + "." + (h.patch() + 1));
        }
        if (h.minor() < Long.MAX_VALUE) {
            candidates.add(h.major() + "." + (h.minor() + 1) + ".0");
        }
        if (h.major() < Long.MAX_VALUE) {
            candidates.add((h.major() + 1) + ".0.0");
        }
        return candidates.stream().filter(RubricRegistryService::isRegistrableSemver).findFirst().orElse(null);
    }

    /**
     * @param checksum     the checksum the definition would be stored with
     * @param existing     the version already registered under the definition's id and semver, or null
     * @param rubricExists whether a rubric with the definition's id exists
     */
    public record DefinitionPreview(String checksum, RubricVersion existing, boolean rubricExists) {
    }

    /**
     * Searches rubrics as the search request asks: its filters, its sort and its page. Each rubric comes with only the
     * versions the filters keep.
     *
     * Runs in one read-only transaction, so the page of rubrics and their versions come from the same view of the data.
     *
     * @throws InvalidRubricRequestException when the sort names a field or direction the search does not offer
     */
    @Transactional(readOnly = true)
    public RubricSearchResult search(RubricSearchRequest request) {
        RubricSearch search = request.toSearch();
        Page<Rubric> rubrics = searchPage(search, request.sortOrDefault(), request.pageOrDefault(),
                request.sizeOrDefault());
        return new RubricSearchResult(rubrics, listedVersionsByRubricId(
                rubrics.getContent().stream().map(Rubric::getRubricId).toList(), search), versionStatusCounts());
    }

    /**
     * How many versions are in each status across all rubrics, in one grouped query. Every status is present,
     * 0 when it has none. Always read from the table, so a save, publish, retire or delete shows at once.
     */
    @Transactional(readOnly = true)
    public Map<RubricVersionStatus, Long> versionStatusCounts() {
        Map<RubricVersionStatus, Long> counts = new EnumMap<>(RubricVersionStatus.class);
        for (RubricVersionStatus status : RubricVersionStatus.values()) {
            counts.put(status, 0L);
        }
        for (Object[] row : rubricVersionRepository.countGroupedByStatus()) {
            counts.put((RubricVersionStatus) row[0], ((Number) row[1]).longValue());
        }
        return counts;
    }

    // Ties always end on the id, so rubrics keep one order from page to page.
    private Page<Rubric> searchPage(RubricSearch search, String sort, int page, int size) {
        RubricSearchSort order = RubricSearchSort.parse(sort);
        return switch (order.field()) {
            case "updatedAt" -> searchRubricsByLatestVersionUpdate(search, order.direction(), page, size);
            default -> searchRubrics(search, PageRequest.of(page, size, Sort.by(order.direction(), "rubricId")));
        };
    }

    /** Rubrics matching the search, paged and sorted as asked. */
    public Page<Rubric> searchRubrics(RubricSearch search, Pageable pageable) {
        return rubricRepository.findAll(RubricSpecifications.matching(search), pageable);
    }

    /**
     * Rubrics matching the search, paged, ordered by the newest update among their listed versions, then by id.
     *
     * @param page zero-based page index
     * @param size page size
     */
    public Page<Rubric> searchRubricsByLatestVersionUpdate(RubricSearch search, Sort.Direction direction, int page,
                                                          int size) {
        return rubricRepository.findAll(RubricSpecifications.matching(search)
                        .and(RubricSpecifications.orderedByLatestListedVersionUpdate(search, direction)),
                PageRequest.of(page, size));
    }

    /**
     * The versions the search lists for each of these rubrics, newest semver first. A rubric with none is absent.
     */
    public Map<String, List<RubricVersion>> listedVersionsByRubricId(Collection<String> rubricIds,
                                                                     RubricSearch search) {
        if (rubricIds.isEmpty()) return Map.of();
        // summaries: the search shows no definition, so none is read
        return groupNewestFirst(rubricVersionRepository.findSummaries(
                RubricSpecifications.listedVersionsOf(rubricIds, search)));
    }

    /**
     * One page of the rubric ids that contain the text, case ignored, in order, each with every version it has,
     * newest first. Versions of every status are included. Paged by rubric id, so a rubric's versions are never split
     * across pages. Two queries, neither reading a definition: the page of ids, then the versions of those ids only.
     * A rubric with no versions is not found.
     *
     * @param search the text to find; spaces around it are trimmed
     * @param paging the page asked for, already checked against the rules of {@link PageParams}
     * @throws InvalidRubricRequestException when the text is missing, or after trimming is shorter than
     *                                       {@link #ID_SEARCH_MIN_LENGTH} or longer than {@link #ID_SEARCH_MAX_LENGTH}
     */
    @Transactional(readOnly = true)
    public PagedData<RubricIdVersionsDto> searchRubricIds(String search, PageParams paging) {
        String text = search != null ? search.strip() : "";
        if (text.length() < ID_SEARCH_MIN_LENGTH) {
            throw new InvalidRubricRequestException(
                    "at least " + ID_SEARCH_MIN_LENGTH + " characters required");
        }
        if (text.length() > ID_SEARCH_MAX_LENGTH) {
            throw new InvalidRubricRequestException(
                    "at most " + ID_SEARCH_MAX_LENGTH + " characters only");
        }
        Page<String> ids = rubricRepository.findIdsLike(RubricSpecifications.containsPattern(text),
                PageRequest.of(paging.pageOrDefault(), paging.sizeOrDefault()));
        Map<String, List<RubricIdVersionsDto.Version>> versionsById = new HashMap<>();
        if (ids.hasContent()) {
            for (RubricVersionRef ref : rubricVersionRepository.findRefsByRubricIdIn(ids.getContent())) {
                versionsById.computeIfAbsent(ref.rubricId(), id -> new ArrayList<>())
                        .add(new RubricIdVersionsDto.Version(ref.semver(), ref.description()));
            }
        }
        return PagedData.from(ids, id -> new RubricIdVersionsDto(id, versionsById.getOrDefault(id, List.of()).stream()
                .sorted(Comparator.comparing(RubricIdVersionsDto.Version::semver, Semver.valueComparator()).reversed())
                .toList()));
    }

    /** Every owner a rubric has, in order, for a filter to offer. */
    public List<String> listOwners() {
        return rubricRepository.findDistinctOwners();
    }

    /**
     * Every owner a live version has, once each whatever its case, in alphabetical order with case ignored: the values
     * the rubric list's owner filter matches. A blank owner is left out; versions without an owner are found with
     * {@code noOwner} instead. Of two spellings that differ only in case, the one first in alphabetical order with
     * case kept is shown.
     */
    @Transactional(readOnly = true)
    public List<String> listVersionOwners() {
        TreeSet<String> owners = new TreeSet<>(String.CASE_INSENSITIVE_ORDER);
        rubricVersionRepository.findDistinctLiveVersionOwners().stream()
                .filter(owner -> !owner.isBlank())
                .sorted()
                .forEach(owners::add);
        return List.copyOf(owners);
    }

    /** How many checks each of these versions has. A version with none is absent from the map. */
    public Map<Long, Integer> checkCounts(Collection<Long> rubricVersionIds) {
        if (rubricVersionIds.isEmpty()) return Map.of();
        Map<Long, Integer> counts = new HashMap<>();
        for (Object[] row : rubricCheckRepository.countLiveByRubricVersionIdIn(rubricVersionIds)) {
            counts.put((Long) row[0], ((Number) row[1]).intValue());
        }
        return counts;
    }

    // status filter is optional: when set, only rubrics having at least one version in
    // that status come back. Either way a rubric whose versions are all soft deleted does not
    public Page<Rubric> listRubrics(RubricVersionStatus status, Pageable pageable) {
        return status != null
                ? rubricRepository.findByVersionStatus(status, pageable)
                : rubricRepository.findWithLiveVersion(pageable);
    }

    public Rubric getRubric(String rubricId) {
        return rubricRepository.findWithLiveVersionById(rubricId)
                .orElseThrow(() -> new RubricNotFoundException(rubricId));
    }

    public Optional<String> latestPublishedSemver(String rubricId) {
        return latestPublishedSemver(rubricVersionRepository.findSummariesByRubricIdAndStatus(rubricId,
                RubricVersionStatus.PUBLISHED));
    }

    /** The highest semver among the PUBLISHED versions in this list, for a caller that has them loaded already. */
    public static Optional<String> latestPublishedSemver(Collection<RubricVersion> versions) {
        return versions.stream()
                .filter(v -> v.getStatus() == RubricVersionStatus.PUBLISHED)
                .max(Semver.versionComparator())
                .map(RubricVersion::getSemver);
    }

    // Batch-load versions for a set of rubrics, grouped by rubric id and sorted newest-first per rubric.
    // Used by the rubric list endpoint to avoid an N+1 query. Optional status filter trims the
    // versions to that status only.
    public Map<String, List<RubricVersion>> versionsByRubricId(Collection<String> rubricIds,
                                                               RubricVersionStatus status) {
        if (rubricIds.isEmpty()) return Map.of();
        List<RubricVersion> versions = status != null
                ? rubricVersionRepository.findSummariesByRubricIdInAndStatus(rubricIds, status)
                : rubricVersionRepository.findSummariesByRubricIdIn(rubricIds);
        return groupNewestFirst(versions);
    }

    private static Map<String, List<RubricVersion>> groupNewestFirst(List<RubricVersion> versions) {
        Map<String, List<RubricVersion>> grouped = versions.stream()
                .collect(Collectors.groupingBy(RubricVersion::getRubricId));
        grouped.values().forEach(list -> list.sort(Semver.versionComparator().reversed()));
        return grouped;
    }

    public List<RubricVersion> listVersions(String rubricId, RubricVersionStatus status) {
        if (!rubricRepository.existsWithLiveVersionById(rubricId)) {
            throw new RubricNotFoundException(rubricId);
        }
        return versionSummaries(rubricId, status);
    }

    /**
     * The versions of a rubric the caller has already found, newest semver first, without their definition JSON
     * and without checking again that the rubric exists. Optional status filter.
     */
    public List<RubricVersion> versionSummaries(String rubricId, RubricVersionStatus status) {
        List<RubricVersion> versions = status != null
                ? rubricVersionRepository.findSummariesByRubricIdAndStatus(rubricId, status)
                : rubricVersionRepository.findSummariesByRubricId(rubricId);
        return versions.stream().sorted(Semver.versionComparator().reversed()).toList();
    }

    public RubricVersion getVersion(String rubricId, String semver) {
        final String normalizedSemver = Semver.normalize(semver);
        return rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
    }

    /**
     * The semver and status of every version of a rubric, newest first. Only those two columns are read, not the
     * versions' definitions. A rubric with no versions gives an empty list.
     */
    public List<RubricVersionKey> listVersionKeys(String rubricId) {
        return rubricVersionRepository.findKeysByRubricId(rubricId).stream()
                .sorted(Comparator.comparing(RubricVersionKey::semver, Semver.valueComparator()).reversed())
                .toList();
    }

    public Optional<RubricVersion> findVersion(String rubricId, String semver) {
        return rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, Semver.normalize(semver));
    }

    public List<RubricLifecycleEvent> listLifecycleEvents(String rubricId) {
        if (!rubricRepository.existsWithLiveVersionById(rubricId)) {
            throw new RubricNotFoundException(rubricId);
        }
        return lifecycleEventRepository.findByRubricIdOrderByOccurredAtDesc(rubricId);
    }

    // a precondition is checked after the PUBLISHED/RETIRED refusal, so by here an existing version is a DRAFT
    /**
     * Why a guarded draft replacement touched nothing, read back after the fact: the version was published or
     * retired (409, as the check before the update reports it), deleted or soft deleted, or saved by someone else
     * (412).
     */
    private RuntimeException lostDraftRace(RubricVersionPayloadDto payload, Long versionId) {
        Optional<RubricVersion> current = rubricVersionRepository.findById(versionId);
        if (current.isEmpty() || current.get().isDeleted()) {
            return RubricPreconditionFailedException.missing(payload.getId(), payload.getSemver());
        }
        if (current.get().getStatus() != RubricVersionStatus.DRAFT) {
            return new RubricVersionConflictException(payload.getId(), payload.getSemver(), current.get().getStatus());
        }
        return RubricPreconditionFailedException.changed(payload.getId(), payload.getSemver());
    }

    private void checkPrecondition(RubricSavePrecondition precondition, RubricVersionPayloadDto payload,
                                   Optional<RubricVersion> existing) {
        if (precondition == null || precondition.isNone()) {
            return;
        }
        if (precondition.mustNotExist() && existing.isPresent()) {
            throw RubricPreconditionFailedException.alreadyExists(payload.getId(), payload.getSemver());
        }
        if (precondition.expectedChecksum() != null) {
            if (existing.isEmpty()) {
                throw RubricPreconditionFailedException.missing(payload.getId(), payload.getSemver());
            }
            if (!precondition.expectedChecksum().equalsIgnoreCase(existing.get().getChecksum())) {
                throw RubricPreconditionFailedException.changed(payload.getId(), payload.getSemver());
            }
        }
    }

    private void recordEvent(String rubricId, String semver, RubricLifecycleAction action,
                             String actor, String checksum) {
        lifecycleEventRepository.save(RubricLifecycleEvent.builder()
                .rubricId(rubricId)
                .semver(semver)
                .action(action)
                .actor(actor)
                .checksum(checksum)
                .build());
    }

    private String writeJson(Object value) {
        if (value == null) return null;
        try {
            return objectMapper.writeValueAsString(value);
        } catch (Exception e) {
            logger.error("Failed to write JSON for {}", value.getClass().getSimpleName(), e);
            // rethrow so registerVersion can't persist a version with missing JSON and an
            // empty checksum; the runtime exception also rolls back the transaction
            throw new IllegalStateException(
                    "Failed to serialize " + value.getClass().getSimpleName() + " to JSON", e);
        }
    }

    private String sha256(String input) {
        return input == null ? "" : Sha256.hex(input);
    }
}
