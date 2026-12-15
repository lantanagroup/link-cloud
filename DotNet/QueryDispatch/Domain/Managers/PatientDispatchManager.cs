using Confluent.Kafka;
using KellermanSoftware.CompareNetObjects;
using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.QueryDispatch.Presentation.Services;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;
using Quartz;
using QueryDispatch.Application.Settings;
using QueryDispatch.Domain.Context;

namespace QueryDispatch.Domain.Managers
{

    public interface IPatientDispatchManager
    {
        public Task<string> createPatientDispatch(PatientDispatchEntity patientDispatch, CancellationToken cancellationToken = default);
        public Task<bool> deletePatientDispatch(string facilityId, string patientId);
    }

    public class PatientDispatchManager : IPatientDispatchManager
    {
        private readonly IBaseEntityRepository<PatientDispatchEntity> _repository;
        private readonly ILogger<QueryDispatchConfigurationManager> _logger;
        private readonly IProducer<string, AuditEventMessage> _producer;
        private readonly CompareLogic _compareLogic;
        private readonly ISchedulerFactory _schedulerFactory;
        private readonly QueryDispatchDbContext _context;

        public PatientDispatchManager(ILogger<QueryDispatchConfigurationManager> logger, IDatabase database, ISchedulerFactory schedulerFactory, IProducer<string, AuditEventMessage> producer, QueryDispatchDbContext context)
        {
            _repository = database.PatientDispatchRepo;
            _logger = logger;
            _compareLogic = new CompareLogic();
            _compareLogic.Config.MaxDifferences = 25;
            _schedulerFactory = schedulerFactory ?? throw new ArgumentNullException(nameof(schedulerFactory));
            _producer = producer ?? throw new ArgumentNullException(nameof(producer));
            _context = context;
        }



        public async Task<string> createPatientDispatch(PatientDispatchEntity patientDispatch, CancellationToken cancellationToken = default)
        {
            try
            {
                // The factory assigns a new dispatch ID before this write.
                await _context.ExecuteInTransactionAsync(token => _repository.AddAsync(patientDispatch, token), cancellationToken,
                    verifySucceeded: token => _context.Set<PatientDispatchEntity>().AsNoTracking()
                        .AnyAsync(dispatch => dispatch.Id == patientDispatch.Id, token));

                _logger.LogInformation("Created patient dispatch for patient id {PatientId} in facility {FacilityId}", HtmlInputSanitizer.Sanitize(patientDispatch.PatientId), HtmlInputSanitizer.Sanitize(patientDispatch.FacilityId));

                await ScheduleService.CreateJobAndTrigger(patientDispatch, await _schedulerFactory.GetScheduler(cancellationToken), cancellationToken);

                var headers = new Headers
                    {
                        { "X-Correlation-Id", Guid.NewGuid().ToByteArray() }
                    };

                var auditMessage = new AuditEventMessage
                {
                    FacilityId = patientDispatch.FacilityId,
                    ServiceName = QueryDispatchConstants.ServiceName,
                    Action = AuditEventType.Create,
                    EventDate = DateTime.UtcNow,
                    Resource = typeof(PatientDispatchEntity).Name,
                    Notes = $"Created patient dispatch for patient id {HtmlInputSanitizer.Sanitize(patientDispatch.PatientId)} in facility {HtmlInputSanitizer.Sanitize(patientDispatch.FacilityId)}"
                };

                _producer.Produce(nameof(KafkaTopic.AuditableEventOccurred), new Message<string, AuditEventMessage>
                {
                    Value = auditMessage,
                    Headers = headers
                });

                _producer.Flush();

                return patientDispatch.FacilityId;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Create patient dispatch exception for patient id {PatientId} in facility {FacilityId}", HtmlInputSanitizer.Sanitize(patientDispatch.PatientId), HtmlInputSanitizer.Sanitize(patientDispatch.FacilityId));
                throw new ApplicationException($"Failed to create patient dispatch record for patient id {HtmlInputSanitizer.Sanitize(patientDispatch.PatientId)} in facility {HtmlInputSanitizer.Sanitize(patientDispatch.FacilityId)}.");
            }
        }

        public async Task<bool> deletePatientDispatch(string facilityId, string patientId)
        {
            try
            {
                var entity = await _repository.FirstOrDefaultAsync(x => x.FacilityId == facilityId && x.PatientId == patientId);
                if (entity != null)
                {
                    await _repository.RemoveAsync(entity);
                }
                _logger.LogInformation("Deleted Patient Dispatch record for patient id {PatientId} in facility {FacilityId}", HtmlInputSanitizer.Sanitize(patientId), HtmlInputSanitizer.Sanitize(facilityId));


                var headers = new Headers
                        {
                            { "X-Correlation-Id", Guid.NewGuid().ToByteArray() }
                        };

                var auditMessage = new AuditEventMessage
                {
                    FacilityId = facilityId,
                    ServiceName = QueryDispatchConstants.ServiceName,
                    Action = AuditEventType.Delete,
                    EventDate = DateTime.UtcNow,
                    Resource = typeof(PatientDispatchEntity).Name,
                    Notes = $"Deleted Patient Dispatch record for patient id {patientId} in facility {facilityId}"
                };

                _producer.Produce(nameof(KafkaTopic.AuditableEventOccurred), new Message<string, AuditEventMessage>
                {
                    Value = auditMessage,
                    Headers = headers
                });

                _producer.Flush();


                return true;

            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Patient dispatch delete exception for patientId {patientId} in facility {facilityId}", HtmlInputSanitizer.Sanitize(patientId), HtmlInputSanitizer.Sanitize(facilityId));

                return false;
            }
        }
    }
}
