using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;

/// <summary>
/// A resource type a data acquisition log wrote to the resource cache, recorded as each page is cached.
/// </summary>
/// <remarks>
/// The log's resource ids are saved only once the whole acquisition succeeds, so they cannot name the cache
/// keys an acquisition left behind when a later page failed. These rows can, and they go with the log.
/// </remarks>
[Table("DataAcquisitionLogCachedResourceTypes")]
public class DataAcquisitionLogCachedResourceType
{
    /// <summary>
    /// The row's identity.
    /// </summary>
    [Key]
    public long Id { get; set; }

    /// <summary>
    /// The id of the log whose acquisition cached resources of this type.
    /// </summary>
    public long DataAcquisitionLogId { get; set; }

    /// <summary>
    /// The log whose acquisition cached resources of this type.
    /// </summary>
    [ForeignKey(nameof(DataAcquisitionLogId))]
    public virtual DataAcquisitionLog DataAcquisitionLog { get; set; } = null!;

    /// <summary>
    /// The FHIR resource type, the suffix of the <c>{correlationId}:{ResourceType}</c> cache key.
    /// </summary>
    [Required]
    [MaxLength(128)]
    public string ResourceType { get; set; } = string.Empty;
}
