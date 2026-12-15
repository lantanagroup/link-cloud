using IntegrationTests.DataAcquisition;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.QueryLog;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Requests;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using FhirQueryType = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.FhirQueryType;
using QueryPhase = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.QueryPhase;
using RequestStatus = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.RequestStatus;
using ResourceType = LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Models.Enums.ResourceType;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Queries;

[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class DataAcquisitionLogQueriesTests
{
    private readonly DataAcquisitionIntegrationTestFixture _fixture;

    public DataAcquisitionLogQueriesTests(DataAcquisitionIntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task GetResourceIdsForReportPatient_WithReportTrackingId_ReturnsOnlyCurrentReportResourceIds()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"ReportScopedIds_{Guid.NewGuid():N}";
        var correlationId = Guid.NewGuid().ToString();
        var currentReportTrackingId = Guid.NewGuid();
        var otherReportTrackingId = Guid.NewGuid();

        dbContext.DataAcquisitionLogs.AddRange(
            new DataAcquisitionLog
            {
                FacilityId = facilityId,
                CorrelationId = correlationId,
                ReportTrackingId = currentReportTrackingId,
                Status = RequestStatus.Completed,
                QueryPhase = QueryPhase.Initial,
                PatientId = "Patient/123",
                ScheduledReportEntity = new ScheduledReportEntity
                {
                    ReportTrackingId = currentReportTrackingId,
                    StartDate = DateTime.UtcNow.AddDays(-1),
                    EndDate = DateTime.UtcNow
                },
                ResourceIds = new List<DataAcquisitionLogResourceId> { new() { ResourceId = "Encounter/current" } },
                FhirQueries = new List<FhirQuery>
                {
                    new()
                    {
                        FacilityId = facilityId,
                        FhirQueryResourceTypes = new List<FhirQueryResourceType>
                        {
                            new() { ResourceType = Hl7.Fhir.Model.ResourceType.Encounter }
                        }
                    }
                }
            },
            new DataAcquisitionLog
            {
                FacilityId = facilityId,
                CorrelationId = correlationId,
                ReportTrackingId = otherReportTrackingId,
                Status = RequestStatus.Completed,
                QueryPhase = QueryPhase.Initial,
                PatientId = "Patient/123",
                ScheduledReportEntity = new ScheduledReportEntity
                {
                    ReportTrackingId = otherReportTrackingId,
                    StartDate = DateTime.UtcNow.AddDays(-1),
                    EndDate = DateTime.UtcNow
                },
                ResourceIds = new List<DataAcquisitionLogResourceId> { new() { ResourceId = "Encounter/other-report" } },
                FhirQueries = new List<FhirQuery>
                {
                    new()
                    {
                        FacilityId = facilityId,
                        FhirQueryResourceTypes = new List<FhirQueryResourceType>
                        {
                            new() { ResourceType = Hl7.Fhir.Model.ResourceType.Encounter }
                        }
                    }
                }
            });

        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.GetResourceIdsForReportPatient(
            correlationId,
            facilityId,
            currentReportTrackingId.ToString(),
            Hl7.Fhir.Model.ResourceType.Encounter.ToString());

        Assert.Equal(["current"], result);
    }

    [Fact]
    public async Task GetPendingAndRetryableFailedRequests_ReturnsEligibleLogs()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"Eligible_{tag}";
        var reportTrackingId = Guid.NewGuid();
        var scheduledReport = new ScheduledReportEntity
        {
            ReportTrackingId = reportTrackingId,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        };

        var pendingLog = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Pending,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport
        };
        dbContext.DataAcquisitionLogs.Add(pendingLog);

        var failedLog = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Failed,
            RetryAttempts = 5,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport
        };
        dbContext.DataAcquisitionLogs.Add(failedLog);

        var ineligibleLog = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.MaxRetriesReached,
            RetryAttempts = 10,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport
        };
        dbContext.DataAcquisitionLogs.Add(ineligibleLog);

        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.SearchAsync(new SearchDataAcquisitionLogRequest
        {
            FacilityId = facilityId,
            RequestStatuses = [RequestStatus.Pending, RequestStatus.Failed]
        });

        Assert.Equal(2, result.Records.Count);
        Assert.Contains(result.Records, l => l.Id == pendingLog.Id);
        Assert.Contains(result.Records, l => l.Id == failedLog.Id);
        Assert.DoesNotContain(result.Records, l => l.Id == ineligibleLog.Id);
    }

    [Fact]
    public async Task GetTailingMessages_ReturnsEligibleTailingMessages()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var correlationId = Guid.NewGuid().ToString();
        var facilityId = $"Tail_{Guid.NewGuid():N}";
        var reportTrackingId = Guid.NewGuid();

        var ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };

        var log1 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Completed,
            TailSent = false,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = ScheduledReportEntity
        };
        dbContext.DataAcquisitionLogs.Add(log1);

        var log2 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Completed,
            TailSent = false,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = ScheduledReportEntity
        };
        dbContext.DataAcquisitionLogs.Add(log2);

        // Incomplete log prevents tailing for this group
        var incompleteLog = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Pending,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = ScheduledReportEntity
        };
        dbContext.DataAcquisitionLogs.Add(incompleteLog);

        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.GetTailingMessages();

        // Our group has an incomplete log, so it should NOT appear in tailing messages
        Assert.DoesNotContain(result, m => m.CorrelationId == correlationId);
    }

    [Fact]
    public async Task GetTailingMessages_WithMixedStatusesIncludingCompletedOpOutcome_ReturnsTailingMessage()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var correlationId = Guid.NewGuid().ToString();
        var facilityId = $"TailMixed_{Guid.NewGuid():N}";
        var reportTrackingId = Guid.NewGuid();

        var ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };

        var log1 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Completed,
            TailSent = false,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = ScheduledReportEntity
        };
        dbContext.DataAcquisitionLogs.Add(log1);

        var log2 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Completed,
            TailSent = false,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = ScheduledReportEntity
        };
        dbContext.DataAcquisitionLogs.Add(log2);

        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.GetTailingMessages();

        var tailingMessage = Assert.Single(result, m => m.CorrelationId == correlationId);
        Assert.Equal(facilityId, tailingMessage.FacilityId);
        Assert.Contains(log1.Id, tailingMessage.LogIds);
        Assert.Contains(log2.Id, tailingMessage.LogIds);
    }

    [Fact]
    public async Task HasNoteContainingAsync_MatchesOnlyThatLogsNotes()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"NoteLookup_{Guid.NewGuid():N}";
        var withNote = new DataAcquisitionLog { FacilityId = facilityId, FhirVersion = "R4", Status = RequestStatus.Failed };
        var withoutNote = new DataAcquisitionLog { FacilityId = facilityId, FhirVersion = "R4", Status = RequestStatus.Failed };
        dbContext.DataAcquisitionLogs.AddRange(withNote, withoutNote);
        await dbContext.SaveChangesAsync();

        dbContext.DataAcquisitionLogNotes.AddRange(
            new DataAcquisitionLogNote
            {
                DataAcquisitionLogId = withNote.Id,
                Note = "[11/2/2026 3:00:00 PM] OperationOutcome encountered (HTTP Unauthorized): Retrying. Attempt 1."
            },
            new DataAcquisitionLogNote
            {
                DataAcquisitionLogId = withoutNote.Id,
                Note = "[11/2/2026 3:00:00 PM] OperationOutcome encountered (HTTP InternalServerError): Retrying. Attempt 1."
            });
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        Assert.True(await queries.HasNoteContainingAsync(withNote.Id, "OperationOutcome encountered (HTTP Unauthorized)"));
        Assert.False(await queries.HasNoteContainingAsync(withoutNote.Id, "OperationOutcome encountered (HTTP Unauthorized)"));
    }

    [Fact]
    public async Task GetTailingMessages_WithCompleted_ReturnsEligibleTailingMessages()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var correlationId = Guid.NewGuid().ToString();
        var facilityId = $"TailCompleted_{Guid.NewGuid():N}";
        var reportTrackingId = Guid.NewGuid();

        var ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };

        var log1 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Completed,
            TailSent = false,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = ScheduledReportEntity
        };
        dbContext.DataAcquisitionLogs.Add(log1);

        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.GetTailingMessages();

        var message = Assert.Single(result, m => m.CorrelationId == correlationId);
        Assert.Equal(facilityId, message.FacilityId);
        Assert.Contains(log1.Id, message.LogIds);
    }

    [Fact]
    public async Task GetCompleteLogAsync_ReturnsLogWithRelatedEntities()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"CompleteLog_{tag}";

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = Guid.NewGuid(),
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, QueryType = FhirQueryType.Read, FhirQueryResourceTypes = new List<FhirQueryResourceType> { new FhirQueryResourceType() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } } }
            }
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.GetAsync(log.Id);

        Assert.NotNull(result);
        Assert.Equal(log.Id, result.Id);
        Assert.NotNull(result.ScheduledReport);
        Assert.NotEmpty(result.FhirQuery);
    }

    [Fact]
    public async Task DataAcquisitionLog_Search_ByStatus_ReturnsMatchingLog()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var correlationId = Guid.NewGuid().ToString();
        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"SearchStatus_{tag}";
        var reportTrackingId = Guid.NewGuid();

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Completed,
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, FhirQueryResourceTypes = new List<FhirQueryResourceType> { new FhirQueryResourceType() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } } }
            }
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var refResource = new ReferenceResources { FacilityId = "test", QueryPhase = QueryPhase.Initial, ReferenceResource = "TestResource", ResourceId = "patient/12354", ResourceType = ResourceType.Encounter.ToString() };
        dbContext.ReferenceResources.Add(refResource);
        await dbContext.SaveChangesAsync();
        log.ReferenceResources.Add(refResource);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = (await queries.SearchAsync(new SearchDataAcquisitionLogRequest
        {
            FacilityId = facilityId,
            ReportTrackingId = reportTrackingId.ToString(),
            CorrelationId = correlationId
        })).Records.FirstOrDefault();

        Assert.NotNull(result);
        Assert.Equal(log.Id, result.Id);
    }

    [Fact]
    public async Task SearchAsync_CompletedLogWithoutCompletionDate_ReturnsModifyDateAsCompletionDate()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"CompletedDateFallback_{tag}";
        var reportTrackingId = Guid.NewGuid();
        var modifyDate = DateTime.UtcNow.AddMinutes(-5);

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CompletionDate = null,
            ModifyDate = modifyDate,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.SearchAsync(new SearchDataAcquisitionLogRequest
        {
            FacilityId = facilityId,
            RequestStatuses = [RequestStatus.Completed],
            PageNumber = 1,
            PageSize = 10
        });

        var record = Assert.Single(result.Records);
        Assert.Equal(log.Id, record.Id);
        Assert.Equal(modifyDate, record.CompletionDate);
    }

    [Fact]
    public async Task SearchQueryLogSummaryAsync_CompletedLogWithoutCompletionDate_ReturnsModifyDateAsCompletionDate()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"CompletedDateListFallback_{tag}";
        var reportTrackingId = Guid.NewGuid();
        var modifyDate = DateTime.UtcNow.AddMinutes(-5);

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CompletionDate = null,
            ModifyDate = modifyDate,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            QueryType = FhirQueryType.Read,
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery
                {
                    FacilityId = facilityId,
                    QueryType = FhirQueryType.Read,
                    FhirQueryResourceTypes = new List<FhirQueryResourceType>
                    {
                        new() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient }
                    }
                }
            }
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.SearchQueryLogSummaryAsync(new SearchDataAcquisitionLogRequest
        {
            FacilityId = facilityId,
            RequestStatuses = [RequestStatus.Completed],
            PageNumber = 1,
            PageSize = 10
        });

        var record = Assert.Single(result.Records);
        Assert.Equal(log.Id, record.Id);
        Assert.Equal(modifyDate, record.CompletionDate);
    }

    [Fact]
    public async Task SearchAsync_ReturnsMatchingResults()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"SearchMatch_{tag}";

        var log1 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = Guid.NewGuid(),
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log1);

        var log2 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Pending,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = Guid.NewGuid(),
            PatientId = "Patient/456",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log2);

        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var results = await queries.SearchAsync(new SearchDataAcquisitionLogRequest
        {
            FacilityId = facilityId,
            PageNumber = 1,
            PageSize = 10
        });

        Assert.Equal(2, results.Records.Count);
    }

    [Fact]
    public async Task GetDataAcquisitionLogAsync_ReturnsLog()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"GetLog_{tag}";

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = Guid.NewGuid(),
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            FhirQueries = new List<FhirQuery>()
            {
                new FhirQuery
                {
                    FacilityId = facilityId, IsReference = false, Paged = 25,
                    QueryType = FhirQueryType.Read, QueryParameters = new List<string>() { "Test " },
                    FhirQueryResourceTypes = new List<FhirQueryResourceType> { new FhirQueryResourceType() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } },
                    MeasureId = "TestMeasureId",
                    ResourceReferenceTypes = new List<ResourceReferenceType>()
                    {
                        new ResourceReferenceType { FacilityId = facilityId, QueryPhase = QueryPhase.Initial, ResourceType = "Patient", CreateDate = DateTime.UtcNow, ModifyDate = DateTime.UtcNow }
                    }
                }
            },
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var refGetLog = new ReferenceResources { FacilityId = "test", QueryPhase = QueryPhase.Polling, ReferenceResource = "Test", ResourceId = Guid.NewGuid().ToString(), ResourceType = "test", CreateDate = DateTime.UtcNow };
        dbContext.ReferenceResources.Add(refGetLog);
        await dbContext.SaveChangesAsync();
        log.ReferenceResources.Add(refGetLog);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.GetAsync(log.Id);

        Assert.NotNull(result);
        Assert.Equal(log.Id, result.Id);
        Assert.NotEmpty(result.FhirQuery);
        Assert.NotEmpty(result.FhirQuery.First().ResourceReferenceTypes);
        Assert.True(result.ReferenceResourceCount > 0);
    }

    [Fact]
    public async Task SearchAsync_By_ResourceType_ReturnsLog()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"SearchRT_{tag}";
        var correlationId = Guid.NewGuid().ToString();

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CorrelationId = correlationId,
            ReportTrackingId = Guid.NewGuid(),
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            FhirQueries = new List<FhirQuery>()
            {
                new FhirQuery
                {
                    FacilityId = facilityId, IsReference = false, Paged = 25,
                    QueryType = FhirQueryType.Read, QueryParameters = new List<string>() { "Test " },
                    FhirQueryResourceTypes = new List<FhirQueryResourceType> { new FhirQueryResourceType() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } },
                    MeasureId = "TestMeasureId",
                    ResourceReferenceTypes = new List<ResourceReferenceType>()
                    {
                        new ResourceReferenceType { FacilityId = facilityId, QueryPhase = QueryPhase.Initial, ResourceType = "Patient", CreateDate = DateTime.UtcNow, ModifyDate = DateTime.UtcNow }
                    }
                }
            },
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var refSearchRT = new ReferenceResources { FacilityId = "test", QueryPhase = QueryPhase.Polling, ReferenceResource = "Test", ResourceId = Guid.NewGuid().ToString(), ResourceType = "test", CreateDate = DateTime.UtcNow };
        dbContext.ReferenceResources.Add(refSearchRT);
        await dbContext.SaveChangesAsync();
        log.ReferenceResources.Add(refSearchRT);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = (await queries.SearchAsync(new SearchDataAcquisitionLogRequest
        {
            FacilityId = facilityId,
            ResourceType = "Patient"
        })).Records.FirstOrDefault();

        Assert.NotNull(result);
        Assert.Equal(log.Id, result.Id);
    }

    [Fact]
    public async Task GetDataAcquisitionLogStatisticsByReportAsync_ReturnsStatistics()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var reportTrackingId = Guid.NewGuid();
        var facilityId = $"Stat_{tag}";

        var log1 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            CompletionTimeMilliseconds = 100,
            QueryPhase = QueryPhase.Initial,
            QueryType = FhirQueryType.Read,
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            ResourceIds = new List<DataAcquisitionLogResourceId> { new() { ResourceId = "Patient/123" } },
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, FhirQueryResourceTypes = new List<FhirQueryResourceType> { new FhirQueryResourceType() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } } }
            }
        };
        dbContext.DataAcquisitionLogs.Add(log1);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var statistics = await queries.GetDataAcquisitionLogStatisticsByReportAsync(reportTrackingId.ToString());

        Assert.NotNull(statistics);
        Assert.Equal(1, statistics.TotalLogs);
        Assert.True(statistics.QueryPhaseCounts.ContainsKey(QueryPhase.Initial));
        Assert.True(statistics.RequestStatusCounts.ContainsKey(RequestStatus.Completed));
        Assert.True(statistics.ResourceTypeCounts.ContainsKey("Patient"));
        Assert.True(statistics.ResourceTypeCompletionTimeMilliseconds.ContainsKey("Patient"));
    }

    [Fact]
    public async Task GetDataAcquisitionLogStatisticsByReportAsync_IncludesCompleted()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var reportTrackingId = Guid.NewGuid();
        var facilityId = $"StatComp_{tag}";

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            CompletionTimeMilliseconds = 150,
            QueryPhase = QueryPhase.Initial,
            QueryType = FhirQueryType.Read,
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            ResourceIds = new List<DataAcquisitionLogResourceId>(),
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, FhirQueryResourceTypes = new List<FhirQueryResourceType> { new FhirQueryResourceType() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } } }
            }
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var statistics = await queries.GetDataAcquisitionLogStatisticsByReportAsync(reportTrackingId.ToString());

        Assert.NotNull(statistics);
        Assert.Equal(1, statistics.TotalLogs);
        Assert.True(statistics.RequestStatusCounts.ContainsKey(RequestStatus.Completed));
        Assert.Equal(1, statistics.RequestStatusCounts[RequestStatus.Completed]);
    }

    [Fact]
    public async Task CheckIfReferenceResourceHasBeenSent_ReturnsTrueIfSent()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"RefSent_{tag}";
        var reportTrackingId = Guid.NewGuid();
        var correlationId = Guid.NewGuid().ToString();
        var referenceId = $"Patient/{tag}";

        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Completed,
            PatientId = "Patient/123",
            ResourceIds = new List<DataAcquisitionLogResourceId> { new() { ResourceId = referenceId } },
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var hasBeenSent = await queries.CheckIfReferenceResourceHasBeenSent(referenceId, reportTrackingId.ToString(), facilityId, correlationId);

        Assert.True(hasBeenSent);
    }

    [Fact]
    public async Task GetFacilitiesWithPendingAndRetryableFailedRequests_ReturnsUniqueFacilities()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facility1 = $"Fac1_{tag}";
        var facility2 = $"Fac2_{tag}";
        var reportTrackingId1 = Guid.NewGuid();
        var reportTrackingId2 = Guid.NewGuid();
        var reportTrackingId3 = Guid.NewGuid();

        var log1 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facility1,
            Status = RequestStatus.Pending,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId1,
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId1, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log1);

        var log2 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facility2,
            Status = RequestStatus.Failed,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId2,
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId2, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log2);

        var log3 = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facility1,
            Status = RequestStatus.Failed,
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId3,
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = reportTrackingId3, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log3);

        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var facilities = await queries.GetFacilitiesWithPendingAndRetryableFailedRequests();

        // Global query — just verify our facilities are included
        Assert.Contains(facility1, facilities);
        Assert.Contains(facility2, facilities);
    }

    [Fact]
    public async Task GetNextEligibleBatchForFacility_ReturnsBatchOfLogs()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"Batch_{tag}";

        for (int i = 1; i <= 5; i++)
        {
            var log = new DataAcquisitionLog
            {
                FhirVersion = "test",
                TraceId = Guid.NewGuid().ToString(),
                FacilityId = facilityId,
                Status = RequestStatus.Pending,
                CorrelationId = Guid.NewGuid().ToString(),
                ReportTrackingId = Guid.NewGuid(),
                PatientId = "Patient/123",
                ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
            };
            dbContext.DataAcquisitionLogs.Add(log);
        }
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var batch = await queries.GetNextEligibleBatchForFacility(facilityId, null, 3, new() { RequestStatus.Pending });

        Assert.Equal(3, batch.Count);
        Assert.All(batch, l => Assert.Equal(facilityId, l.FacilityId));
    }

    [Fact]
    public async Task GetNextEligibleBatchForFacility_ReturnsInitialLocationReferenceLog_WhenOrganizationLocationConfigurationIsActive()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"OrgLocBatch_{tag}";
        var correlationId = Guid.NewGuid().ToString();
        var reportTrackingId = Guid.NewGuid();
        var scheduledReport = new ScheduledReportEntity
        {
            ReportTrackingId = reportTrackingId,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        };

        dbContext.LocationConfigurations.Add(new OrganizationLocationConfiguration
        {
            FacilityId = facilityId,
            Description = "Active org-location mapping",
            IsActive = true
        });

        var pendingPrimary = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Pending,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport,
            FhirQueries =
            [
                new FhirQuery
                {
                    FacilityId = facilityId,
                    QueryType = FhirQueryType.Search,
                    FhirQueryResourceTypes =
                    [
                        new FhirQueryResourceType { ResourceType = Hl7.Fhir.Model.ResourceType.Condition }
                    ]
                }
            ]
        };

        var locationReferenceLog = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.Pending,
            QueryPhase = QueryPhase.Initial,
            ReferenceResourceType = Hl7.Fhir.Model.ResourceType.Location.ToString(),
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport,
            FhirQueries =
            [
                new FhirQuery
                {
                    FacilityId = facilityId,
                    IsReference = true,
                    QueryType = FhirQueryType.Search,
                    FhirQueryResourceTypes =
                    [
                        new FhirQueryResourceType { ResourceType = Hl7.Fhir.Model.ResourceType.Location }
                    ]
                }
            ]
        };

        dbContext.DataAcquisitionLogs.AddRange(pendingPrimary, locationReferenceLog);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var batch = await queries.GetNextEligibleBatchForFacility(
            facilityId,
            null,
            10,
            [RequestStatus.Pending],
            DateTime.UtcNow);

        Assert.DoesNotContain(batch, log => log.Id == pendingPrimary.Id);
        Assert.Contains(batch, log => log.Id == locationReferenceLog.Id);
    }

    [Fact]
    public async Task FailStalledQueuedLogsAsync_FailsStalledLogs()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var stallMinutes = 15;
        var stalledDate = DateTime.UtcNow.AddMinutes(-(stallMinutes + 1));
        var recentDate = DateTime.UtcNow;

        var stalledLog = new DataAcquisitionLog
        {
            FacilityId = $"FailStalled_{tag}",
            Status = RequestStatus.Queued,
            ModifyDate = stalledDate
        };

        var recentLog = new DataAcquisitionLog
        {
            FacilityId = $"FailStalled_{tag}",
            Status = RequestStatus.Queued,
            ModifyDate = recentDate
        };

        dbContext.DataAcquisitionLogs.AddRange(stalledLog, recentLog);
        await dbContext.SaveChangesAsync();

        var manager = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogManager>();

        int rowsAffected = await manager.FailStalledQueuedLogsAsync(stallMinutes);

        // Global operation — verify our specific logs instead of exact count
        Assert.True(rowsAffected >= 1);

        await dbContext.Entry(stalledLog).ReloadAsync();
        Assert.Equal(RequestStatus.Failed, stalledLog.Status);

        await dbContext.Entry(recentLog).ReloadAsync();
        Assert.Equal(RequestStatus.Queued, recentLog.Status);
    }

    [Fact]
    public async Task ResetStalledProcessingLogsAsync_ResetsStalledLogs()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var stallMinutes = 240;
        var stalledDate = DateTime.UtcNow.AddMinutes(-(stallMinutes + 1));
        var recentDate = DateTime.UtcNow;

        var stalledLog = new DataAcquisitionLog
        {
            FacilityId = $"ResetStalled_{tag}",
            Status = RequestStatus.Processing,
            ModifyDate = stalledDate
        };

        var recentLog = new DataAcquisitionLog
        {
            FacilityId = $"ResetStalled_{tag}",
            Status = RequestStatus.Processing,
            ModifyDate = recentDate
        };

        dbContext.DataAcquisitionLogs.AddRange(stalledLog, recentLog);
        await dbContext.SaveChangesAsync();

        var manager = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogManager>();

        int rowsAffected = await manager.ResetStalledProcessingLogsAsync(stallMinutes);

        Assert.True(rowsAffected >= 1);

        await dbContext.Entry(stalledLog).ReloadAsync();
        Assert.Equal(RequestStatus.Pending, stalledLog.Status);

        await dbContext.Entry(recentLog).ReloadAsync();
        Assert.Equal(RequestStatus.Processing, recentLog.Status);
    }

    [Fact]
    public async Task FailStalledQueuedLogsAsync_RespectsMaxBatches()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var stallMinutes = 15;
        var stalledDate = DateTime.UtcNow.AddMinutes(-(stallMinutes + 1));

        var stalledLogs = Enumerable.Range(1, 250).Select(i => new DataAcquisitionLog
        {
            FacilityId = $"FailBatch_{tag}",
            Status = RequestStatus.Queued,
            ModifyDate = stalledDate
        }).ToList();

        dbContext.DataAcquisitionLogs.AddRange(stalledLogs);
        await dbContext.SaveChangesAsync();

        var manager = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogManager>();

        int rowsAffected = await manager.FailStalledQueuedLogsAsync(stallMinutes, maxBatches: 1);

        Assert.True(rowsAffected >= 100);

        var testLogIds = stalledLogs.Select(l => l.Id).ToList();
        var failedCount = await dbContext.DataAcquisitionLogs
            .CountAsync(l => testLogIds.Contains(l.Id) && l.Status == RequestStatus.Failed);
        var stillQueuedCount = await dbContext.DataAcquisitionLogs
            .CountAsync(l => testLogIds.Contains(l.Id) && l.Status == RequestStatus.Queued);
        Assert.Equal(100, failedCount);
        Assert.Equal(150, stillQueuedCount);
    }

    [Fact]
    public async Task ResetStalledProcessingLogsAsync_RespectsMaxBatches()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var stallMinutes = 240;
        var stalledDate = DateTime.UtcNow.AddMinutes(-(stallMinutes + 1));

        var stalledLogs = Enumerable.Range(1, 250).Select(i => new DataAcquisitionLog
        {
            FacilityId = $"ResetBatch_{tag}",
            Status = RequestStatus.Processing,
            ModifyDate = stalledDate
        }).ToList();

        dbContext.DataAcquisitionLogs.AddRange(stalledLogs);
        await dbContext.SaveChangesAsync();

        var manager = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogManager>();

        int rowsAffected = await manager.ResetStalledProcessingLogsAsync(stallMinutes, maxBatches: 2);

        Assert.True(rowsAffected >= 200);

        var testLogIds = stalledLogs.Select(l => l.Id).ToList();
        var pendingCount = await dbContext.DataAcquisitionLogs
            .CountAsync(l => testLogIds.Contains(l.Id) && l.Status == RequestStatus.Pending);
        var stillProcessingCount = await dbContext.DataAcquisitionLogs
            .CountAsync(l => testLogIds.Contains(l.Id) && l.Status == RequestStatus.Processing);
        Assert.Equal(200, pendingCount);
        Assert.Equal(50, stillProcessingCount);
    }

    // ==================== GetNonTerminalDependencyResourceTypes Tests ====================

    [Fact]
    public async Task GetNonTerminalDependencyResourceTypes_EmptyInput_ReturnsEmpty()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var nullResult = await queries.GetNonTerminalDependencyResourceTypes(
            "corr", "facility", resourceTypes: null!, CancellationToken.None);
        var emptyResult = await queries.GetNonTerminalDependencyResourceTypes(
            "corr", "facility", new List<string>(), CancellationToken.None);
        var missingCorrResult = await queries.GetNonTerminalDependencyResourceTypes(
            "", "facility", ["Patient"], CancellationToken.None);
        var missingFacilityResult = await queries.GetNonTerminalDependencyResourceTypes(
            "corr", "  ", ["Patient"], CancellationToken.None);

        Assert.Empty(nullResult);
        Assert.Empty(emptyResult);
        Assert.Empty(missingCorrResult);
        Assert.Empty(missingFacilityResult);
    }

    [Fact]
    public async Task GetNonTerminalDependencyResourceTypes_InvalidResourceType_IsSkippedNonBlocking()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"DepInvalid_{tag}";
        var correlationId = Guid.NewGuid().ToString();

        // Seed a non-terminal Patient log so that — if the unparseable type were
        // to accidentally be broadened — it would blow up and fail the test.
        dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Queued,
            CorrelationId = correlationId,
            ReportTrackingId = Guid.NewGuid(),
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, QueryType = FhirQueryType.Read,
                    FhirQueryResourceTypes = new List<FhirQueryResourceType> { new() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } } }
            }
        });
        await dbContext.SaveChangesAsync();

        var result = await queries.GetNonTerminalDependencyResourceTypes(
            correlationId, facilityId,
            ["NotARealResource", "AlsoFake"],
            CancellationToken.None);

        // Unparseable types are skipped with a warning and treated as non-blocking.
        Assert.Empty(result);
    }

    [Fact]
    public async Task GetNonTerminalDependencyResourceTypes_MissingProducer_ReturnsEmptyForThatType()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"DepMissing_{tag}";
        var correlationId = Guid.NewGuid().ToString();

        // Seed an Encounter log only — nothing for Patient. Asking about Patient should
        // fail open (missing producer ≠ blocking).
        dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Queued,
            CorrelationId = correlationId,
            ReportTrackingId = Guid.NewGuid(),
            PatientId = "Patient/123",
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow },
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, QueryType = FhirQueryType.Search,
                    FhirQueryResourceTypes = new List<FhirQueryResourceType> { new() { ResourceType = Hl7.Fhir.Model.ResourceType.Encounter } } }
            }
        });
        await dbContext.SaveChangesAsync();

        var result = await queries.GetNonTerminalDependencyResourceTypes(
            correlationId, facilityId,
            ["Patient"],
            CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetNonTerminalDependencyResourceTypes_MixedValidAndInvalid_OnlyNonTerminalValidReturned()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"DepMixed_{tag}";
        var correlationId = Guid.NewGuid().ToString();
        var reportTrackingId = Guid.NewGuid();
        var scheduledReport = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };

        // Patient log — non-terminal (Queued) → should block.
        dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Queued,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport,
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, QueryType = FhirQueryType.Read,
                    FhirQueryResourceTypes = new List<FhirQueryResourceType> { new() { ResourceType = Hl7.Fhir.Model.ResourceType.Patient } } }
            }
        });

        // Encounter log — terminal (Completed) → should NOT block.
        dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = RequestStatus.Completed,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport,
            FhirQueries = new List<FhirQuery>
            {
                new FhirQuery { MeasureId = "test", FacilityId = facilityId, QueryType = FhirQueryType.Search,
                    FhirQueryResourceTypes = new List<FhirQueryResourceType> { new() { ResourceType = Hl7.Fhir.Model.ResourceType.Encounter } } }
            }
        });
        await dbContext.SaveChangesAsync();

        // Mix: non-terminal producer + terminal producer + missing producer + invalid type.
        var result = await queries.GetNonTerminalDependencyResourceTypes(
            correlationId, facilityId,
            ["Patient", "Encounter", "Condition", "Garbage"],
            CancellationToken.None);

        // Only Patient should come back — Encounter is terminal, Condition has no producer, Garbage is unparseable.
        Assert.Single(result);
        Assert.Equal("Patient", result[0]);
    }

    [Fact]
    public async Task GetNonTerminalDependencyResourceTypes_NotReportableAndConfigurationMissing_AreTerminalNonBlocking()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"DepTerminalNew_{tag}";
        var correlationId = Guid.NewGuid().ToString();
        var reportTrackingId = Guid.NewGuid();
        var scheduledReport = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };

        DataAcquisitionLog DependencyLog(Hl7.Fhir.Model.ResourceType resourceType, RequestStatus status) => new()
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            Status = status,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport,
            FhirQueries = new List<FhirQuery>
            {
                new() { MeasureId = "test", FacilityId = facilityId, QueryType = FhirQueryType.Search,
                    FhirQueryResourceTypes = new List<FhirQueryResourceType> { new() { ResourceType = resourceType } } }
            }
        };

        dbContext.DataAcquisitionLogs.AddRange(
            // Patient — non-terminal (Queued) → blocks. Control proving the query returns something.
            DependencyLog(Hl7.Fhir.Model.ResourceType.Patient, RequestStatus.Queued),
            // Encounter — NotReportable (terminal) → must NOT block.
            DependencyLog(Hl7.Fhir.Model.ResourceType.Encounter, RequestStatus.NotReportable),
            // Condition — ConfigurationMissing (terminal) → must NOT block.
            DependencyLog(Hl7.Fhir.Model.ResourceType.Condition, RequestStatus.ConfigurationMissing));
        await dbContext.SaveChangesAsync();

        var result = await queries.GetNonTerminalDependencyResourceTypes(
            correlationId, facilityId,
            ["Patient", "Encounter", "Condition"],
            CancellationToken.None);

        // Only Patient blocks; NotReportable and ConfigurationMissing are terminal → non-blocking.
        Assert.Single(result);
        Assert.Equal("Patient", result[0]);
    }

    [Fact]
    public async Task GetNextEligibleBatchForFacility_NotReportableSibling_DoesNotBlockDependentLog()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"OrgLocSeq_{tag}";

        dbContext.LocationConfigurations.Add(new OrganizationLocationConfiguration
        {
            FacilityId = facilityId,
            Description = "Active org-location mapping",
            IsActive = true
        });

        DataAcquisitionLog InitialLog(string correlationId, Guid reportTrackingId, ScheduledReportEntity scheduledReport,
            Hl7.Fhir.Model.ResourceType resourceType, RequestStatus status) => new()
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = status,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport,
            FhirQueries =
            [
                new FhirQuery { FacilityId = facilityId, QueryType = FhirQueryType.Search,
                    FhirQueryResourceTypes = [new FhirQueryResourceType { ResourceType = resourceType }] }
            ]
        };

        // Correlation A: a dependent (Condition) log whose only Encounter sibling is NotReportable (terminal)
        // → the dependent should be unblocked.
        var corrA = Guid.NewGuid().ToString();
        var reportA = Guid.NewGuid();
        var schedA = new ScheduledReportEntity { ReportTrackingId = reportA, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };
        var dependentA = InitialLog(corrA, reportA, schedA, Hl7.Fhir.Model.ResourceType.Condition, RequestStatus.Pending);
        var encounterSiblingA = InitialLog(corrA, reportA, schedA, Hl7.Fhir.Model.ResourceType.Encounter, RequestStatus.NotReportable);

        // Correlation B (control): identical shape but the Encounter sibling is still Queued (non-terminal)
        // → the dependent must remain blocked.
        var corrB = Guid.NewGuid().ToString();
        var reportB = Guid.NewGuid();
        var schedB = new ScheduledReportEntity { ReportTrackingId = reportB, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };
        var dependentB = InitialLog(corrB, reportB, schedB, Hl7.Fhir.Model.ResourceType.Condition, RequestStatus.Pending);
        var encounterSiblingB = InitialLog(corrB, reportB, schedB, Hl7.Fhir.Model.ResourceType.Encounter, RequestStatus.Queued);

        dbContext.DataAcquisitionLogs.AddRange(dependentA, encounterSiblingA, dependentB, encounterSiblingB);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var batch = await queries.GetNextEligibleBatchForFacility(
            facilityId, null, 50, [RequestStatus.Pending], DateTime.UtcNow);

        Assert.Contains(batch, l => l.Id == dependentA.Id);
        Assert.DoesNotContain(batch, l => l.Id == dependentB.Id);
    }

    [Fact]
    public async Task GetTailingMessages_WithNotReportable_ReturnsEligibleTailingMessages()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var correlationId = Guid.NewGuid().ToString();
        var facilityId = $"TailNotReportable_{Guid.NewGuid():N}";
        var reportTrackingId = Guid.NewGuid();
        var scheduledReport = new ScheduledReportEntity { ReportTrackingId = reportTrackingId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow };

        // A correlation whose only log is NotReportable is fully terminal → the safety-net tail must fire.
        var log = new DataAcquisitionLog
        {
            FhirVersion = "test",
            TraceId = Guid.NewGuid().ToString(),
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            Status = RequestStatus.NotReportable,
            TailSent = false,
            QueryPhase = QueryPhase.Initial,
            PatientId = "Patient/123",
            ScheduledReportEntity = scheduledReport
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var result = await queries.GetTailingMessages();

        var message = Assert.Single(result, m => m.CorrelationId == correlationId);
        Assert.Equal(facilityId, message.FacilityId);
        Assert.Contains(log.Id, message.LogIds);
    }

    [Fact]
    public async Task GetAcquiredResourceCountsByPatientTypeAsync_GroupsByPatientAndType()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var reportId = Guid.NewGuid();
        var otherReportId = Guid.NewGuid();
        var facilityId = $"AcqCount_{Guid.NewGuid():N}";
        var otherFacilityId = $"AcqCountOther_{Guid.NewGuid():N}";
        var schedule = new ScheduledReportEntity
        {
            ReportTrackingId = reportId,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        };
        var otherSchedule = new ScheduledReportEntity
        {
            ReportTrackingId = otherReportId,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        };

        DataAcquisitionLog Log(
            ScheduledReportEntity scheduledReport,
            string facility,
            string? patientId,
            RequestStatus status,
            bool deleted,
            params string[] resourceIds) =>
            new()
            {
                FacilityId = facility,
                PatientId = patientId,
                Status = status,
                IsDeleted = deleted,
                ReportTrackingId = scheduledReport.ReportTrackingId,
                CorrelationId = Guid.NewGuid().ToString(),
                TraceId = Guid.NewGuid().ToString(),
                FhirVersion = "test",
                TailSent = true,
                ScheduledReportEntity = scheduledReport,
                ResourceIds = resourceIds.Select(id => new DataAcquisitionLogResourceId { ResourceId = id }).ToList()
            };

        dbContext.DataAcquisitionLogs.AddRange(
            Log(schedule, facilityId, "patient-1", RequestStatus.Completed, false,
                "Observation/1", "Observation/2", "Encounter/enc-1"),
            Log(schedule, facilityId, "patient-1", RequestStatus.Completed, false, "Observation/3"),
            Log(schedule, facilityId, "patient-2", RequestStatus.Completed, false, "Condition/c1"),
            Log(schedule, facilityId, "patient-1", RequestStatus.Pending, false, "Observation/pending"),
            Log(schedule, facilityId, "patient-1", RequestStatus.Completed, true, "Observation/deleted"),
            Log(schedule, facilityId, null, RequestStatus.Completed, false, "Observation/no-patient"),
            Log(schedule, otherFacilityId, "patient-1", RequestStatus.Completed, false, "MedicationRequest/m1"),
            Log(otherSchedule, facilityId, "patient-1", RequestStatus.Completed, false, "Observation/other-report"));
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var forFacility = await queries.GetAcquiredResourceCountsByPatientTypeAsync(reportId.ToString(), facilityId);
        var byKey = forFacility.ToDictionary(row => (row.PatientId, row.ResourceType), row => row.Count);

        Assert.Equal(3, forFacility.Count);
        Assert.Equal(3, byKey[("patient-1", "Observation")]);
        Assert.Equal(1, byKey[("patient-1", "Encounter")]);
        Assert.Equal(1, byKey[("patient-2", "Condition")]);

        var forReport = await queries.GetAcquiredResourceCountsByPatientTypeAsync(reportId.ToString());
        Assert.Equal(4, forReport.Count);
        Assert.Equal(3, forReport.Single(row => row.PatientId == "patient-1" && row.ResourceType == "Observation").Count);
        Assert.Contains(forReport, row =>
            row.PatientId == "patient-1" && row.ResourceType == "MedicationRequest" && row.Count == 1);
    }

    [Fact]
    public async Task GetDataAcquisitionLogStatisticsByReportAsync_ResourceIdsOfMixedShapes_CountsByTextBeforeSlash()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var reportTrackingId = Guid.NewGuid();
        var otherReportTrackingId = Guid.NewGuid();
        var facilityId = $"StatTypes_{Guid.NewGuid():N}";
        var schedule = NewSchedule(reportTrackingId);
        var otherSchedule = NewSchedule(otherReportTrackingId);

        dbContext.DataAcquisitionLogs.AddRange(
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-1",
                             RequestStatus.Completed,
                             resourceIds:
                             [
                                 "Observation/1",
                                 "Observation/2",
                                 "Condition/c1",
                                 "bare-id",
                                 "/leading-slash"
                             ]),
            NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Completed, resourceIds: [""]),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-1",
                             RequestStatus.Pending,
                             resourceIds: ["Observation/pending"]),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-1",
                             RequestStatus.Completed,
                             isDeleted: true,
                             resourceIds: ["Observation/deleted"]),
            NewStatisticsLog(otherSchedule,
                             facilityId,
                             "patient-1",
                             RequestStatus.Completed,
                             resourceIds: ["Observation/other-report"]));
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var statistics = await queries.GetDataAcquisitionLogStatisticsByReportAsync(reportTrackingId.ToString());

        var expected = new Dictionary<string, int>
        {
            ["Observation"] = 2,
            ["Condition"] = 1,
            ["bare-id"] = 1,
            ["/leading-slash"] = 1
        };
        Assert.Equal(expected, statistics.ResourceTypeCounts);
        Assert.Equal(5, statistics.TotalResourcesAcquired);
    }

    [Fact]
    public async Task GetDataAcquisitionLogStatisticsByReportAsync_MixedLogs_TotalsExcludeDeletedAndOtherReports()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var reportTrackingId = Guid.NewGuid();
        var otherReportTrackingId = Guid.NewGuid();
        var facilityId = $"StatTotals_{Guid.NewGuid():N}";
        var schedule = NewSchedule(reportTrackingId);
        var otherSchedule = NewSchedule(otherReportTrackingId);

        dbContext.DataAcquisitionLogs.AddRange(
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-1",
                             RequestStatus.Completed,
                             QueryPhase.Initial,
                             FhirQueryType.Read,
                             retryAttempts: 1,
                             completionTimeMilliseconds: 100),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-1",
                             RequestStatus.MaxRetriesReached,
                             QueryPhase.Supplemental,
                             FhirQueryType.Search,
                             completionTimeMilliseconds: 200),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-2",
                             RequestStatus.Pending,
                             QueryPhase.Supplemental,
                             FhirQueryType.Search,
                             retryAttempts: 2),
            NewStatisticsLog(schedule, facilityId, "patient-3", status: null),
            NewStatisticsLog(schedule,
                             facilityId,
                             patientId: null,
                             RequestStatus.Completed,
                             completionTimeMilliseconds: 50),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-4",
                             RequestStatus.Completed,
                             QueryPhase.Initial,
                             FhirQueryType.Read,
                             retryAttempts: 5,
                             completionTimeMilliseconds: 1000,
                             isDeleted: true),
            NewStatisticsLog(otherSchedule,
                             facilityId,
                             "patient-5",
                             RequestStatus.Completed,
                             QueryPhase.Initial,
                             FhirQueryType.Read,
                             retryAttempts: 7,
                             completionTimeMilliseconds: 2000));
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var statistics = await queries.GetDataAcquisitionLogStatisticsByReportAsync(reportTrackingId.ToString());

        Assert.Equal(5, statistics.TotalLogs);
        Assert.Equal(3, statistics.TotalPatients);
        Assert.Equal(3, statistics.TotalRetryAttempts);
        Assert.Equal(350, statistics.TotalCompletionTimeMilliseconds);
        Assert.Equal(1, statistics.TotalCompletedPatients);
        Assert.Equal(new Dictionary<RequestStatus, int>
                     {
                         [RequestStatus.Completed] = 2,
                         [RequestStatus.MaxRetriesReached] = 1,
                         [RequestStatus.Pending] = 1
                     },
                     statistics.RequestStatusCounts);
        Assert.Equal(new Dictionary<FhirQueryType, int>
                     {
                         [FhirQueryType.Read] = 1,
                         [FhirQueryType.Search] = 2
                     },
                     statistics.QueryTypeCounts);
        Assert.Equal(new Dictionary<QueryPhase, int>
                     {
                         [QueryPhase.Initial] = 1,
                         [QueryPhase.Supplemental] = 2
                     },
                     statistics.QueryPhaseCounts);
    }

    [Fact]
    public async Task GetDataAcquisitionLogStatisticsByReportAsync_RepeatedTypes_KeysByDistinctSortedTypes()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var reportTrackingId = Guid.NewGuid();
        var facilityId = $"StatTimes_{Guid.NewGuid():N}";
        var schedule = NewSchedule(reportTrackingId);

        dbContext.DataAcquisitionLogs.AddRange(
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-1",
                             RequestStatus.Completed,
                             completionTimeMilliseconds: 100,
                             queryResourceTypes:
                             [
                                 [Hl7.Fhir.Model.ResourceType.Observation, Hl7.Fhir.Model.ResourceType.Condition],
                                 [Hl7.Fhir.Model.ResourceType.Observation]
                             ]),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-2",
                             RequestStatus.Completed,
                             completionTimeMilliseconds: 300,
                             queryResourceTypes:
                             [
                                 [Hl7.Fhir.Model.ResourceType.Condition, Hl7.Fhir.Model.ResourceType.Observation]
                             ]),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-3",
                             RequestStatus.Completed,
                             completionTimeMilliseconds: 50,
                             queryResourceTypes: [[Hl7.Fhir.Model.ResourceType.Patient]]),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-4",
                             RequestStatus.Pending,
                             queryResourceTypes: [[Hl7.Fhir.Model.ResourceType.Encounter]]),
            NewStatisticsLog(schedule,
                             facilityId,
                             "patient-5",
                             RequestStatus.Completed,
                             completionTimeMilliseconds: 10,
                             isDeleted: true,
                             queryResourceTypes: [[Hl7.Fhir.Model.ResourceType.Coverage]]));
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var statistics = await queries.GetDataAcquisitionLogStatisticsByReportAsync(reportTrackingId.ToString());

        var expected = new Dictionary<string, long>
        {
            ["Condition,Observation"] = 400,
            ["Patient"] = 50
        };
        Assert.Equal(expected, statistics.ResourceTypeCompletionTimeMilliseconds);
        Assert.Equal(new ResourceCompletionTime("Patient", 50), statistics.FastestCompletionTimeMilliseconds);
        Assert.Equal(new ResourceCompletionTime("Condition,Observation", 300),
                     statistics.SlowestCompletionTimeMilliseconds);
    }

    // Without these included columns the report statistics read every report's rows, not just the one asked for.
    [Theory]
    [InlineData("IX_DataAcquisitionLogs_ReportTrackingId_IsDeleted", "QueryType")]
    [InlineData("IX_DataAcquisitionLogs_ReportTrackingId_IsDeleted", "QueryPhase")]
    public async Task Migrate_ReportStatisticsIndexes_IncludeTheColumnsTheQueriesRead(string indexName,
                                                                                    string columnName)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var includedColumns = await dbContext.Database
            .SqlQuery<string>(
                $"""
                 SELECT c.name AS [Value]
                 FROM sys.indexes i
                 JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                 JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                 WHERE i.name = {indexName} AND ic.is_included_column = 1
                 """)
            .ToListAsync();

        Assert.Contains(columnName, includedColumns);
    }

    [Fact]
    public async Task GetDataAcquisitionLogStatisticsByReportAsync_CountedAndUncountedLogs_SumsStoredAndCountsTheRest()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var reportTrackingId = Guid.NewGuid();
        var facilityId = $"StatFallback_{Guid.NewGuid():N}";
        var schedule = NewSchedule(reportTrackingId);

        var counted = NewStatisticsLog(schedule,
                                       facilityId,
                                       "patient-1",
                                       RequestStatus.Completed,
                                       resourceIds: ["Observation/1"]);
        var uncounted = NewStatisticsLog(schedule,
                                         facilityId,
                                         "patient-2",
                                         RequestStatus.Completed,
                                         resourceIds: ["Observation/2", "Condition/c1"]);
        var notCompleted = NewStatisticsLog(schedule,
                                            facilityId,
                                            "patient-3",
                                            RequestStatus.Pending,
                                            resourceIds: ["Observation/3"]);
        dbContext.DataAcquisitionLogs.AddRange(counted, uncounted, notCompleted);
        await dbContext.SaveChangesAsync();

        // Differs from the counted log's one resource id on purpose: stored counts are used where they exist.
        dbContext.DataAcquisitionLogResourceTypeCounts.Add(new DataAcquisitionLogResourceTypeCount
        {
            DataAcquisitionLogId = counted.Id,
            ResourceType = "Observation",
            Count = 5
        });
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();

        var statistics = await queries.GetDataAcquisitionLogStatisticsByReportAsync(reportTrackingId.ToString());

        var expected = new Dictionary<string, int>
        {
            ["Observation"] = 6,
            ["Condition"] = 1
        };
        Assert.Equal(expected, statistics.ResourceTypeCounts);
        Assert.Equal(7, statistics.TotalResourcesAcquired);
    }

    [Fact]
    public async Task GetDataAcquisitionLogStatisticsByReportAsync_ExecutionWindow_UsesCompletedNonDeletedLogsOnly()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var reportTrackingId = Guid.NewGuid();
        var otherReportTrackingId = Guid.NewGuid();
        var facilityId = $"StatWindow_{Guid.NewGuid():N}";
        var schedule = NewSchedule(reportTrackingId);
        var otherSchedule = NewSchedule(otherReportTrackingId);
        var early = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var late = new DateTime(2025, 1, 9, 10, 11, 12, DateTimeKind.Utc);
        var pendingFuture = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var deletedEarlier = new DateTime(2024, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        dbContext.DataAcquisitionLogs.AddRange(
            NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Completed,
                resourceIds: ["Observation/1"], executionDate: early),
            NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Completed,
                resourceIds: ["Condition/1"], executionDate: late),
            NewStatisticsLog(schedule, facilityId, "patient-2", RequestStatus.Completed,
                resourceIds: ["Encounter/1"]),
            NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Pending,
                resourceIds: ["Observation/pending"], executionDate: pendingFuture),
            NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Completed,
                isDeleted: true, resourceIds: ["Observation/deleted"], executionDate: deletedEarlier),
            NewStatisticsLog(otherSchedule, facilityId, "patient-1", RequestStatus.Completed,
                resourceIds: ["Observation/other"], executionDate: pendingFuture));
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();
        var statistics = await queries.GetDataAcquisitionLogStatisticsByReportAsync(reportTrackingId.ToString());

        Assert.Equal(early, statistics.EarliestExecutionDate);
        Assert.Equal(late, statistics.LatestExecutionDate);
        Assert.Equal(3, statistics.TotalResourcesAcquired);

        var emptyReportId = Guid.NewGuid();
        dbContext.DataAcquisitionLogs.Add(
            NewStatisticsLog(NewSchedule(emptyReportId), facilityId, "patient-9", RequestStatus.Pending,
                resourceIds: ["Observation/waiting"], executionDate: pendingFuture));
        await dbContext.SaveChangesAsync();

        var empty = await queries.GetDataAcquisitionLogStatisticsByReportAsync(emptyReportId.ToString());
        Assert.Null(empty.EarliestExecutionDate);
        Assert.Null(empty.LatestExecutionDate);
        Assert.Equal(0, empty.TotalResourcesAcquired);
    }

    [Fact]
    public async Task GetCompletedAcquisitionByReportAsync_UsesCompletedNonDeletedLogsAndUncountedIds()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var reportTrackingId = Guid.NewGuid();
        var otherReportTrackingId = Guid.NewGuid();
        var facilityId = $"CompletedAcq_{Guid.NewGuid():N}";
        var schedule = NewSchedule(reportTrackingId);
        var otherSchedule = NewSchedule(otherReportTrackingId);
        var early = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var late = new DateTime(2025, 1, 9, 10, 11, 12, DateTimeKind.Utc);
        var nullDate = (DateTime?)null;
        var pendingFuture = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var deletedEarlier = new DateTime(2024, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        var counted = NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Completed,
            resourceIds: ["Observation/stored-ignored"], executionDate: early);
        var uncounted = NewStatisticsLog(schedule, facilityId, "patient-2", RequestStatus.Completed,
            resourceIds: ["Observation/u1", "Condition/u2", ""], executionDate: late);
        var nullDateCounted = NewStatisticsLog(schedule, facilityId, "patient-3", RequestStatus.Completed,
            resourceIds: ["Observation/null-date"], executionDate: nullDate);
        dbContext.DataAcquisitionLogs.AddRange(
            counted,
            uncounted,
            nullDateCounted,
            NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Pending,
                resourceIds: ["Observation/pending"], executionDate: pendingFuture),
            NewStatisticsLog(schedule, facilityId, "patient-1", RequestStatus.Completed,
                isDeleted: true, resourceIds: ["Observation/deleted"], executionDate: deletedEarlier),
            NewStatisticsLog(otherSchedule, facilityId, "patient-1", RequestStatus.Completed,
                resourceIds: ["Observation/other"], executionDate: pendingFuture));
        await dbContext.SaveChangesAsync();

        dbContext.DataAcquisitionLogResourceTypeCounts.AddRange(
            new DataAcquisitionLogResourceTypeCount
            {
                DataAcquisitionLogId = counted.Id,
                ResourceType = "Observation",
                Count = 250_000
            },
            new DataAcquisitionLogResourceTypeCount
            {
                DataAcquisitionLogId = nullDateCounted.Id,
                ResourceType = "Encounter",
                Count = 4
            });
        await dbContext.SaveChangesAsync();

        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();
        var acquisition = await queries.GetCompletedAcquisitionByReportAsync(reportTrackingId.ToString());

        Assert.Equal(early, acquisition.EarliestExecutionDate);
        Assert.Equal(late, acquisition.LatestExecutionDate);
        // Stored counts win for logs that have them. The blank resource id is not counted.
        Assert.Equal(250_006, acquisition.TotalResourcesAcquired);

        var noLogs = await queries.GetCompletedAcquisitionByReportAsync(Guid.NewGuid().ToString());
        Assert.Null(noLogs.EarliestExecutionDate);
        Assert.Null(noLogs.LatestExecutionDate);
        Assert.Equal(0, noLogs.TotalResourcesAcquired);

        var onlyPendingId = Guid.NewGuid();
        dbContext.DataAcquisitionLogs.Add(
            NewStatisticsLog(NewSchedule(onlyPendingId), facilityId, "patient-9", RequestStatus.Pending,
                resourceIds: ["Observation/waiting"], executionDate: pendingFuture));
        await dbContext.SaveChangesAsync();

        var onlyPending = await queries.GetCompletedAcquisitionByReportAsync(onlyPendingId.ToString());
        Assert.Null(onlyPending.EarliestExecutionDate);
        Assert.Null(onlyPending.LatestExecutionDate);
        Assert.Equal(0, onlyPending.TotalResourcesAcquired);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            queries.GetCompletedAcquisitionByReportAsync("not-a-guid"));
    }

    private static ScheduledReportEntity NewSchedule(Guid reportTrackingId)
    {
        return new ScheduledReportEntity
        {
            ReportTrackingId = reportTrackingId,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        };
    }

    private static DataAcquisitionLog NewStatisticsLog(ScheduledReportEntity schedule,
                                                       string facilityId,
                                                       string? patientId,
                                                       RequestStatus? status,
                                                       QueryPhase? queryPhase = null,
                                                       FhirQueryType? queryType = null,
                                                       int? retryAttempts = null,
                                                       long? completionTimeMilliseconds = null,
                                                       bool isDeleted = false,
                                                       string[]? resourceIds = null,
                                                       Hl7.Fhir.Model.ResourceType[][]? queryResourceTypes = null,
                                                       DateTime? executionDate = null)
    {
        var fhirQueries = (queryResourceTypes ?? [])
            .Select(types => new FhirQuery
            {
                FacilityId = facilityId,
                FhirQueryResourceTypes = types
                    .Select(type => new FhirQueryResourceType { ResourceType = type })
                    .ToList()
            })
            .ToList();

        return new DataAcquisitionLog
        {
            FacilityId = facilityId,
            PatientId = patientId,
            Status = status,
            QueryPhase = queryPhase,
            QueryType = queryType,
            RetryAttempts = retryAttempts,
            CompletionTimeMilliseconds = completionTimeMilliseconds,
            ExecutionDate = executionDate,
            IsDeleted = isDeleted,
            ReportTrackingId = schedule.ReportTrackingId,
            CorrelationId = Guid.NewGuid().ToString(),
            TraceId = Guid.NewGuid().ToString(),
            FhirVersion = "test",
            TailSent = true,
            ScheduledReportEntity = schedule,
            ResourceIds = (resourceIds ?? [])
                .Select(id => new DataAcquisitionLogResourceId { ResourceId = id })
                .ToList(),
            FhirQueries = fhirQueries
        };
    }
}

