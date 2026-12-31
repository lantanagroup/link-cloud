package com.lantanagroup.link.validation.records;

import com.lantanagroup.link.shared.kafka.Topics;
import lombok.Getter;
import lombok.Setter;

import java.util.List;
import java.util.UUID;

/**
 * ADR-0003 shadow-run: published alongside {@code ValidationComplete} so {@code ShadowValidationConsumer} can run the
 * other engine and compare.
 */
@Getter
@Setter
public class ShadowCompareEvent {
    public static final String TOPIC = Topics.SHADOW_COMPARE_EVENT;

    private String correlationId;
    private String facilityId;
    private String patientId;
    private String reportId;
    private String payloadUri;

    /** Which engine the primary consumer already ran (and whose output is in {@link #authoritativeResult}). */
    private boolean ranNewEngine;

    /**
     * Set only when {@link #ranNewEngine} is true: the rubric engine's request ID, allowing the
     * legacy run to use the same ID. Null when the legacy engine was primary because that direction
     * has no rubric request to share.
     */
    private UUID requestId;

    /**
     * The primary engine's findings, sent on the event only when no blob storage is configured, or when the event
     * was published before {@link #authoritativeResultBlobName} existed. Otherwise null.
     */
    private List<ShadowFindingDto> authoritativeResult;

    /**
     * The internal-container blob holding the primary engine's findings (see {@code ShadowFindingsStore}). They are
     * stored there because one patient's findings can exceed the Kafka message size limit. Null when the findings
     * are in {@link #authoritativeResult} instead.
     */
    private String authoritativeResultBlobName;
    /**
     * Whether the primary engine passed the patient (the {@code ValidationComplete.valid} it produced), so the shadow
     * comparison can set it against the other engine's verdict. Null on events published before it was added.
     */
    private Boolean authoritativeValid;
}
