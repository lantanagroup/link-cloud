using LantanaGroup.Link.Census.Application.Interfaces;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Models.Enums;
using LantanaGroup.Link.Census.Application.Models.Payloads.Cerner;
using LantanaGroup.Link.Census.Application.Models.Payloads.CernerList;
using LantanaGroup.Link.Census.Domain.Entities.POI;
using LantanaGroup.Link.Census.Domain.Managers;
using LantanaGroup.Link.Census.Domain.Queries;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;

namespace LantanaGroup.Link.Census.Application.Services
{
    public interface ICernerListService
    {
        Task<List<IBaseResponse>> ProcessAdmits(string facilityId, CernerPatientsAcquired cernerEventValue, CancellationToken cancellationToken);
        Task<List<IBaseResponse>> ProcessDischarges(string facilityId, CernerPatientsAcquired cernerEventValue, CancellationToken cancellationToken);
    }
    public class CernerListService : ICernerListService
    {
        private readonly ILogger<PatientListService> _logger;
        private readonly ICensusServiceMetrics _metrics;
        private readonly IPatientEventManager _patientEventManager;
        private readonly IPatientEventQueries _patientEventQueries;
        private readonly IPatientEncounterQueries _patientEncounterQueries;
        private readonly IPatientEncounterManager _patientEncounterManager;
        private readonly ICensusConfigManager _censusConfigManager;

        public CernerListService(ILogger<PatientListService> logger, ICensusServiceMetrics metrics, IPatientEventManager patientEventManager, IPatientEventQueries patientEventQueries, IPatientEncounterQueries patientEncounterQueries, IPatientEncounterManager patientEncounterManager, ICensusConfigManager censusConfigManager)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
            _patientEventQueries = patientEventQueries ?? throw new ArgumentNullException(nameof(patientEventQueries));
            _patientEventManager = patientEventManager ?? throw new ArgumentNullException(nameof(patientEventManager));
            _patientEncounterQueries =
                patientEncounterQueries ?? throw new ArgumentNullException(nameof(patientEncounterQueries));
            _patientEncounterManager =
                patientEncounterManager ?? throw new ArgumentNullException(nameof(patientEncounterManager));
            _censusConfigManager = censusConfigManager ?? throw new ArgumentNullException(nameof(censusConfigManager));
        }

