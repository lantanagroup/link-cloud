package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.RubricPreconditionFailedException;
import com.lantanagroup.link.validation.exceptions.RubricVersionConflictException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.models.Semver;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import com.lantanagroup.link.validation.records.RubricSavePrecondition;
import com.lantanagroup.link.validation.utils.StoredDefinitions;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.utils.DateTimeUtils;
import com.lantanagroup.link.validation.utils.Sha256;
import com.lantanagroup.link.shared.utils.LogUtils;
import lombok.RequiredArgsConstructor;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.sql.SQLException;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.List;
import java.util.Optional;
import java.util.Set;

/**
 * Saves rubric versions: registers a new one or replaces a draft, and says what a save would do without doing it.
 * {@link RubricLifecycleService} takes a version from there, and {@link RubricQueryService} reads what is saved.
 */
@Service
@RequiredArgsConstructor
public class RubricRegistryService {

    private static final Logger logger = LoggerFactory.getLogger(RubricRegistryService.class);

    // SQL Server's errors for a duplicate key: in a unique index, and in a unique or primary key constraint
    private static final Set<Integer> DUPLICATE_KEY_ERRORS = Set.of(2601, 2627);

    private final RubricRepository rubricRepository;
    private final RubricVersionRepository rubricVersionRepository;
    private final RubricCheckRepository rubricCheckRepository;
    private final RubricLifecycleEventRepository lifecycleEventRepository;
    private final RubricDefinitionValidator definitionValidator;
    private final ObjectMapper objectMapper;
    private final RubricCacheService rubricCacheService;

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

        Rubric rubric = saveRubric(payload, existing.isEmpty());
        RubricVersion version = existing.isPresent()
                ? replaceDraft(existing.get(), payload, actor, precondition, definitionJson, checksum)
                : createDraft(rubric.getRubricId(), payload, actor, definitionJson, checksum);

        List<RubricCheck> checks = new ArrayList<>();
        for (CheckDto c : payload.getChecks()) {
            checks.add(c.toCheck(version.getRubricVersionId(), writeJson(c.getParameters())));
        }
        rubricCheckRepository.saveAll(checks);
        // a draft re-register replaces the definition and checks in place, so drop any
        // cached snapshot of this version
        rubricCacheService.evictVersion(payload.getId(), payload.getSemver());
        lifecycleEventRepository.save(RubricLifecycleEvent.of(rubric.getRubricId(), payload.getSemver(),
                RubricLifecycleAction.REGISTERED, actor, checksum));
        logger.info("{} rubric {} v{} with {} checks (status=DRAFT)",
                existing.isPresent() ? "Re-registered (draft replaced)" : "Registered",
                LogUtils.sanitize(rubric.getRubricId()), LogUtils.sanitize(payload.getSemver()), checks.size());
        return new RegisteredVersion(version, rubric, existing.isEmpty());
    }

    /**
     * The rubric row is identity only (id, title, owner). Declarative metadata (dimensions,
     * applicableContext, scoringPolicy) is version-scoped and lives on the
     * rubric_version row. Refresh title/owner on each register so they track the newest
     * register instead of freezing at the first version.
     */
    private Rubric saveRubric(RubricVersionPayloadDto payload, boolean newVersion) {
        String title = rubricTitle(payload.getId(), payload.getDescription());
        Rubric rubric = rubricRepository.findById(payload.getId()).orElse(null);
        if (rubric == null) {
            return rubricRepository.save(Rubric.builder()
                    .rubricId(payload.getId())
                    .title(title)
                    .owner(payload.getOwner())
                    .build());
        }
        if (newVersion && !rubricRepository.existsWithLiveVersionById(rubric.getRubricId())) {
            // every version it had was soft deleted, so it was hidden: it comes back as a new rubric would be
            // created, dated by this save (the update moves updatedAt too)
            rubric.setCreatedAt(DateTimeUtils.now());
        }
        rubric.setTitle(title);
        rubric.setOwner(payload.getOwner());
        rubricRepository.save(rubric);
        return rubric;
    }

    private RubricVersion replaceDraft(RubricVersion version, RubricVersionPayloadDto payload, String actor,
                                       RubricSavePrecondition precondition, String definitionJson, String checksum) {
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
        return version;
    }

    private RubricVersion createDraft(String rubricId, RubricVersionPayloadDto payload, String actor,
                                      String definitionJson, String checksum) {
        RubricVersion version = RubricVersion.builder()
                .rubricId(rubricId)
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
            // flush so a concurrent registration that won the race surfaces here rather than at commit, and
            // reports the same 409 as the pre-check
            return rubricVersionRepository.saveAndFlush(version);
        } catch (DataIntegrityViolationException e) {
            if (isDuplicateKey(e)) {
                throw new RubricVersionConflictException(payload.getId(), payload.getSemver(), e);
            }
            throw e;
        }
    }

    /**
     * Whether another registration saved the same row first: the version (uq_rv_rubric_semver_live), or the rubric
     * itself when both were its first. Any other violation is a fault here, not a conflict the caller can resolve.
     */
    private static boolean isDuplicateKey(DataIntegrityViolationException e) {
        return e.getMostSpecificCause() instanceof SQLException cause
                && DUPLICATE_KEY_ERRORS.contains(cause.getErrorCode());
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
    static String rubricTitle(String rubricId, String versionTitle) {
        return versionTitle != null ? versionTitle : rubricId;
    }

    /**
     * What registering this definition would do, without doing it: runs the same rules, and reports the
     * checksum it would be stored with and the version already registered under its id and semver, if any.
     * The payload's semver is put in canonical form, as registering does.
     *
     * @throws InvalidRubricDefinitionException when registering would be refused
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
     * @param checksum     the checksum the definition would be stored with
     * @param existing     the version already registered under the definition's id and semver, or null
     * @param rubricExists whether a rubric with the definition's id exists
     */
    public record DefinitionPreview(String checksum, RubricVersion existing, boolean rubricExists) {
    }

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

    // a precondition is checked after the PUBLISHED/RETIRED refusal, so by here an existing version is a DRAFT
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
