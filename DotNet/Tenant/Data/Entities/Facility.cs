using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Tenant.Data.Entities;

namespace LantanaGroup.Link.Tenant.Entities;

[Table("Facilities", Schema = "dbo")]
public class Facility
{
    [Key]
    public Guid Id { get; set; }

    [Required]
    public string FacilityId { get; set; } = "";

    public string? FacilityName { get; set; }

    /// <summary>
    /// The facility's 5-digit NHSN organization id, used wherever NHSN expects the org id.
    /// Null when not set, in which case the facility id stands in for it.
    /// </summary>
    public string? NhsnOrgId { get; set; }

    [Required]
    public string TimeZone { get; set; } = "";

    public bool IsDeleted { get; set; }

    /// <summary>
    /// Test (automation) facility. The column is non-null and existing rows default to false.
    /// An omitted isTest on the API is defined on
    /// <see cref="LantanaGroup.Link.Shared.Application.Models.Tenant.FacilityModel"/>:
    /// an update keeps the stored value, and a create stores false.
    /// </summary>
    public bool IsTest { get; set; }

    public DateTime CreateDate { get; set; }

    public DateTime? ModifyDate { get; set; }

    public Guid? VendorVersionId {get;set;}
    public VendorVersion? VendorVersion { get; set; }

    [Required]
    public ScheduledReportModel ScheduledReports { get; set; } = null!;

    public Facility ShallowCopy()
    {
        return (Facility)this.MemberwiseClone();
    }
}