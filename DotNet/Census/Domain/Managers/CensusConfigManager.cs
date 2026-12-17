using System.Runtime.ExceptionServices;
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
    /// <returns>The configuration that was deleted, or null when the facility had none.</returns>
    Task<CensusConfigEntity?> DeleteCensusConfigByFacilityId(string facilityId, CancellationToken cancellationToken = default);
    Task<CensusConfigEntity?> GetCensusConfigByFacilityId(string facilityId, CancellationToken cancellationToken = default);
    /// <returns>The configuration as saved, and whether saving it created the row or updated one.</returns>
    Task<CensusConfigSaveResult> AddOrUpdateCensusConfig(CensusConfigModel entity, CancellationToken cancellationToken = default);
    /// <returns>The configuration whose jobs were removed, or null when the facility had none.</returns>
    Task<CensusConfigEntity?> DisableFacility(string facilityId, CancellationToken cancellationToken = default);
    /// <returns>The configuration whose jobs were restored, or null when the facility had none.</returns>
    Task<CensusConfigEntity?> EnableFacility(string facilityId, CancellationToken cancellationToken = default);
}

/// <summary>
/// What saving a census configuration did. <see cref="Created"/> is decided inside the transaction
/// that wrote the row, so it is true of the attempt that committed.
/// </summary>
public sealed record CensusConfigSaveResult(CensusConfigEntity Config, bool Created);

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

    public async Task<CensusConfigEntity?> DeleteCensusConfigByFacilityId(string facilityId, CancellationToken cancellationToken = default)
    {
        var existing = await _censusConfigRepository.SingleOrDefaultAsync(c => c.FacilityID == facilityId, cancellationToken);
        if (existing == null)
        {
            return null;
        }
        await _censusConfigRepository.DeleteAsync(existing, cancellationToken);
        return existing;
    }

    public async Task<CensusConfigEntity?> GetCensusConfigByFacilityId(string facilityId, CancellationToken cancellationToken = default)
    {
        return await _censusConfigRepository.SingleOrDefaultAsync(c => c.FacilityID == facilityId, cancellationToken);
    }

    public async Task<CensusConfigSaveResult> AddOrUpdateCensusConfig(CensusConfigModel entity, CancellationToken cancellationToken = default)
    {
        if (await _tenantApiService.CheckFacilityExists(entity.FacilityId, cancellationToken) == false)
        {
            throw new MissingTenantConfigurationException($"Facility {entity.FacilityId} not found.");
        }

        var newId = Guid.NewGuid().ToString();
        try
        {
            return await _patienteventQueries.ExecuteSerializableAsync(async token =>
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
                    if (config.Enabled == true)
                        await ApplyScheduleAsync(config, token);
                    return new CensusConfigSaveResult(config, Created: true);
                }

                existing.ScheduledTrigger = entity.ScheduledTrigger;
                existing.ModifyDate = now;
                existing.Enabled = entity.Enabled ?? true;
                await _censusConfigRepository.UpdateAsync(existing, token);
                await ApplyScheduleAsync(existing, token);
                return new CensusConfigSaveResult(existing, Created: false);
            }, cancellationToken);
        }
        catch (ScheduleUpdateException ex)
        {
            ex.Cause.Throw();
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception in CensusConfigManager.AddOrUpdateCensusConfig");
            throw;
        }
    }

    public Task<CensusConfigEntity?> DisableFacility(string facilityId, CancellationToken cancellationToken = default)
        => SetFacilityEnabledAsync(facilityId, false, cancellationToken);

    public Task<CensusConfigEntity?> EnableFacility(string facilityId, CancellationToken cancellationToken = default)
        => SetFacilityEnabledAsync(facilityId, true, cancellationToken);

    private async Task<CensusConfigEntity?> SetFacilityEnabledAsync(string facilityId, bool enabled, CancellationToken cancellationToken)
    {
        try
        {
            //the configuration is handed back so the caller can say which row was acted on: it is
            //read inside the transaction, so it is the row the change was made to.
            return await _patienteventQueries.ExecuteInTransactionAsync<CensusConfigEntity?>(async token =>
            {
                var existing = await _censusConfigRepository.SingleOrDefaultAsync(c => c.FacilityID == facilityId, token);
                if (existing is null)
                    return null;

                existing.Enabled = enabled;
                existing.ModifyDate = DateTime.UtcNow;
                await _censusConfigRepository.UpdateAsync(existing, token);
                await ApplyScheduleAsync(existing, token);
                return existing;
            }, cancellationToken);
        }
        catch (ScheduleUpdateException ex)
        {
            ex.Cause.Throw();
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting Census scheduling to {Enabled} for facility {FacilityId}",
                enabled, facilityId.SanitizeAndRemove());
            throw;
        }
    }

    private async Task ApplyScheduleAsync(CensusConfigEntity config, CancellationToken cancellationToken)
    {
        // The SQL write lock orders competing requests. Keep Quartz as the last operation before commit.
        // A Quartz failure must abort the request without being classified as a retryable SQL failure.
        try
        {
            var scheduler = await _schedulerFactory.GetScheduler(cancellationToken);
            if (config.Enabled == true)
                await _censusSchedulingRepo.UpdateJobsForFacility(config, scheduler);
            else
                await _censusSchedulingRepo.DeleteJobsForFacility(config.FacilityID, scheduler);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ScheduleUpdateException(exception);
        }
    }

    private sealed class ScheduleUpdateException(Exception cause) : Exception("Quartz scheduling failed.", cause)
    {
        public ExceptionDispatchInfo Cause { get; } = ExceptionDispatchInfo.Capture(cause);
    }
}
