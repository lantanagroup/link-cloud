using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using LantanaGroup.Link.Shared.Application.Enums;

namespace LantanaGroup.Link.Shared.Application.Models.Tenant
{
    [DataContract]
    public class FacilityModel
    {
        [DataMember]
        [JsonPropertyName("id")]
        public Guid? Id { get; set; }

        [JsonPropertyName("facilityId")]
        public string? FacilityId { get; set; }

        [DataMember]
        [JsonPropertyName("facilityName")]
        public string? FacilityName { get; set; }

        /// <summary>
        /// The facility's 5-digit NHSN organization id. Null when not set, in which case the
        /// facility id stands in for it.
        /// </summary>
        [JsonPropertyName("nhsnOrgId")]
        public string? NhsnOrgId { get; set; }

        [JsonPropertyName("timeZone")]
        public string TimeZone { get; set; } = string.Empty;

        [JsonPropertyName("isDeleted")]
        public bool? IsDeleted { get; set; }

        /// <summary>
        /// Test (automation) facility. Omitted on update keeps the current value.
        /// Omitted on create means false.
        /// </summary>
        [DataMember]
        [JsonPropertyName("isTest")]
        public bool? IsTest { get; set; }

        [JsonPropertyName("vendor")]
        public VendorModel? Vendor { get; set; }

        [JsonPropertyName("vendorVersionId")]
        public Guid? VendorVersionId { get; set; }

        [JsonPropertyName("scheduledReports")]
        public TenantScheduledReportConfig ScheduledReports { get; set; } = new TenantScheduledReportConfig();

    }
}
