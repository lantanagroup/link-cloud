using Census.Domain.Entities;
using LantanaGroup.Link.Census.Application.Interfaces;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Models.Exceptions;
using LantanaGroup.Link.Census.Domain.Queries;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using Quartz;

namespace LantanaGroup.Link.Census.Domain.Managers;

public interface ICensusConfigManager
{
    Task<IEnumerable<CensusConfigEntity>> GetAllFacilities(CancellationToken cancellationToken = default);
    Task DeleteCensusConfigByFacilityId(string facilityId, CancellationToken cancellationToken = default);
    Task<CensusConfigEntity?> GetCensusConfigByFacilityId(string facilityId);
    Task<CensusConfigEntity> AddOrUpdateCensusConfig(CensusConfigModel entity, CancellationToken cancellationToken = default);
    Task DisableFacility(string facilityId, CancellationToken cancellationToken = default);
    Task EnableFacility(string facilityId, CancellationToken cancellationToken = default);
}

public class CensusConfigManager : ICensusConfigManager
{
    private readonly ILogger<CensusConfigManager> _logger;
    private readonly IBaseEntityRepository<CensusConfigEntity> _censusConfigRepository;
    private readonly ITenantApiService _tenantApiService;
    private readonly ISchedulerFactory _schedulerFactory;
    private readonly ICensusSchedulingRepository _censusSchedulingRepo;
    private readonly IPatientEventQueries _patienteventQueries;

    public CensusConfigManager(ILogger<CensusConfigManager> logger,
        IBaseEntityRepository<CensusConfigEntity> censusConfigRepository, ITenantApiService tenantApiService,
        ISchedulerFactory schedulerFactory, ICensusSchedulingRepository censusSchedulingRepo, IPatientEventQueries patienteventQueries)
    {
        _logger = logger;
        _censusConfigRepository = censusConfigRepository;
        _tenantApiService = tenantApiService;
        _schedulerFactory = schedulerFactory;
        _censusSchedulingRepo = censusSchedulingRepo;
        _patienteventQueries = patienteventQueries;
    }

    public async Task<IEnumerable<CensusConfigEntity>> GetAllFacilities(CancellationToken cancellationToken = default)
    {
        return await _censusConfigRepository.GetAllAsync(cancellationToken);
    }

    public async Task DeleteCensusConfigByFacilityId(string facilityId, CancellationToken cancellationToken = default)
    {
        var existing = await _censusConfigRepository.SingleOrDefaultAsync(c => c.FacilityID == facilityId, cancellationToken);
        if (existing == null)
        {
            return;
        }
        await _censusConfigRepository.DeleteAsync(existing, cancellationToken);
    }

    public async Task<CensusConfigEntity?> GetCensusConfigByFacilityId(string facilityId)
    {
        return await _censusConfigRepository.SingleOrDefaultAsync(c => c.FacilityID == facilityId);
    }

    public async Task<CensusConfigEntity> AddOrUpdateCensusConfig(CensusConfigModel entity, CancellationToken cancellationToken = default)
    {
        if (await _tenantApiService.CheckFacilityExists(entity.FacilityId, cancellationToken) == false)
        {
            throw new MissingTenantConfigurationException($"Facility {entity.FacilityId} not found.");
        }

        var newId = Guid.NewGuid().ToString();
        try
        {
            var (saved, created) = await _patienteventQueries.ExecuteInTransactionAsync(async token =>
            {
                var existing = await _censusConfigRepository.SingleOrDefaultAsync(
                    config => config.FacilityID == entity.FacilityId, token);
                var now = DateTime.UtcNow;
                if (existing is null)
                {
                    var config = new CensusConfigEntity
                    {
                        Id = newId,
                        FacilityID = entity.FacilityId,
                        ScheduledTrigger = entity.ScheduledTrigger,
                        Enabled = entity.Enabled ?? true,
                        CreateDate = now,
                        ModifyDate = now
                    };

                    await _censusConfigRepository.AddAsync(config, token);
                    return (config, true);
                }

                existing.ScheduledTrigger = entity.ScheduledTrigger;
                existing.ModifyDate = now;
                existing.Enabled = entity.Enabled ?? true;
                await _censusConfigRepository.UpdateAsync(existing, token);
                return (existing, existing.Id == newId);
            }, cancellationToken);

            // Quartz uses its own connection. Reconcile its jobs only after the configuration commits.
            var scheduler = await _schedulerFactory.GetScheduler(cancellationToken);
            if (saved.Enabled == true)
            {
                if (created)
                    await _censusSchedulingRepo.AddJobForFacility(saved, scheduler);
                else
                    await _censusSchedulingRepo.UpdateJobsForFacility(saved, scheduler);
            }
            else if (!created)
            {
                await _censusSchedulingRepo.DeleteJobsForFacility(saved.FacilityID, scheduler);
            }

            return saved;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception in CensusConfigManager.AddOrUpdateCensusConfig");
            throw;
        }
    }

    public Task DisableFacility(string facilityId, CancellationToken cancellationToken = default)
        => SetFacilityEnabledAsync(facilityId, false, cancellationToken);

    public Task EnableFacility(string facilityId, CancellationToken cancellationToken = default)
        => SetFacilityEnabledAsync(facilityId, true, cancellationToken);

    private async Task SetFacilityEnabledAsync(string facilityId, bool enabled, CancellationToken cancellationToken)
    {
        try
        {
            var config = await _patienteventQueries.ExecuteInTransactionAsync(async token =>
            {
                var existing = await _censusConfigRepository.SingleOrDefaultAsync(c => c.FacilityID == facilityId, token);
                if (existing is null)
                    return null;

                existing.Enabled = enabled;
                existing.ModifyDate = DateTime.UtcNow;
                await _censusConfigRepository.UpdateAsync(existing, token);
                return existing;
            }, cancellationToken);

            if (config is null)
                return;

            var scheduler = await _schedulerFactory.GetScheduler(cancellationToken);
            if (enabled)
                await _censusSchedulingRepo.AddJobForFacility(config, scheduler);
            else
                await _censusSchedulingRepo.DeleteJobsForFacility(facilityId, scheduler);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting Census scheduling to {Enabled} for facility {FacilityId}",
                enabled, facilityId.SanitizeAndRemove());
            throw;
        }
    }
}
