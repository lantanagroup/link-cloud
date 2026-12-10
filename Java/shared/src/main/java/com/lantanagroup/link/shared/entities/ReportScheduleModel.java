package com.lantanagroup.link.shared.entities;

import lombok.Getter;
import lombok.Setter;

import java.util.ArrayList;
import java.util.Date;
import java.util.List;

@Getter
@Setter
public class ReportScheduleModel {
    private String id;
    private Date createDate;
    private Date modifyDate;
    private String facilityId;
    private Date reportStartDate;
    private Date reportEndDate;
    private Date submitReportDateTime;
    private boolean enableSubmission = true;
    private boolean endOfReportPeriodJobHasRun = false;
    private List<String> reportTypes = new ArrayList<>();
    private AdHocType adHocType;
    private Frequency frequency;
    private String payloadRootUri;
    private String status;

    /**
     * Where the report stands in data retention: {@code None}, {@code PendingDeletion} or {@code Scrubbed}.
     * Null when Report predates the field. Kept as text so that a status this build does not know cannot
     * fail the evaluation path, which also reads this model.
     */
    private String retentionStatus;

}
