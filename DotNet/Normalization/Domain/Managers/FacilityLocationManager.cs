using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Normalization.Application.Models.FacilityLocations;
using LantanaGroup.Link.Normalization.Domain.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Normalization.Domain.Managers;

public interface IFacilityLocationManager
{
    Task<List<FacilityLocationTreeModel>> GetForFacility(string facilityId, CancellationToken cancellationToken = default);
    Task<FacilityLocationModel?> Get(string facilityId, string locationId, CancellationToken cancellationToken = default);
    Task<FacilityLocationModel> Create(string facilityId, FacilityLocationPostModel model, CancellationToken cancellationToken = default);
    Task Update(string facilityId, string locationId, string locationName, string locationAlias, string? partOfId, CancellationToken cancellationToken = default);
}

public class FacilityLocationManager : IFacilityLocationManager
{
    private readonly NormalizationDbContext _dbContext;

    public FacilityLocationManager(NormalizationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<List<FacilityLocationTreeModel>> GetForFacility(string facilityId, CancellationToken cancellationToken = default) =>
        _dbContext.FacilityLocations
            .AsNoTracking()
            .Where(location => location.FacilityId == facilityId)
            .OrderBy(location => location.LocationName)
            .ThenBy(location => location.LocationId)
            .Select(location => new FacilityLocationTreeModel
            {
                Id = location.Id,
                LocationId = location.LocationId,
                PartOfId = location.PartOfId,
                LocationName = location.LocationName,
                LocationAlias = location.LocationAlias,
                Mappings = location.FacilityLocationLocalCodeMappings!
                    .OrderBy(mapping => mapping.LocalCodeSystem)
                    .ThenBy(mapping => mapping.LocalCode)
                    .Select(mapping => new FacilityLocationTreeMappingModel
                    {
                        Id = mapping.Id,
                        LocalCodeSystem = mapping.LocalCodeSystem,
                        LocalCode = mapping.LocalCode,
                        HSLOCId = mapping.HSLOCId,
                        HSLOCCode = mapping.HSLOC == null ? null : mapping.HSLOC.HSLOCCode
                    }).ToList()
            }).ToListAsync(cancellationToken);

    public async Task<FacilityLocationModel?> Get(string facilityId, string locationId, CancellationToken cancellationToken = default)
    {
        var facilityLocation = await _dbContext.FacilityLocations.SingleOrDefaultAsync(location =>
            location.FacilityId == facilityId && location.LocationId == locationId,
            cancellationToken);

        return facilityLocation == null ? null : ToModel(facilityLocation);
    }

    public async Task<FacilityLocationModel> Create(
        string facilityId,
        FacilityLocationPostModel model,
        CancellationToken cancellationToken = default)
    {
        if (await _dbContext.FacilityLocations.AnyAsync(location =>
                location.FacilityId == facilityId && location.LocationId == model.LocationId,
                cancellationToken))
        {
            throw new InvalidOperationException("A facility location with the supplied location identifier already exists.");
        }

        var locationId = Guid.NewGuid().ToString();
        try
        {
            return await _dbContext.ExecuteInTransactionAsync(async token =>
            {
                var parentFacilityLocationId = await ResolveParentFacilityLocationId(facilityId, model.PartOfId, token);
                var facilityLocation = new FacilityLocation
                {
                    Id = locationId,
                    FacilityId = facilityId,
                    LocationId = model.LocationId,
                    PartOfId = model.PartOfId,
                    ParentFacilityLocationId = parentFacilityLocationId,
                    LocationName = model.LocationName,
                    LocationAlias = model.LocationAlias,
                    CreateDate = DateTime.UtcNow
                };

                _dbContext.FacilityLocations.Add(facilityLocation);
                await _dbContext.SaveChangesAsync(token);

                await _dbContext.FacilityLocations
                    .Where(location => location.FacilityId == facilityId && location.PartOfId == facilityLocation.LocationId)
                    .ExecuteUpdateAsync(updates => updates
                        .SetProperty(location => location.ParentFacilityLocationId, facilityLocation.Id), token);

                return ToModel(facilityLocation);
            }, cancellationToken, verifySucceeded: token => _dbContext.FacilityLocations
                .AsNoTracking().AnyAsync(location => location.Id == locationId, token));
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new InvalidOperationException(
                "A facility location with the supplied location identifier already exists.",
                exception);
        }
    }

    private async Task<string?> ResolveParentFacilityLocationId(
        string facilityId,
        string? partOfId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(partOfId))
        {
            return null;
        }

        return await _dbContext.FacilityLocations
            .Where(location => location.FacilityId == facilityId && location.LocationId == partOfId)
            .Select(location => location.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static FacilityLocationModel ToModel(FacilityLocation facilityLocation) => new()
    {
        Id = facilityLocation.Id,
        FacilityId = facilityLocation.FacilityId,
        LocationId = facilityLocation.LocationId,
        PartOfId = facilityLocation.PartOfId,
        LocationName = facilityLocation.LocationName,
        LocationAlias = facilityLocation.LocationAlias,
        CreateDate = facilityLocation.CreateDate,
        ModifyDate = facilityLocation.ModifyDate
    };

    public async Task Update(string facilityId, string locationId, string locationName, string locationAlias, string? partOfId, CancellationToken cancellationToken = default)
    {
        var parentFacilityLocationId = await ResolveParentFacilityLocationId(facilityId, partOfId, cancellationToken);
        await _dbContext.FacilityLocations
            .Where(location => location.FacilityId == facilityId && location.LocationId == locationId)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(location => location.LocationName, locationName)
                .SetProperty(location => location.LocationAlias, locationAlias)
                .SetProperty(location => location.PartOfId, partOfId)
                .SetProperty(location => location.ParentFacilityLocationId, parentFacilityLocationId)
                .SetProperty(location => location.ModifyDate, DateTime.UtcNow), cancellationToken);
    }
}