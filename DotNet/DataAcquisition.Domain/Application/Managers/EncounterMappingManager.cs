using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;

public interface IEncounterMappingManager
{
    Task<EncounterMappingModel> CreateAsync(CreateEncounterMappingModel model, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a mapping from an acquired Encounter, without the facility and patient checks that
    /// <see cref="CreateAsync"/> runs for manual creates. Acquisition cannot produce either inconsistency.
    /// </summary>
    Task<EncounterMappingModel> CreateFromAcquisitionAsync(CreateEncounterMappingModel model,
                                                           CancellationToken cancellationToken = default);

    Task<EncounterMappingModel> UpdateByIdAsync(int id, UpdateEncounterMappingModel model, CancellationToken cancellationToken = default);
    Task<EncounterMappingModel> UpdateByFacilityIdAndEncounterIdAsync(string facilityId, string encounterId, UpdateEncounterMappingModel model, CancellationToken cancellationToken = default);
    Task<int> RecomputeMappedToOrgForLocationMappingAsync(int organizationLocationMappingId, CancellationToken cancellationToken = default);
    Task DeleteByIdAsync(int id);
    Task DeleteByFacilityIdAsync(string facilityId, CancellationToken cancellationToken = default);
    Task DeleteByPatientIdAsync(string patientId);
    Task DeleteByEncounterIdAndFacilityIdAsync(string encounterId, string facilityId);
}

public class EncounterMappingManager : IEncounterMappingManager
{
    private readonly IDatabase _database;
    private readonly DataAcquisitionDbContext _dbContext;

    public EncounterMappingManager(IDatabase database, DataAcquisitionDbContext dbContext)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<EncounterMappingModel> CreateAsync(CreateEncounterMappingModel model, CancellationToken cancellationToken = default)
    {
        ValidateRequiredFields(model);

        // EncounterMapping rows are normally written by the acquisition pipeline, where the
        // (FacilityId, PatientId) pair is always internally consistent. A manual create can supply
        // arbitrary values, so guard the two integrity cases the pipeline itself can never produce:
        //   1. a FacilityId that isn't a configured facility, and
        //   2. a PatientId that was never acquired for that facility (e.g. it belongs to a sibling
        //      facility sharing the same FHIR endpoint).
        // Both surface as NotFoundException -> 404, matching the DataAcquisition convention for a
        // well-formed request that references a resource which doesn't exist.
        var facilityIsKnown = await _database.FhirQueryConfigurationRepository
            .AnyAsync(c => c.FacilityId == model.FacilityId, cancellationToken);
        if (!facilityIsKnown)
        {
            throw new NotFoundException($"FacilityId {model.FacilityId} is invalid.");
        }

        var patientBelongsToFacility = await _database.DataAcquisitionLogRepository
            .AnyAsync(l => l.FacilityId == model.FacilityId && l.PatientId == model.PatientId, cancellationToken);
        if (!patientBelongsToFacility)
        {
            throw new NotFoundException(
                $"PatientId {model.PatientId} is not associated with FacilityId {model.FacilityId}.");
        }

        return await InsertAsync(model, cancellationToken);
    }

    public async Task<EncounterMappingModel> CreateFromAcquisitionAsync(CreateEncounterMappingModel model,
                                                                        CancellationToken cancellationToken = default)
    {
        ValidateRequiredFields(model);

        return await InsertAsync(model, cancellationToken);
    }

    public async Task<EncounterMappingModel> UpdateByIdAsync(int id, UpdateEncounterMappingModel model, CancellationToken cancellationToken = default)
    {
        var entity = await _database.EncounterMappingRepository.GetAsync(id, cancellationToken);
        if (entity == null)
            throw new KeyNotFoundException($"EncounterMapping with Id {id} not found.");

        if (model.MappedToOrg.HasValue)
            entity.MappedToOrg = model.MappedToOrg.Value;

        if (model.OrganizationLocationMappingIds != null)
        {
            // Simple sync: remove existing and add new
            var existingLocations = await _database.EncounterLocationRepository.FindAsync(l => l.EncounterMappingId == id, cancellationToken);
            foreach (var loc in existingLocations)
            {
                _database.EncounterLocationRepository.Remove(loc);
            }
            await _database.SaveChangesAsync(cancellationToken); // Save removal before adding new to avoid identity issues or constraint conflicts if re-adding same IDs

            foreach (var locId in model.OrganizationLocationMappingIds)
            {
                entity.EncounterLocations.Add(new EncounterLocation
                {
                    OrganizationLocationMappingId = locId,
                    CreateDate = DateTime.UtcNow,
                    ModifiedDate = DateTime.UtcNow
                });
            }
        }

        entity.ModifiedDate = DateTime.UtcNow;
        _database.EncounterMappingRepository.Update(entity);
        await _database.SaveChangesAsync(cancellationToken);

        return ProjectToModel(entity);
    }

