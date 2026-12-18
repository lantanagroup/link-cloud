package com.lantanagroup.link.validation.entities;

import com.lantanagroup.link.validation.enums.RubricResultStatus;
import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.FetchType;
import jakarta.persistence.ForeignKey;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Index;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.Lob;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.SequenceGenerator;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import lombok.AccessLevel;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.math.BigDecimal;
import java.time.OffsetDateTime;
import java.util.UUID;

@Entity
@Table(
        name = "rubric_result",
        uniqueConstraints = @UniqueConstraint(name = "uq_result_request", columnNames = "request_id"),
        // Retention deletes a report's rows by report id alone (LEGLINK-1215).
        indexes = {
                @Index(name = "ix_rubric_result_report_id", columnList = "report_id"),
                // Score trend per rubric version.
                @Index(name = "ix_rubric_result_rv_requested_at", columnList = "rubric_version_id, requested_at")
        }
)
@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
public class RubricResult {

    @Id
    @GeneratedValue(strategy = GenerationType.SEQUENCE, generator = "rubric_result_seq")
    @SequenceGenerator(name = "rubric_result_seq", sequenceName = "rubric_result_sequence", allocationSize = 50)
    @Column(name = "result_id")
    private Long resultId;

    @Column(name = "request_id", nullable = false)
    private UUID requestId;

    @Column(name = "rubric_id", nullable = false, length = 128)
    private String rubricId;

    @Column(name = "rubric_version_id", nullable = false)
    private Long rubricVersionId;

    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "rubric_id", insertable = false, updatable = false,
            foreignKey = @ForeignKey(name = "fk_result_rubric"))
    @Getter(AccessLevel.NONE)
    @Setter(AccessLevel.NONE)
    private Rubric rubric;

    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "rubric_version_id", insertable = false, updatable = false,
            foreignKey = @ForeignKey(name = "fk_result_rubric_version"))
    @Getter(AccessLevel.NONE)
    @Setter(AccessLevel.NONE)
    private RubricVersion rubricVersion;

    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 32)
    private RubricResultStatus status;

    @Lob
    @Column(name = "score_json")
    private String scoreJson;

    // numeric scoring only, null when there is no score
    @Column(name = "score_value", precision = 5, scale = 2)
    private BigDecimal scoreValue;

    @Column(name = "error_count", nullable = false)
    private int errorCount;

    @Column(name = "warning_count", nullable = false)
    private int warningCount;

    @Column(name = "information_count", nullable = false)
    private int informationCount;

    @Lob
    @Column(name = "supporting_artifacts_json")
    private String supportingArtifactsJson;

    @Column(name = "correlation_id", length = 128)
    private String correlationId;

    @Column(length = 128)
    private String requestor;

    @Column(name = "payload_ref", length = 512)
    private String payloadRef;

    @Column(name = "facility_id", length = 128)
    private String facilityId;

    @Column(name = "patient_id", length = 128)
    private String patientId;

    @Column(name = "report_id", length = 128)
    private String reportId;

    @Column(name = "workflow_tag", length = 128)
    private String workflowTag;

    @Column(length = 64)
    private String stage;

    @Column(name = "requested_at", nullable = false)
    private OffsetDateTime requestedAt;

    @Column(name = "completed_at", nullable = false)
    private OffsetDateTime completedAt;

    @Column(name = "duration_ms", nullable = false)
    private long durationMs;
}