        public async Task<List<IBaseResponse>> ProcessDischarges(string facilityId, CernerPatientsAcquired cernerEventValue, CancellationToken cancellationToken)
        {
            return await _patientEventQueries.ExecuteInTransactionAsync(async token =>
            {
                var admittedPatients = await _patientEncounterQueries.GetAdmittedPatientsByFacility(facilityId, token);
                var messages = new List<IBaseResponse>();

                foreach (var admitPatient in admittedPatients)
                {
                    token.ThrowIfCancellationRequested();
                    string admitPatientIdentifier = admitPatient.GetIdentifierByType(SourceType.SFTP_FHIR).Identifier;

                    if (cernerEventValue.PatientEncounters.Any(x => x.PatientId == admitPatientIdentifier))
                    {
                        continue;
                    }

                    var dischargePayload = new CernerListDischargePayload(admitPatientIdentifier, DateTime.UtcNow);
                    var patientEvent = dischargePayload.CreatePatientEvent(facilityId, admitPatient.CorrelationId);

                    dischargePayload.UpdatePatientEncounter(admitPatient);

                    await _patientEventManager.AddPatientEvent(patientEvent, token);
                    await _patientEncounterManager.UpdatePatientEncounterAsync(admitPatient, token);

                    messages.Add(new PatientEventResponse()
                    {
                        CorrelationId = admitPatient.CorrelationId,
                        FacilityId = facilityId,
                        TopicName = KafkaTopic.CernerPatientsAcquired.ToString(),
                        PatientEvent = new Models.Messages.PatientEvent()
                        {
                            PatientId = admitPatientIdentifier,
                            EventType = PatientEvents.Discharge.ToString()
                        }
                    });
                }

                return messages;
            }, cancellationToken);
        }
        public async Task<List<IBaseResponse>> ProcessAdmits(string facilityId, CernerPatientsAcquired cernerEventValue, CancellationToken cancellationToken)
        {
            try
            {
                return await _patientEventQueries.ExecuteInTransactionAsync(async token =>
                {
                    var messages = new List<IBaseResponse>();
                    var admittedPatients = await _patientEncounterQueries.GetAdmittedPatientsByFacility(facilityId, token);
                    foreach (var eventEncounter in cernerEventValue.PatientEncounters)
                    {
                        token.ThrowIfCancellationRequested();
                        var foundPatientEncounter = admittedPatients.FirstOrDefault(
                            x => x.MedicalRecordNumber == eventEncounter.MRN &&
                            x.PatientIdentifiers.Any(
                                y => y.Identifier == eventEncounter.PatientId &&
                                y.SourceType == SourceType.SFTP_FHIR.ToString()));

                        if (foundPatientEncounter != null && foundPatientEncounter.EncounterStatus == eventEncounter.EncounterStatus && foundPatientEncounter.EncounterType == eventEncounter.EncounterType && foundPatientEncounter.MedicalRecordNumber == eventEncounter.MRN)
                        {
                            continue;
                        }

                        if (foundPatientEncounter != null)
                        {
                            var updatePayload = new CernerListUpdatePayload(eventEncounter.PatientId, eventEncounter.EncounterId, eventEncounter.FinNumber, eventEncounter.MRN, eventEncounter.EncounterStatus, eventEncounter.EncounterType);
                            var patientEvent = updatePayload.CreatePatientEvent(facilityId, foundPatientEncounter.CorrelationId);

                            updatePayload.UpdatePatientEncounter(foundPatientEncounter);

                            await _patientEventManager.AddPatientEvent(patientEvent, token);
                            await _patientEncounterManager.UpdatePatientEncounterAsync(foundPatientEncounter, token);

                            messages.Add(new PatientEventResponse()
                            {
                                CorrelationId = foundPatientEncounter.CorrelationId,
                                FacilityId = facilityId,
                                TopicName = KafkaTopic.CernerPatientsAcquired.ToString(),
                                PatientEvent = new Models.Messages.PatientEvent()
                                {
                                    PatientId = eventEncounter.PatientId,
                                    EventType = PatientEvents.Update.ToString()
                                }
                            });
                        }
                        else
                        {
                            var correlationId = Guid.NewGuid().ToString();
                            var admitPayload = new CernerListAdmitPayload(eventEncounter.PatientId, DateTime.UtcNow, eventEncounter.EncounterId, eventEncounter.FinNumber, eventEncounter.MRN, eventEncounter.EncounterStatus, eventEncounter.EncounterType);

                            var patientEvent = admitPayload.CreatePatientEvent(facilityId, correlationId);

                            await _patientEventManager.AddPatientEvent(patientEvent, token);

                            PatientEncounter encounter = await _patientEncounterQueries.GetPatientEncounterByCorrelationIdAsync(correlationId, token);

                            if (encounter == null)
                            {
                                var patientEncounter = admitPayload.CreatePatientEncounter(facilityId, correlationId);
                                encounter = await _patientEncounterManager.AddPatientEncounterAsync(patientEncounter,
                                    token);
                            }

                            messages.Add(new PatientEventResponse()
                            {
                                CorrelationId = correlationId,
                                FacilityId = facilityId,
                                TopicName = KafkaTopic.CernerPatientsAcquired.ToString(),
                                PatientEvent = new Models.Messages.PatientEvent()
                                {
                                    PatientId = eventEncounter.PatientId,
                                    EventType = PatientEvents.Admit.ToString()
                                }
                            });
                        }
                    }

                    return messages;
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing Cerner list for facility {FacilityId}", facilityId);
                throw;
            }

        }
    }
}
