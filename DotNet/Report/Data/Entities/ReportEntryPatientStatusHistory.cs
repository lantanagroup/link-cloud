using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Report.Data.Entities;

public partial class ReportEntryPatientStatusHistory
{
    [Key]
    public Guid Id { get; set; }
    public Guid ReportEntryId { get; set; }
    public DateTime OccurredAt { get; set; }
    public PatientReportingStatus Status { get; set; }
    public bool IsSuccess { get; set; }
    public string? ErrorMessage { get; set; }
    public long? ProcessingTime { get; set; }
}