    public async Task<EncounterMappingModel> UpdateByFacilityIdAndEncounterIdAsync(string facilityId, string encounterId, UpdateEncounterMappingModel model, CancellationToken cancellationToken = default)
    {
        var entity = await _database.EncounterMappingRepository
            .FirstOrDefaultAsync(m => m.FacilityId == facilityId && m.EncounterId == encounterId, cancellationToken);

        if (entity == null)
            throw new KeyNotFoundException($"No mapping found for FacilityId {facilityId} and EncounterId {encounterId}");

        return await UpdateByIdAsync(entity.EncounterMappingId, model, cancellationToken);
    }

    public async Task<int> RecomputeMappedToOrgForLocationMappingAsync(
        int organizationLocationMappingId,
        CancellationToken cancellationToken = default)
    {
        // Recompute (not overwrite): an encounter is mapped to the org if ANY of its referenced
        // locations is an org location. Overwriting MappedToOrg with a single location's value would
        // let a trailing non-org location clear the flag for a multi-location encounter.
        //
        // Only rows whose stored flag is wrong are written. Rewriting unchanged rows under a widely
        // shared location made concurrent acquisition workers block on each other.
        var stale = await _dbContext.EncounterMappings
            .Where(mapping => mapping.EncounterLocations.Any(location =>
                location.OrganizationLocationMappingId == organizationLocationMappingId))
            .Select(mapping => new
            {
                mapping.EncounterMappingId,
                mapping.MappedToOrg,
                AnyOrg = mapping.EncounterLocations.Any(location => location.OrganizationLocationMapping.IsOrgLocation)
            })
            .Where(mapping => mapping.MappedToOrg != mapping.AnyOrg)
            .ToListAsync(cancellationToken);

        if (stale.Count == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var total = 0;

        foreach (var group in stale.GroupBy(x => x.AnyOrg))
        {
            var ids = group
                .Select(x => x.EncounterMappingId)
                .ToList();

            // The flag is checked again so a row another worker has already corrected is not rewritten.
            total += await _dbContext.EncounterMappings
                .Where(mapping => ids.Contains(mapping.EncounterMappingId) && mapping.MappedToOrg != group.Key)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(mapping => mapping.MappedToOrg, group.Key)
                    .SetProperty(mapping => mapping.ModifiedDate, now),
                    cancellationToken);
        }

        return total;
    }

    public async Task DeleteByIdAsync(int id)
    {
        var entity = await _database.EncounterMappingRepository.GetAsync(id);
        if (entity != null)
        {
            // Related EncounterLocations should be handled by cascade delete if configured in EF,
            // but let's be explicit if needed or rely on repository.
            // Based on EncounterLocation entity, it has a FK to EncounterMapping.
            _database.EncounterMappingRepository.Remove(entity);
            await _database.SaveChangesAsync();
        }
    }

