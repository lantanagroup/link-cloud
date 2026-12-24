package com.lantanagroup.link.validation.entities;

import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.utils.DateTimeUtils;
import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.FetchType;
import jakarta.persistence.ForeignKey;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.Lob;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.PrePersist;
import jakarta.persistence.SequenceGenerator;
import jakarta.persistence.Table;
import lombok.AccessLevel;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;
import org.hibernate.annotations.ColumnDefault;

import java.time.OffsetDateTime;
import java.util.UUID;

// (rubric_id, semver) is unique among live versions only, so a soft deleted version's semver can be saved again. The
// migration uses a filtered unique index (uq_rv_rubric_semver_live) rather than @UniqueConstraint, which JPA cannot
// express with a filter.
@Entity
@Table(name = "rubric_version")
@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
public class RubricVersion {

    @Id
    @GeneratedValue(strategy = GenerationType.SEQUENCE, generator = "rubric_version_seq")
    @SequenceGenerator(name = "rubric_version_seq", sequenceName = "rubric_version_sequence", allocationSize = 50)
    @Column(name = "rubric_version_id")
    private Long rubricVersionId;

    @Column(name = "rubric_id", length = 128, nullable = false)
    private String rubricId;

    // Read-only association used to create the FK (rubric_version.rubric_id -> rubric).
// The scalar rubricId remains the writable mapping; do not use this field in code.
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "rubric_id", insertable = false, updatable = false,
            foreignKey = @ForeignKey(name = "fk_rubric_version_rubric"))
    @Getter(AccessLevel.NONE)
    @Setter(AccessLevel.NONE)
    private Rubric rubric;

    @Column(nullable = false, length = 32)
    private String semver;

    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 16)
    private RubricVersionStatus status;

    @Column(name = "published_at")
    private OffsetDateTime publishedAt;

    @Column(name = "published_by", length = 128)
    private String publishedBy;

    @Column(name = "retired_at")
    private OffsetDateTime retiredAt;

    @Column(name = "retired_by", length = 128)
    private String retiredBy;

    // Set when a DRAFT is soft deleted. A soft deleted version keeps its row and its checks (soft deleted with it), but
    // is hidden from every read and from the pipeline, and its semver can be saved again as a new version.
    // The default fills existing rows when Hibernate adds the column to a database the migration has not reached.
    @ColumnDefault("0")
    @Column(name = "is_deleted", nullable = false)
    private boolean deleted;

    @Column(name = "deleted_at")
    private OffsetDateTime deletedAt;

    @Column(name = "deleted_by", length = 128)
    private String deletedBy;

    // Set when a $dry-run completes for this version. When
// link.rubric.dry-run.required-for-publish is enabled, publish checks these fields.
// Null means no dry run has completed yet.
    @Column(name = "dry_run_completed_at")
    private OffsetDateTime dryRunCompletedAt;

    @Enumerated(EnumType.STRING)
    @Column(name = "dry_run_status", length = 32)
    private RubricResultStatus dryRunStatus;

    // The version's own title and owner, copied from its definition on each save. Null when the definition has
    // none, and for versions saved before these columns existed without a stored definition.
    @Column(length = 256)
    private String title;

    @Column(length = 128)
    private String owner;

    @Column(length = 64, nullable = false)
    private String checksum;

    // null for rows created before this column existed
    @Lob
    @Column(name = "definition_json")
    private String definitionJson;

    // Per-version declarative metadata (declared PIQI dimensions, applicable context, scoring policy).
    // These live on the version — not the rubric — because they are declared per version and can change
    // between versions.
    @Lob
    @Column(name = "dimensions_json")
    private String dimensionsJson;

    @Lob
    @Column(name = "applicable_context_json")
    private String applicableContextJson;

    @Lob
    @Column(name = "scoring_policy_json")
    private String scoringPolicyJson;

    @Column(name = "created_at", nullable = false)
    private OffsetDateTime createdAt;

    // Set once, by whoever first registered the version. A later draft save does not change it.
    @Column(name = "created_by", length = 128)
    private String createdBy;

    // When and by whom the definition last changed: a save that leaves the checksum the same does not move them.
    // Publish, retire and dry runs are recorded in their own columns and do not move them either.
    @Column(name = "updated_at", nullable = false)
    private OffsetDateTime updatedAt;

    @Column(name = "updated_by", length = 128)
    private String updatedBy;

    /**
     * A version without its definition JSON, for the list, search and detail reads, which never show it: each
     * definition can be hundreds of KB. Built by the summary queries in {@code RubricVersionRepository}; the object
     * is not managed, so it is for reading only, and {@link #getDefinitionJson()} is null on it.
     */
    public RubricVersion(Long rubricVersionId, String rubricId, String semver, RubricVersionStatus status,
                         OffsetDateTime publishedAt, String publishedBy, OffsetDateTime retiredAt, String retiredBy,
                         OffsetDateTime dryRunCompletedAt, RubricResultStatus dryRunStatus, String title, String owner,
                         String checksum, String dimensionsJson, String applicableContextJson,
                         String scoringPolicyJson, OffsetDateTime createdAt, String createdBy,
                         OffsetDateTime updatedAt, String updatedBy) {
        this.rubricVersionId = rubricVersionId;
        this.rubricId = rubricId;
        this.semver = semver;
        this.status = status;
        this.publishedAt = publishedAt;
        this.publishedBy = publishedBy;
        this.retiredAt = retiredAt;
        this.retiredBy = retiredBy;
        this.dryRunCompletedAt = dryRunCompletedAt;
        this.dryRunStatus = dryRunStatus;
        this.title = title;
        this.owner = owner;
        this.checksum = checksum;
        this.dimensionsJson = dimensionsJson;
        this.applicableContextJson = applicableContextJson;
        this.scoringPolicyJson = scoringPolicyJson;
        this.createdAt = createdAt;
        this.createdBy = createdBy;
        this.updatedAt = updatedAt;
        this.updatedBy = updatedBy;
    }

    /**
     * The status a RETIRED version was retired from: PUBLISHED when it had been published, DRAFT when it was retired
     * before ever being published. Null for a version that is not retired. Not stored: publishedAt is enough.
     */
    public RubricVersionStatus retiredFrom() {
        if (status != RubricVersionStatus.RETIRED) {
            return null;
        }
        return publishedAt != null ? RubricVersionStatus.PUBLISHED : RubricVersionStatus.DRAFT;
    }

    @PrePersist
    void onCreate() {
        createdAt = DateTimeUtils.now();
        updatedAt = createdAt;
        if (updatedBy == null) {
            updatedBy = createdBy;
        }
    }
}
