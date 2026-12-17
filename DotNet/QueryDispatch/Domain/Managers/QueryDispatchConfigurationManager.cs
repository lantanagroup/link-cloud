using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.QueryDispatch.Presentation.Services;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;
using Quartz;
using QueryDispatch.Domain.Context;

namespace QueryDispatch.Domain.Managers
{

    public interface IQueryDispatchConfigurationManager
    {
        public Task SaveConfigEntity(QueryDispatchConfigurationEntity config, List<DispatchSchedule> dispatchSchedules, CancellationToken cancellationToken);
        public Task AddConfigEntity(QueryDispatchConfigurationEntity config, CancellationToken cancellationToken);

        /// <summary>
        /// Deletes the facility's query dispatch configuration and its scheduled job.
        /// </summary>
        /// <returns>
        /// The id of the configuration that was deleted, or null when the facility had none. The
        /// endpoint's audit event names the row by it, so it is the row removed, not one read earlier.
        /// </returns>
        public Task<string?> DeleteConfigEntity(string facilityId, CancellationToken cancellationToken);
        public Task<QueryDispatchConfigurationEntity> GetConfigEntity(string facilityId, CancellationToken cancellationToken);
    }


    public class QueryDispatchConfigurationManager : IQueryDispatchConfigurationManager
    {
        private readonly IBaseEntityRepository<QueryDispatchConfigurationEntity> _repository;
        private readonly QueryDispatchDbContext _context;
        private readonly ILogger<QueryDispatchConfigurationManager> _logger;
        private readonly ISchedulerFactory _schedulerFactory;

        public QueryDispatchConfigurationManager(ILogger<QueryDispatchConfigurationManager> logger, IDatabase database, ISchedulerFactory schedulerFactory, QueryDispatchDbContext context)
        {
            _repository = database.QueryDispatchConfigurationRepo;
            _context = context;
            _logger = logger;
            _schedulerFactory = schedulerFactory ?? throw new ArgumentNullException(nameof(schedulerFactory));
        }

        public async Task SaveConfigEntity(QueryDispatchConfigurationEntity config, List<DispatchSchedule> dispatchSchedules, CancellationToken cancellationToken)
        {
            try
            {
                //The row is loaded tracked and saved inside the transaction, which is what lets the
                //shared audit mechanism report the schedule change. See dev-docs/auditing-an-endpoint.md.
                await _context.ExecuteInTransactionAsync(async token =>
                {
                    var current = await _context.QueryDispatchConfigurations.SingleAsync(item => item.Id == config.Id, token);

                    current.DispatchSchedules = dispatchSchedules;
                    current.ModifyDate = DateTime.UtcNow;
                    await _context.SaveChangesAsync(token);
                }, cancellationToken);

                _logger.LogInformation("Updated query dispatch configuration for facility {FacilityId}", HtmlInputSanitizer.Sanitize(config.FacilityId));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update query dispatch configuration for facility {FacilityId}", HtmlInputSanitizer.Sanitize(config.FacilityId));
                throw new ApplicationException($"Failed to update query dispatch configuration for facility {HtmlInputSanitizer.Sanitize(config.FacilityId)}.", ex);
            }
        }



        public async Task AddConfigEntity(QueryDispatchConfigurationEntity config, CancellationToken cancellationToken)
        {
            try
            {
                await _repository.AddAsync(config, cancellationToken);

                _logger.LogInformation("Created query dispatch configuration for facility {FacilityId}", HtmlInputSanitizer.Sanitize(config.FacilityId));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create query dispatch configuration for facility {FacilityId}", HtmlInputSanitizer.Sanitize(config.FacilityId));
                throw new ApplicationException($"Failed to create query dispatch configuration for facility {HtmlInputSanitizer.Sanitize(config.FacilityId)}.");
            }
        }

        public async Task<string?> DeleteConfigEntity(string facilityId, CancellationToken cancellationToken)
        {
            try
            {
                if (string.IsNullOrEmpty(facilityId))
                {
                    throw new ArgumentNullException(nameof(facilityId));
                }

                var config = await _repository.FirstOrDefaultAsync(x => x.FacilityId == facilityId);

                if (config == null)
                {
                    return null;
                }
                await _repository.DeleteAsync(config.Id, cancellationToken);

                _logger.LogInformation("Deleted query dispatch configuration for facility {FacilityId}", HtmlInputSanitizer.Sanitize(facilityId));

                await ScheduleService.DeleteJob(facilityId, await _schedulerFactory.GetScheduler());

                return config.Id;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete query dispatch configuration for facilityId {FacilityId}", HtmlInputSanitizer.Sanitize(facilityId));
                throw new ApplicationException($"Failed to delete query dispatch configuration for facilityId {HtmlInputSanitizer.Sanitize(facilityId)}");
            }
        }


        public async Task<QueryDispatchConfigurationEntity> GetConfigEntity(string facilityId, CancellationToken cancellationToken)
        {
            return await _repository.FirstOrDefaultAsync(x => x.FacilityId == facilityId);

        }
    }
}