    public async Task DeleteByFacilityIdAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        // EncounterLocation references both the encounter row and the location mapping.
        // The location-mapping foreign key does not cascade, so the child rows have to
        // go first or a later location-mapping delete fails.
        await _dbContext.EncounterLocations
            .Where(location => location.EncounterMapping.FacilityId == facilityId)
            .ExecuteDeleteAsync(cancellationToken);
        await _dbContext.EncounterMappings
            .Where(mapping => mapping.FacilityId == facilityId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task DeleteByPatientIdAsync(string patientId)
    {
        var entities = await _database.EncounterMappingRepository.FindAsync(m => m.PatientId == patientId);
        foreach (var entity in entities)
        {
            _database.EncounterMappingRepository.Remove(entity);
        }
        await _database.SaveChangesAsync();
    }

    public async Task DeleteByEncounterIdAndFacilityIdAsync(string encounterId, string facilityId)
    {
        await _dbContext.EncounterLocations
            .Where(el => el.EncounterMapping.EncounterId == encounterId && el.EncounterMapping.FacilityId == facilityId)
            .ExecuteDeleteAsync();
        await _dbContext.EncounterMappings
            .Where(em => em.EncounterId == encounterId && em.FacilityId == facilityId)
            .ExecuteDeleteAsync();

        await _dbContext.SaveChangesAsync();
    }

    private static void ValidateRequiredFields(CreateEncounterMappingModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        ArgumentException.ThrowIfNullOrEmpty(model.FacilityId, nameof(model.FacilityId));
        ArgumentException.ThrowIfNullOrEmpty(model.EncounterId, nameof(model.EncounterId));
        ArgumentException.ThrowIfNullOrEmpty(model.PatientId, nameof(model.PatientId));
    }

    private async Task<EncounterMappingModel> InsertAsync(CreateEncounterMappingModel model,
                                                          CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var entity = new EncounterMapping
        {
            FacilityId = model.FacilityId,
            PatientId = model.PatientId,
            EncounterId = model.EncounterId,
            MappedToOrg = model.MappedToOrg,
            CreateDate = now,
            ModifiedDate = now
        };

        var existingMapping = await _database.EncounterMappingRepository.FirstOrDefaultAsync(m =>
            m.FacilityId == model.FacilityId &&
            m.EncounterId == model.EncounterId,
            cancellationToken);
        
        if (existingMapping != null) {
            throw new EntityAlreadyExistsException($"An EncounterMapping already exists for FacilityId {model.FacilityId} and EncounterId {model.EncounterId}");
        }
        
        if (model.OrganizationLocationMappingIds != null)
        {
            foreach (var locId in model.OrganizationLocationMappingIds)
            {
                entity.EncounterLocations.Add(new EncounterLocation
                {
                    OrganizationLocationMappingId = locId,
                    CreateDate = now,
                    ModifiedDate = now
                });
            }
        }

        try
        {
            await _database.EncounterMappingRepository.AddAsync(entity, cancellationToken);
            await _database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The pre-check above is non-atomic: a concurrent request can insert the same
            // (FacilityId, EncounterId) between the check and SaveChanges, tripping the
            // unique constraint (UQ_EncounterMapping_FacilityId_EncounterId). Re-check so we
            // still surface a 409 in that race; if it isn't a duplicate, rethrow the original.
            var concurrent = await _database.EncounterMappingRepository.FirstOrDefaultAsync(m =>
                m.FacilityId == model.FacilityId &&
                m.EncounterId == model.EncounterId,
                cancellationToken);

            if (concurrent != null)
            {
                throw new EntityAlreadyExistsException($"An EncounterMapping already exists for FacilityId {model.FacilityId} and EncounterId {model.EncounterId}");
            }

            // Not a duplicate. Check to see if it's a foreign key failure where the location id is invalid, if
            // so, return the invalid ids
            if (model.OrganizationLocationMappingIds is { Count: > 0 })
            {
                var requestedIds = model.OrganizationLocationMappingIds.Distinct().ToList();
                var existingIds = (await _database.LocationMappingRepository
                        .FindAsync(m => requestedIds.Contains(m.LocationMappingId), cancellationToken))
                    .Select(m => m.LocationMappingId)
                    .ToHashSet();

                var missingIds = requestedIds.Where(id => !existingIds.Contains(id)).ToList();
                if (missingIds.Count > 0)
                {
                    throw new BadRequestException($"Invalid OrganizationLocationMappingId(s): {string.Join(", ", missingIds)}");
                }
            }

            throw;
        }

        return ProjectToModel(entity);
    }

    private static EncounterMappingModel ProjectToModel(EncounterMapping entity)
    {
        return new EncounterMappingModel
        {
            EncounterMappingId = entity.EncounterMappingId,
            FacilityId = entity.FacilityId,
            PatientId = entity.PatientId,
            EncounterId = entity.EncounterId,
            MappedToOrg = entity.MappedToOrg,
            CreateDate = DateTime.SpecifyKind(entity.CreateDate, DateTimeKind.Utc),
            ModifiedDate = DateTime.SpecifyKind(entity.ModifiedDate, DateTimeKind.Utc),
            EncounterLocations = entity.EncounterLocations?.Select(l => new EncounterLocationModel
            {
                EncounterLocationId = l.EncounterLocationId,
                EncounterMappingId = l.EncounterMappingId,
                OrganizationLocationMappingId = l.OrganizationLocationMappingId,
                CreateDate = DateTime.SpecifyKind(l.CreateDate, DateTimeKind.Utc),
                ModifiedDate = DateTime.SpecifyKind(l.ModifiedDate, DateTimeKind.Utc)
            }).ToList() ?? new List<EncounterLocationModel>()
        };
    }
}
