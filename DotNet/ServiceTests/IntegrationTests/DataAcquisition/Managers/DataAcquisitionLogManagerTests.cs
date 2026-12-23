using LantanaGroup.Link.Shared.Application.Extensions;
using DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.QueryLog;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Requests;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Domain;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Models.Enums;
using Medallion.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using LantanaGroup.Link.Shared.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using FhirQueryType = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.FhirQueryType;
using QueryPhase = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.QueryPhase;
using RequestStatus = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.RequestStatus;
using ResourceType = Hl7.Fhir.Model.ResourceType;
using ScheduledFrequency = LantanaGroup.Link.Shared.Application.Models.Frequency;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Managers;

[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class DataAcquisitionLogManagerTests
{
    private readonly DataAcquisitionIntegrationTestFixture _fixture;

    public DataAcquisitionLogManagerTests(DataAcquisitionIntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private IDataAcquisitionLogManager CreateManager(IServiceScope scope)
    {
        var logger = new Mock<ILogger<DataAcquisitionLogManager>>().Object;
        var database = scope.ServiceProvider.GetRequiredService<IDatabase>();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();
        var semaphoreProvider = CreateSemaphoreProviderMock();
        return new DataAcquisitionLogManager(logger, database, dbContext, queries, semaphoreProvider,
            scope.ServiceProvider.GetRequiredService<LantanaGroup.Link.DataAcquisition.Domain.Application.Services.IAcquisitionStatusPublisher>());
    }

    private static IDistributedSemaphoreProvider CreateSemaphoreProviderMock()
    {
        var handle = new Mock<IDistributedSynchronizationHandle>();
        var semaphore = new Mock<IDistributedSemaphore>();
        var provider = new Mock<IDistributedSemaphoreProvider>();

        semaphore
            .Setup(s => s.TryAcquireAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<IDistributedSynchronizationHandle?>(handle.Object));
        provider
            .Setup(p => p.CreateSemaphore(It.IsAny<string>(), It.IsAny<int>()))
            .Returns(semaphore.Object);

        return provider.Object;
    }

    [Fact]
    public async Task CreateAsync_ValidModel_ReturnsLogModel()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();


        var manager = CreateManager(scope);
        var queries = _fixture.ServiceProvider.CreateScope().ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();
        var reportTrackingId = Guid.NewGuid();
        dbContext.ScheduledReports.Add(new ScheduledReportEntity
        {
            ReportTrackingId = reportTrackingId,
            Frequency = ScheduledFrequency.Adhoc,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var createModel = new CreateDataAcquisitionLogModel
        {
            FacilityId = "TestFacility",
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId.ToString(),
            QueryPhase = QueryPhase.Initial,
            QueryType = FhirQueryType.Read,
            Status = RequestStatus.Pending,
            Priority = AcquisitionPriority.Normal,
            FhirQuery = new List<CreateFhirQueryModel>()
            {
                new CreateFhirQueryModel
                {
                    FacilityId = "TestFacility",
                    IsReference = false,
                    Paged = 25,
                    QueryType = FhirQueryType.Read,
                    QueryParameters = new List<string>() { "Test "},
                    ResourceTypes = new List<ResourceType>() { ResourceType.Patient },
                    MeasureId = "TestMeasureId",
                    ResourceReferenceTypes = new List<CreateResourceReferenceTypeModel>()
                    {
                        new CreateResourceReferenceTypeModel
                        {
                            FacilityId = "TestFacility",
                            QueryPhase = QueryPhase.Initial,
                            ResourceType = "Patient",
                            CreateDate = DateTime.UtcNow,
                            ModifyDate = DateTime.UtcNow,
                        }
                    }
                }
            }
        };

        // Act
        var result = await manager.CreateAsync(createModel);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("TestFacility", result.FacilityId);
        Assert.Equal(RequestStatus.Pending, result.Status);
        Assert.Equal(result.Id, result.FhirQuery.First().DataAcquisitionLogId);

        var log = await queries.GetAsync(result.Id);

        Assert.NotNull(log);
        Assert.Equal(result.Id, log.Id);
        Assert.Equal(result.Id, log.Id);
        Assert.NotEmpty(log.FhirQuery);
    }

    [Fact]
    public async Task UpdateAsync_ValidUpdate_PersistsUpdatedFields()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();


        var log = new DataAcquisitionLog
        {
            FacilityId = "TestFacility",
            Status = RequestStatus.Pending,
            CorrelationId = Guid.NewGuid().ToString(),
            ScheduledReportEntity = new ScheduledReportEntity { ReportTrackingId = Guid.NewGuid(), StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow }
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);
        var updateModel = new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            Status = RequestStatus.Completed,
            CompletionDate = DateTime.UtcNow,
            CompletionTimeMilliseconds = 1000
        };

        // Act
        await manager.UpdateAsync(updateModel);

        // Assert
        var updated = await dbContext.DataAcquisitionLogs.AsNoTracking().FirstAsync(x => x.Id == log.Id);
        Assert.Equal(RequestStatus.Completed, updated.Status);
        Assert.NotNull(updated.CompletionDate);
    }

    [Fact]
    public async Task UpdateStatusBatchAsync_ToCompleted_SetsCompletionDate()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var log = new DataAcquisitionLog
        {
            FacilityId = $"TestFacility_{Guid.NewGuid():N}",
            Status = RequestStatus.Processing,
            CompletionDate = null
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var beforeUpdate = DateTime.UtcNow.AddSeconds(-1);
        var manager = CreateManager(scope);

        var updated = await manager.UpdateStatusBatchAsync([log.Id], RequestStatus.Completed, incrementRetry: false);

        Assert.Equal(1, updated);

        await dbContext.Entry(log).ReloadAsync();
        Assert.Equal(RequestStatus.Completed, log.Status);
        Assert.NotNull(log.CompletionDate);
        Assert.True(log.CompletionDate >= beforeUpdate, $"CompletionDate {log.CompletionDate} should be >= {beforeUpdate}");
    }

    [Fact]
    public async Task UpdateAsync_NoExistingLog_ThrowsNotFound()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var manager = CreateManager(scope);
        // Negative id is guaranteed absent: SQL Server identity values are always positive,
        // so this stays "not found" regardless of how many logs prior tests left in the shared DB.
        var updateModel = new UpdateDataAcquisitionLogModel
        {
            Id = -1,
            Status = RequestStatus.Completed
        };

        // Act & Assert
        await Assert.ThrowsAsync<DataAcquisitionLogNotFoundException>(() => manager.UpdateAsync(updateModel));
    }

    [Fact]
    public async Task UpdateAsync_ResourceIdWriteFails_LeavesTheStatusUnchanged()
    {
        // The status write is what opens the tail gate, and TryCompleteTailAsync builds the
        // ResourcesAcquired cache keys from DataAcquisitionLogResourceIds. Written after the status,
        // the status becomes visible while the ids are not yet there, and a sibling completing in that
        // window produces a tail that advertises every resource type except this log's -- losing a
        // whole type for the patient with nothing logged anywhere. A failed id write leaving the status
        // untouched is the observable proof that the ids are written first.
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var log = new DataAcquisitionLog
        {
            FacilityId = $"TestFacility_{Guid.NewGuid():N}",
            CorrelationId = Guid.NewGuid().ToString(),
            QueryPhase = QueryPhase.Supplemental,
            SiblingCount = 2,
            Status = RequestStatus.Processing
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // ResourceId is nvarchar(512), so this insert is rejected by the database rather than by EF.
        var updateModel = new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            Status = RequestStatus.Completed,
            CompletionDate = DateTime.UtcNow,
            ResourceAcquiredIds = ["Observation/" + new string('x', 600)]
        };

        await Assert.ThrowsAnyAsync<Exception>(() => manager.UpdateAsync(updateModel));

        // A fresh context, because the failed attempt leaves the tracked entity holding the status it
        // tried to write.
        using var verifyScope = _fixture.ServiceProvider.CreateScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var persisted = await verifyContext.DataAcquisitionLogs
            .AsNoTracking()
            .FirstAsync(l => l.Id == log.Id);

        Assert.Equal(RequestStatus.Processing, persisted.Status);
        Assert.Empty(await verifyContext.DataAcquisitionLogResourceIds
            .AsNoTracking()
            .Where(r => r.DataAcquisitionLogId == log.Id)
            .ToListAsync());
    }

    [Fact]
    public async Task UpdateAsync_TerminalStatusAndResourceIds_PersistsBoth()
    {
        // The happy path of the same rule: once the status is terminal, the ids the tail will read are
        // already there.
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var log = new DataAcquisitionLog
        {
            FacilityId = $"TestFacility_{Guid.NewGuid():N}",
            CorrelationId = Guid.NewGuid().ToString(),
            QueryPhase = QueryPhase.Supplemental,
            SiblingCount = 2,
            Status = RequestStatus.Processing
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            Status = RequestStatus.Completed,
            CompletionDate = DateTime.UtcNow,
            ResourceAcquiredIds = ["Observation/obs-1", "Observation/obs-2"]
        });

        using var verifyScope = _fixture.ServiceProvider.CreateScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var persisted = await verifyContext.DataAcquisitionLogs
            .AsNoTracking()
            .FirstAsync(l => l.Id == log.Id);

        var ids = await verifyContext.DataAcquisitionLogResourceIds
            .AsNoTracking()
            .Where(r => r.DataAcquisitionLogId == log.Id)
            .Select(r => r.ResourceId)
            .ToListAsync();

        Assert.Equal(RequestStatus.Completed, persisted.Status);
        Assert.Equal(["Observation/obs-1", "Observation/obs-2"], ids.Order());
    }

    [Fact]
    public async Task DeleteAsync_ValidId_DeletesLog()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();


        var log = new DataAcquisitionLog
        {
            FacilityId = "TestFacility",
            Status = RequestStatus.Pending
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        await manager.DeleteAsync(log.Id);

        // Assert
        var deletedLog = await dbContext.DataAcquisitionLogs.FindAsync(log.Id);
        Assert.Null(deletedLog);
    }

    [Fact]
    public async Task UpdateAsync_WithResourceIds_StoresCountPerResourceType()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var log = await AddPendingLogAsync(dbContext);
        var manager = CreateManager(scope);

        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            Status = RequestStatus.Completed,
            ResourceAcquiredIds = ["Observation/1", "Observation/2", "Condition/c1", ""]
        });

        var expected = new Dictionary<string, int>
        {
            ["Observation"] = 2,
            ["Condition"] = 1
        };
        Assert.Equal(expected, await GetResourceTypeCountsAsync(dbContext, log.Id));
    }

    [Fact]
    public async Task UpdateAsync_ResourceIdsSavedAgain_ReplacesTheCounts()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var log = await AddPendingLogAsync(dbContext);
        var manager = CreateManager(scope);

        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            ResourceAcquiredIds = ["Observation/1", "Condition/c1"]
        });
        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            ResourceAcquiredIds = ["Observation/1", "Observation/2", "Observation/3"]
        });

        Assert.Equal(new Dictionary<string, int> { ["Observation"] = 3 },
                     await GetResourceTypeCountsAsync(dbContext, log.Id));
    }

    [Fact]
    public async Task UpdateAsync_NoResourceIds_KeepsExistingCounts()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var log = await AddPendingLogAsync(dbContext);
        var manager = CreateManager(scope);

        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            ResourceAcquiredIds = ["Encounter/e1"]
        });
        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            Status = RequestStatus.Completed
        });

        Assert.Equal(new Dictionary<string, int> { ["Encounter"] = 1 },
                     await GetResourceTypeCountsAsync(dbContext, log.Id));
    }

    [Fact]
    public async Task DeleteAsync_LogWithResourceTypeCounts_DeletesTheCounts()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var log = await AddPendingLogAsync(dbContext);
        var manager = CreateManager(scope);

        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            ResourceAcquiredIds = ["Encounter/e1"]
        });
        await manager.DeleteAsync(log.Id);

        Assert.Empty(await GetResourceTypeCountsAsync(dbContext, log.Id));
    }

    [Fact]
    public async Task UpdateTailFlagForFacilityCorrelationIdReportTrackingId_ValidIds_UpdatesFlags()
    {
        // Arrange
        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"TestFacility_{tag}";
        var correlationId = $"TestCorr_{tag}";
        var reportTrackingId = Guid.NewGuid();

        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        dbContext.ScheduledReports.Add(new ScheduledReportEntity
        {
            ReportTrackingId = reportTrackingId,
            Frequency = ScheduledFrequency.Adhoc,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        });


        var log1 = new DataAcquisitionLog
        {
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            TailSent = false
        };
        var log2 = new DataAcquisitionLog
        {
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            TailSent = false
        };
        dbContext.DataAcquisitionLogs.AddRange(log1, log2);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);
        var logIds = new List<long> { log1.Id, log2.Id };

        // Act
        await manager.UpdateTailFlagForFacilityCorrelationIdReportTrackingId(logIds, facilityId, correlationId, reportTrackingId.ToString());

        // Assert
        using var assertScope = _fixture.ServiceProvider.CreateScope();
        var assertDbContext = assertScope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var updatedLog1 = await assertDbContext.DataAcquisitionLogs.FindAsync(log1.Id);
        var updatedLog2 = await assertDbContext.DataAcquisitionLogs.FindAsync(log2.Id);

        Assert.NotNull(updatedLog1);
        Assert.NotNull(updatedLog2);
        Assert.True(updatedLog1.TailSent);
        Assert.True(updatedLog2.TailSent);
    }

    [Fact]
    public async Task UpdateTailFlagForFacilityCorrelationIdReportTrackingId_NoLog_ThrowsNotFound()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var manager = CreateManager(scope);
        // Negative id is guaranteed absent: SQL Server identity values are always positive,
        // so this stays "not found" regardless of how many logs prior tests left in the shared DB.
        var logIds = new List<long> { -1 };

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(() => manager.UpdateTailFlagForFacilityCorrelationIdReportTrackingId(logIds, "TestFacility", "TestCorr", Guid.NewGuid().ToString()));
    }

    // ==================== CancelBulkAsync Tests ====================

    [Fact]
    public async Task CancelBulkAsync_EligibleLogs_CancelsAndReturnsCount()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"TestFacility_{Guid.NewGuid():N}";

        var log1 = new DataAcquisitionLog
        {
            FacilityId = facilityId,
            Status = RequestStatus.Pending,
            CreateDate = DateTime.UtcNow.AddHours(-48)
        };
        var log2 = new DataAcquisitionLog
        {
            FacilityId = facilityId,
            Status = RequestStatus.Failed,
            CreateDate = DateTime.UtcNow.AddHours(-48)
        };
        dbContext.DataAcquisitionLogs.AddRange(log1, log2);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var result = await manager.CancelBulkAsync(new List<long> { log1.Id, log2.Id }, 24);

        // Assert
        Assert.Equal(2, result);

        await dbContext.Entry(log1).ReloadAsync();
        await dbContext.Entry(log2).ReloadAsync();
        Assert.Equal(RequestStatus.Cancelled, log1.Status);
        Assert.Equal(RequestStatus.Cancelled, log2.Status);
    }

    [Fact]
    public async Task CancelBulkAsync_TerminalStatuses_NotCancelled()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";

        var seeded = new[]
        {
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Completed, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.MaxRetriesReached, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Skipped, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Cancelled, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.ConfigurationMissing, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.NotReportable, CreateDate = DateTime.UtcNow.AddHours(-48) }
        };
        dbContext.DataAcquisitionLogs.AddRange(seeded);
        await dbContext.SaveChangesAsync();

        var ids = seeded.Select(l => l.Id).ToList();
        var manager = CreateManager(scope);

        // Act
        var result = await manager.CancelBulkAsync(ids, 24);

        // Assert
        Assert.Equal(0, result);
    }

    [Fact]
    public async Task CancelBulkAsync_LogTooRecent_NotCancelled()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var log = new DataAcquisitionLog
        {
            FacilityId = $"TestFacility_{Guid.NewGuid():N}",
            Status = RequestStatus.Pending,
            CreateDate = DateTime.UtcNow.AddHours(-1)
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var result = await manager.CancelBulkAsync(new List<long> { log.Id }, 24);

        // Assert
        Assert.Equal(0, result);
        await dbContext.Entry(log).ReloadAsync();
        Assert.Equal(RequestStatus.Pending, log.Status);
    }

    [Fact]
    public async Task CancelBulkAsync_MinAgeZero_CancelsRecentLogs()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var log = new DataAcquisitionLog
        {
            FacilityId = $"TestFacility_{Guid.NewGuid():N}",
            Status = RequestStatus.Pending,
            CreateDate = DateTime.UtcNow
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var result = await manager.CancelBulkAsync(new List<long> { log.Id }, 0);

        // Assert
        Assert.Equal(1, result);
        await dbContext.Entry(log).ReloadAsync();
        Assert.Equal(RequestStatus.Cancelled, log.Status);
    }

    [Fact]
    public async Task CancelBulkAsync_NonExistingIds_ReturnsZero()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();

        var manager = CreateManager(scope);

        // Act
        var result = await manager.CancelBulkAsync(new List<long> { -9999, -8888 }, 24);

        // Assert
        Assert.Equal(0, result);
    }

    [Fact]
    public async Task CancelBulkAsync_SetsModifyDate()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var log = new DataAcquisitionLog
        {
            FacilityId = $"TestFacility_{Guid.NewGuid():N}",
            Status = RequestStatus.Pending,
            CreateDate = DateTime.UtcNow.AddHours(-48),
            ModifyDate = null
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var beforeCancel = DateTime.UtcNow.AddSeconds(-1);
        var manager = CreateManager(scope);

        // Act
        await manager.CancelBulkAsync(new List<long> { log.Id }, 24);

        // Assert
        await dbContext.Entry(log).ReloadAsync();
        Assert.NotNull(log.ModifyDate);
        Assert.True(log.ModifyDate >= beforeCancel, $"ModifyDate {log.ModifyDate} should be >= {beforeCancel}");
    }

    [Fact]
    public async Task CancelBulkAsync_MixedEligibility_OnlyCancelsEligible()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";

        var eligible = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var completed = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Completed, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var recent = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-1) };
        dbContext.DataAcquisitionLogs.AddRange(eligible, completed, recent);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var result = await manager.CancelBulkAsync(
            new List<long> { eligible.Id, completed.Id, recent.Id }, 24);

        // Assert
        Assert.Equal(1, result);
        await dbContext.Entry(eligible).ReloadAsync();
        await dbContext.Entry(completed).ReloadAsync();
        await dbContext.Entry(recent).ReloadAsync();
        Assert.Equal(RequestStatus.Cancelled, eligible.Status);
        Assert.Equal(RequestStatus.Completed, completed.Status);
        Assert.Equal(RequestStatus.Pending, recent.Status);
    }

    [Fact]
    public async Task CancelBulkAsync_EmptyIds_ReturnsZero()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();

        var manager = CreateManager(scope);

        // Act
        var result = await manager.CancelBulkAsync(new List<long>(), 24);

        // Assert
        Assert.Equal(0, result);
    }

    // ==================== CancelByFilterAsync Tests ====================

    [Fact]
    public async Task CancelByFilterAsync_ByFacilityId_CancelsOnlyMatchingFacility()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var targetFacilityId = $"FacilityA_{tag}";
        var otherFacilityId = $"FacilityB_{tag}";

        var targetLog = new DataAcquisitionLog { FacilityId = targetFacilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var otherLog = new DataAcquisitionLog { FacilityId = otherFacilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        dbContext.DataAcquisitionLogs.AddRange(targetLog, otherLog);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);
        var filter = new SearchDataAcquisitionLogRequest { FacilityId = targetFacilityId };

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(filter, 24);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
        await dbContext.Entry(otherLog).ReloadAsync();
        Assert.Equal(RequestStatus.Pending, otherLog.Status);
    }

    [Fact]
    public async Task CancelByFilterAsync_ByPatientId_CancelsMatchingLogs()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"F1_{tag}";
        var matchPatientId = $"P123_{tag}";
        var noMatchPatientId = $"P456_{tag}";

        var match = new DataAcquisitionLog { FacilityId = facilityId, PatientId = matchPatientId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var noMatch = new DataAcquisitionLog { FacilityId = facilityId, PatientId = noMatchPatientId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        dbContext.DataAcquisitionLogs.AddRange(match, noMatch);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId, PatientId = matchPatientId }, 24);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
        await dbContext.Entry(noMatch).ReloadAsync();
        Assert.Equal(RequestStatus.Pending, noMatch.Status);
    }

    [Fact]
    public async Task CancelByFilterAsync_ByReportTrackingId_CancelsMatchingLogs()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";
        var matchReportTrackingId = Guid.NewGuid();
        var noMatchReportTrackingId = Guid.NewGuid();
        dbContext.ScheduledReports.AddRange(
            new ScheduledReportEntity
            {
                ReportTrackingId = matchReportTrackingId,
                Frequency = ScheduledFrequency.Adhoc,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = DateTime.UtcNow
            },
            new ScheduledReportEntity
            {
                ReportTrackingId = noMatchReportTrackingId,
                Frequency = ScheduledFrequency.Adhoc,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = DateTime.UtcNow
            });
        var match = new DataAcquisitionLog { FacilityId = facilityId, ReportTrackingId = matchReportTrackingId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var noMatch = new DataAcquisitionLog { FacilityId = facilityId, ReportTrackingId = noMatchReportTrackingId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        dbContext.DataAcquisitionLogs.AddRange(match, noMatch);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { ReportTrackingId = matchReportTrackingId.ToString() }, 24);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public async Task CancelByFilterAsync_ByQueryPhase_CancelsMatchingLogs()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";
        var initial = new DataAcquisitionLog { FacilityId = facilityId, QueryPhase = QueryPhase.Initial, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var supplemental = new DataAcquisitionLog { FacilityId = facilityId, QueryPhase = QueryPhase.Supplemental, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        dbContext.DataAcquisitionLogs.AddRange(initial, supplemental);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId, QueryPhase = QueryPhase.Initial }, 24);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
        await dbContext.Entry(supplemental).ReloadAsync();
        Assert.Equal(RequestStatus.Pending, supplemental.Status);
    }

    [Fact]
    public async Task CancelByFilterAsync_NoMatchingLogs_ReturnsZeros()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = $"NonExistent_{Guid.NewGuid():N}" }, 24);

        // Assert
        Assert.Equal(0, requested);
        Assert.Equal(0, cancelled);
    }

    [Fact]
    public async Task CancelByFilterAsync_AllTerminal_RequestedButNoneCancelled()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";

        dbContext.DataAcquisitionLogs.AddRange(
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Completed, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Cancelled, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.ConfigurationMissing, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.NotReportable, CreateDate = DateTime.UtcNow.AddHours(-48) }
        );
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId }, 24);

        // Assert
        Assert.Equal(4, requested);
        Assert.Equal(0, cancelled);
    }

    [Fact]
    public async Task CancelByFilterAsync_MixedEligibility_ReturnsCorrectCounts()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";

        dbContext.DataAcquisitionLogs.AddRange(
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Failed, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Completed, CreateDate = DateTime.UtcNow.AddHours(-48) },
            new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-1) }
        );
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId }, 24);

        // Assert
        Assert.Equal(4, requested);
        Assert.Equal(2, cancelled);
    }

    [Fact]
    public async Task CancelByFilterAsync_ExcludesDeletedByDefault()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";

        var deleted = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48), IsDeleted = true };
        var active = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48), IsDeleted = false };
        dbContext.DataAcquisitionLogs.AddRange(deleted, active);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId, IncludeDeleted = false }, 24);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public async Task CancelByFilterAsync_IncludesDeletedWhenRequested()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";

        var deleted = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48), IsDeleted = true };
        var active = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48), IsDeleted = false };
        dbContext.DataAcquisitionLogs.AddRange(deleted, active);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId, IncludeDeleted = true }, 24);

        // Assert
        Assert.Equal(2, requested);
        Assert.Equal(2, cancelled);
    }

    [Fact]
    public async Task CancelByFilterAsync_CreatedBeforeFilter_OnlyCancelsOlderLogs()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";
        var cutoff = DateTime.UtcNow.AddDays(-3);
        var oldLog = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddDays(-5) };
        var newLog = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddDays(-1) };
        dbContext.DataAcquisitionLogs.AddRange(oldLog, newLog);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId, CreatedBefore = cutoff }, 0);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public async Task CancelByFilterAsync_SetsModifyDate()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var facilityId = $"F1_{Guid.NewGuid():N}";
        var log = new DataAcquisitionLog
        {
            FacilityId = facilityId,
            Status = RequestStatus.Pending,
            CreateDate = DateTime.UtcNow.AddHours(-48),
            ModifyDate = null
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        var beforeCancel = DateTime.UtcNow.AddSeconds(-1);
        var manager = CreateManager(scope);

        // Act
        await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facilityId }, 24);

        // Assert
        await dbContext.Entry(log).ReloadAsync();
        Assert.Equal(RequestStatus.Cancelled, log.Status);
        Assert.NotNull(log.ModifyDate);
        Assert.True(log.ModifyDate >= beforeCancel, $"ModifyDate {log.ModifyDate} should be >= {beforeCancel}");
    }

    [Fact]
    public async Task CancelByFilterAsync_MultipleFilters_AppliesAll()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var tag = Guid.NewGuid().ToString("N");
        var facility1 = $"F1_{tag}";
        var facility2 = $"F2_{tag}";
        var patient1 = $"P1_{tag}";
        var patient2 = $"P2_{tag}";

        // Only the log matching both FacilityId AND PatientId should be included
        var match = new DataAcquisitionLog { FacilityId = facility1, PatientId = patient1, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var wrongPatient = new DataAcquisitionLog { FacilityId = facility1, PatientId = patient2, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        var wrongFacility = new DataAcquisitionLog { FacilityId = facility2, PatientId = patient1, Status = RequestStatus.Pending, CreateDate = DateTime.UtcNow.AddHours(-48) };
        dbContext.DataAcquisitionLogs.AddRange(match, wrongPatient, wrongFacility);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var (requested, cancelled) = await manager.CancelByFilterAsync(
            new SearchDataAcquisitionLogRequest { FacilityId = facility1, PatientId = patient1 }, 24);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
    }

    // ==================== GetPendingRequests Tests ====================

    [Fact]
    public async Task GetPendingRequests_ReturnsPendingLogs()
    {
        // Arrange
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var queries = scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>();


        var pendingLog = new DataAcquisitionLog
        {
            FacilityId = "TestFacility",
            Status = RequestStatus.Pending,
            ExecutionDate = DateTime.UtcNow.AddDays(-1),
            Priority = AcquisitionPriority.Normal
        };
        var completedLog = new DataAcquisitionLog
        {
            FacilityId = "TestFacility",
            Status = RequestStatus.Completed,
            ExecutionDate = DateTime.UtcNow.AddDays(-1)
        };
        dbContext.DataAcquisitionLogs.AddRange(pendingLog, completedLog);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        // Act
        var result = await queries.SearchAsync(new SearchDataAcquisitionLogRequest
        {
            RequestStatuses = [RequestStatus.Pending, RequestStatus.Failed]
        });

        // Assert
        Assert.True(result.Records.Any());
        foreach (var rec in result.Records)
        {
            if (rec.Status != RequestStatus.Pending && rec.Status != RequestStatus.Failed)
                Assert.Fail("Search results should only have Pending and Failed statuses");
        }
    }

    [Fact]
    public async Task SetMaxRetriesReachedWithNoteBatchAsync_SetsStatusAndWritesNote()
    {
        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"TestFacility_{tag}";
        const string expectedNote = "FhirQueryConfiguration not found for this facility.";

        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var log1 = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Pending };
        var log2 = new DataAcquisitionLog { FacilityId = facilityId, Status = RequestStatus.Failed, RetryAttempts = 2 };
        dbContext.DataAcquisitionLogs.AddRange(log1, log2);
        await dbContext.SaveChangesAsync();

        var manager = CreateManager(scope);

        var updated = await manager.SetMaxRetriesReachedWithNoteBatchAsync(
            new[] { log1.Id, log2.Id },
            expectedNote);

        Assert.Equal(2, updated);

        using var assertScope = _fixture.ServiceProvider.CreateScope();
        var assertDb = assertScope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();

        var updatedLog1 = await assertDb.DataAcquisitionLogs.FindAsync(log1.Id);
        var updatedLog2 = await assertDb.DataAcquisitionLogs.FindAsync(log2.Id);
        Assert.Equal(RequestStatus.MaxRetriesReached, updatedLog1.Status);
        Assert.Equal(RequestStatus.MaxRetriesReached, updatedLog2.Status);

        var notes = await assertDb.DataAcquisitionLogNotes
            .Where(n => n.DataAcquisitionLogId == log1.Id || n.DataAcquisitionLogId == log2.Id)
            .ToListAsync();
        Assert.Equal(2, notes.Count);
        Assert.All(notes, n => Assert.Equal(expectedNote, n.Note));
    }

    [Fact]
    public async Task SetMaxRetriesReachedWithNoteBatchAsync_NoMatchingIds_ReturnsZeroAndWritesNoNotes()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var manager = CreateManager(scope);

        var updated = await manager.SetMaxRetriesReachedWithNoteBatchAsync(
            new[] { -1L, -2L },
            "should not be written");

        Assert.Equal(0, updated);

        using var assertScope = _fixture.ServiceProvider.CreateScope();
        var assertDb = assertScope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var orphanNotes = await assertDb.DataAcquisitionLogNotes
            .Where(n => n.DataAcquisitionLogId == -1 || n.DataAcquisitionLogId == -2)
            .ToListAsync();
        Assert.Empty(orphanNotes);
    }

    [Fact]
    public async Task TryCompleteTailAsync_WhenGroupComplete_ClaimsWithoutSettingTailSent()
    {
        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"TailClaimFac_{tag}";
        var correlationId = $"TailClaimCorr_{tag}";

        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var logs = await SeedCompleteTailGroupAsync(dbContext, facilityId, correlationId);

        var manager = CreateManager(scope);
        var result = await manager.TryCompleteTailAsync(logs[0].Id);

        Assert.NotNull(result);
        Assert.Equal(facilityId, result.FacilityId);
        Assert.Equal(correlationId, result.CorrelationId);

        await dbContext.Entry(logs[0]).ReloadAsync();
        await dbContext.Entry(logs[1]).ReloadAsync();
        Assert.False(logs[0].TailSent);
        Assert.False(logs[1].TailSent);
        Assert.NotNull(logs[0].TailClaimedAt);
        Assert.NotNull(logs[1].TailClaimedAt);
    }

    [Fact]
    public async Task TryCompleteTailAsync_LogFailedPartway_AnnouncesTheTypeItAcquired()
    {
        var tag = Guid.NewGuid().ToString("N");
        var correlationId = $"TailPartialCorr_{tag}";

        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var logs = await SeedCompleteTailGroupAsync(dbContext, $"TailPartialFac_{tag}", correlationId);

        var manager = CreateManager(scope);
        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = logs[1].Id,
            Status = RequestStatus.MaxRetriesReached,
            CompletionDate = DateTime.UtcNow,
            ResourceAcquiredIds = ["Medication/med-1"]
        });
        var result = await manager.TryCompleteTailAsync(logs[1].Id);

        Assert.NotNull(result);
        Assert.Contains($"{correlationId}:Medication", result.ResourcesAcquired.CacheKeys);
    }

    [Fact]
    public async Task TryCompleteTailAsync_WhenClaimIsFresh_ReturnsNull()
    {
        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"TailClaimFac_{tag}";
        var correlationId = $"TailClaimCorr_{tag}";

        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var logs = await SeedCompleteTailGroupAsync(dbContext, facilityId, correlationId, DateTime.UtcNow);

        var manager = CreateManager(scope);
        var result = await manager.TryCompleteTailAsync(logs[0].Id);

        Assert.Null(result);

        await dbContext.Entry(logs[0]).ReloadAsync();
        Assert.False(logs[0].TailSent);
    }

    [Theory]
    [InlineData(RequestStatus.MaxRetriesReached)]
    [InlineData(RequestStatus.ConfigurationMissing)]
    [InlineData(RequestStatus.Cancelled)]
    [InlineData(RequestStatus.AccessDenied)]
    public async Task TryCompleteTailAsync_ReturnsFailedLogIdsAndStableOccurrenceAcrossRecovery(RequestStatus failedStatus)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var facility = $"Failure_{Guid.NewGuid():N}";
        var correlation = Guid.NewGuid().ToString();
        var logs = await SeedCompleteTailGroupAsync(db, facility, correlation);
        logs[0].Status = failedStatus;
        // A prior retry's completion time must not replace the later terminal status time.
        logs[0].CompletionDate = logs[0].ModifyDate!.Value.AddMinutes(-1);
        logs[0].CompletionTimeMilliseconds = 12;
        logs[1].CompletionTimeMilliseconds = 30;
        await db.SaveChangesAsync();
        var occurredAt = logs.Max(l => l.ModifyDate!.Value);
        var manager = CreateManager(scope);

        var first = await manager.TryCompleteTailAsync(logs[0].Id);
        Assert.NotNull(first);
        Assert.False(first.IsSuccess);
        Assert.Equal(new[] { logs[0].Id }, first.FailedLogIds);
        Assert.Equal(42L, first.ProcessingTime);
        Assert.Equal(new DateTimeOffset(DateTime.SpecifyKind(occurredAt, DateTimeKind.Utc)), first.Timestamp);

        await manager.RevertTailSentAsync(facility, correlation, QueryPhase.Initial);
        var recovered = await manager.TryCompleteTailAsync(logs[1].Id);
        Assert.NotNull(recovered);
        Assert.Equal(first.Timestamp, recovered.Timestamp);
        Assert.Equal(first.ProcessingTime, recovered.ProcessingTime);
        Assert.Equal(first.FailedLogIds, recovered.FailedLogIds);
    }

    [Theory]
    [InlineData("bulk", false)]
    [InlineData("filter", false)]
    [InlineData("atomic", false)]
    [InlineData("batch", false)]
    [InlineData("terminal", false)]
    [InlineData("bulk", true)]
    public async Task FinalTerminalTransition_ReportsPreviouslyFailedReferenceWithoutWaitingForRecovery(string path, bool failSend)
    {
        _fixture.StatusProducerMock.Reset();
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var facility = $"ReferenceFailure_{Guid.NewGuid():N}";
        var correlation = Guid.NewGuid().ToString();
        var reportId = Guid.NewGuid();
        db.ScheduledReports.Add(new ScheduledReportEntity
        {
            ReportTrackingId = reportId, StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow
        });
        var logs = await SeedCompleteTailGroupAsync(db, facility, correlation);
        logs[0].Status = RequestStatus.MaxRetriesReached;
        logs[0].ReferenceResourceType = "Location";
        logs[1].Status = RequestStatus.Pending;
        foreach (var log in logs) log.ReportTrackingId = reportId;
        await db.SaveChangesAsync();
        var manager = CreateManager(scope);
        // The reference worker cannot complete the phase while its dependent sibling is still active.
        Assert.Null(await manager.TryCompleteTailAsync(logs[0].Id));
        if (failSend)
            _fixture.StatusProducerMock.Setup(p => p.ProduceAsync(It.IsAny<string>(),
                    It.IsAny<Message<ReportStatusUpdatedKey, ReportStatusUpdatedValue>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("broker unavailable"));

        switch (path)
        {
            case "bulk": await manager.CancelBulkAsync([logs[1].Id], 0); break;
            case "filter": await manager.CancelByFilterAsync(new SearchDataAcquisitionLogRequest { FacilityId = facility }, 0); break;
            case "atomic": await manager.TrySetLogStatusAsync(logs[1].Id, [RequestStatus.Pending], RequestStatus.Cancelled); break;
            case "batch": await manager.UpdateStatusBatchAsync([logs[1].Id], RequestStatus.MaxRetriesReached, CancellationToken.None); break;
            case "terminal": await manager.SetMaxRetriesReachedWithNoteBatchAsync([logs[1].Id], "Exhausted retries"); break;
        }

        var invocation = Assert.Single(_fixture.StatusProducerMock.Invocations);
        var message = Assert.IsType<Message<ReportStatusUpdatedKey, ReportStatusUpdatedValue>>(invocation.Arguments[1]);
        Assert.Equal("ReportStatusUpdated", invocation.Arguments[0]);
        Assert.Equal(reportId.ToString(), message.Key.ReportId);
        Assert.Equal(LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus.InitialAcquisition, message.Value.Status);
        Assert.False(message.Value.IsSuccess);
        Assert.Equal($"Acquisition failed for log ID(s): {logs[0].Id}, {logs[1].Id}.", message.Value.ErrorMessage);
        var persisted = await db.DataAcquisitionLogs.AsNoTracking().Where(l => l.CorrelationId == correlation).ToListAsync();
        Assert.All(persisted, log => Assert.Equal(!failSend, log.TailSent));
        if (failSend)
        {
            Assert.All(persisted, log => Assert.Null(log.TailClaimedAt));
            // Publication failure does not undo the durable cancellation or block eventual recovery.
            Assert.Equal(RequestStatus.Cancelled, persisted.Single(l => l.Id == logs[1].Id).Status);
            Assert.NotNull(await manager.TryCompleteTailAsync(logs[1].Id));
        }
        else
        {
            Assert.Null(await manager.TryCompleteTailAsync(logs[1].Id));
            await manager.CancelBulkAsync([logs[1].Id], 0);
            Assert.Single(_fixture.StatusProducerMock.Invocations);
        }
        _fixture.StatusProducerMock.Reset();
    }

    [Fact]
    public async Task TryCompleteTailAsync_IncludesEveryScheduledReportServedByTheGroup()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var logs = await SeedCompleteTailGroupAsync(db, $"Multi_{Guid.NewGuid():N}", Guid.NewGuid().ToString());
        var reportIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        for (var i = 0; i < logs.Count; i++)
        {
            db.ScheduledReports.Add(new ScheduledReportEntity
            {
                ReportTrackingId = reportIds[i], StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow
            });
            logs[i].ReportTrackingId = reportIds[i];
        }
        await db.SaveChangesAsync();

        var tail = await CreateManager(scope).TryCompleteTailAsync(logs[0].Id);

        Assert.NotNull(tail);
        Assert.True(tail.IsSuccess);
        Assert.Equal(reportIds.Select(id => id.ToString()).OrderBy(id => id),
            tail.ResourcesAcquired.ScheduledReports.Select(r => r.ReportTrackingId).OrderBy(id => id));
    }

    [Theory]
    [InlineData(RequestStatus.Failed)]
    [InlineData(RequestStatus.Pending)]
    [InlineData(RequestStatus.Processing)]
    public async Task TryCompleteTailAsync_DoesNotReportWhileRetryableOrActiveSiblingRemains(RequestStatus status)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var logs = await SeedCompleteTailGroupAsync(db, $"Active_{Guid.NewGuid():N}", Guid.NewGuid().ToString());
        logs[0].Status = status;
        await db.SaveChangesAsync();
        Assert.Null(await CreateManager(scope).TryCompleteTailAsync(logs[1].Id));
    }

    [Fact]
    public async Task TryCompleteTailAsync_WhenClaimIsStale_Reclaims()
    {
        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"TailClaimFac_{tag}";
        var correlationId = $"TailClaimCorr_{tag}";
        var staleClaim = DateTime.UtcNow.Subtract(DataAcquisitionLog.TailClaimLease).AddMinutes(-1);

        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var logs = await SeedCompleteTailGroupAsync(dbContext, facilityId, correlationId, staleClaim);

        var manager = CreateManager(scope);
        var result = await manager.TryCompleteTailAsync(logs[0].Id);

        Assert.NotNull(result);

        await dbContext.Entry(logs[0]).ReloadAsync();
        Assert.False(logs[0].TailSent);
        Assert.NotNull(logs[0].TailClaimedAt);
        Assert.True(logs[0].TailClaimedAt > staleClaim);
    }

    [Fact]
    public async Task MarkTailSentAsync_SetsTailSentAfterClaim()
    {
        var tag = Guid.NewGuid().ToString("N");
        var facilityId = $"TailClaimFac_{tag}";
        var correlationId = $"TailClaimCorr_{tag}";

        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var logs = await SeedCompleteTailGroupAsync(dbContext, facilityId, correlationId);

        var manager = CreateManager(scope);
        var result = await manager.TryCompleteTailAsync(logs[0].Id);
        Assert.NotNull(result);

        await manager.MarkTailSentAsync(facilityId, correlationId, QueryPhase.Initial);

        await dbContext.Entry(logs[0]).ReloadAsync();
        await dbContext.Entry(logs[1]).ReloadAsync();
        Assert.True(logs[0].TailSent);
        Assert.True(logs[1].TailSent);
    }

    // The cancellation now comes from publication only: tail completion no longer calls the resource
    // cache, so nothing it depends on can be made to cancel after the claim.
    [Theory]
    [InlineData(true)]
    public async Task TailCancellation_ReleasesClaimBeforeRethrowing(bool cancelDuringPublication)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var correlation = Guid.NewGuid().ToString();
        var logs = await SeedCompleteTailGroupAsync(db, $"CancelTail_{Guid.NewGuid():N}", correlation);
        using var callerCts = new CancellationTokenSource();
        var cancellation = new OperationCanceledException(callerCts.Token);
        var publisher = new Mock<IAcquisitionStatusPublisher>();
        publisher.Setup(p => p.PublishCompletionAsync(It.IsAny<TailCompletionResult>(),
                It.IsAny<Headers>(), callerCts.Token))
            .Callback(() => callerCts.Cancel())
            .ThrowsAsync(cancellation);
        var manager = new DataAcquisitionLogManager(Mock.Of<ILogger<DataAcquisitionLogManager>>(),
            scope.ServiceProvider.GetRequiredService<IDatabase>(), db,
            scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>(),
            CreateSemaphoreProviderMock(), publisher.Object);

        var thrown = cancelDuringPublication
            ? await Assert.ThrowsAsync<OperationCanceledException>(() => manager.UpdateStatusBatchAsync(
                logs.Select(l => l.Id), RequestStatus.MaxRetriesReached, callerCts.Token))
            : await Assert.ThrowsAsync<OperationCanceledException>(() => manager.TryCompleteTailAsync(
                logs[0].Id, callerCts.Token));

        Assert.Same(cancellation, thrown);
        var persisted = await db.DataAcquisitionLogs.AsNoTracking()
            .Where(l => l.CorrelationId == correlation).ToListAsync();
        Assert.All(persisted, log =>
        {
            Assert.False(log.TailSent);
            Assert.Null(log.TailClaimedAt);
        });
        Assert.NotNull(await CreateManager(scope).TryCompleteTailAsync(logs[0].Id));
    }

    private static async Task<List<DataAcquisitionLog>> SeedCompleteTailGroupAsync(
        DataAcquisitionDbContext dbContext,
        string facilityId,
        string correlationId,
        DateTime? tailClaimedAt = null)
    {
        var now = DateTime.UtcNow;
        var logs = new List<DataAcquisitionLog>
        {
            new()
            {
                FacilityId = facilityId,
                CorrelationId = correlationId,
                QueryPhase = QueryPhase.Initial,
                Status = RequestStatus.Completed,
                TailSent = false,
                TailClaimedAt = tailClaimedAt,
                SiblingCount = 2,
                PatientId = "Patient/1",
                CreateDate = now.AddMinutes(-5),
                ModifyDate = now.AddMinutes(-2)
            },
            new()
            {
                FacilityId = facilityId,
                CorrelationId = correlationId,
                QueryPhase = QueryPhase.Initial,
                Status = RequestStatus.Completed,
                TailSent = false,
                TailClaimedAt = tailClaimedAt,
                SiblingCount = 2,
                PatientId = "Patient/1",
                CreateDate = now.AddMinutes(-5),
                ModifyDate = now.AddMinutes(-2)
            }
        };

        dbContext.DataAcquisitionLogs.AddRange(logs);
        await dbContext.SaveChangesAsync();
        return logs;
    }

    [Fact]
    public async Task UpdateAsync_RetryAfterFailingBetweenTheDeletes_ReplacesTheCounts()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var setupContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var log = await AddPendingLogAsync(setupContext);
        await CreateManager(scope).UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            ResourceAcquiredIds = ["Observation/1", "Observation/2"]
        });

        var options = new DbContextOptionsBuilder<DataAcquisitionDbContext>()
            .UseSqlServer(setupContext.Database.GetConnectionString(), sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(new FailFirstCountDelete())
            .Options;
        await using (var failingContext = new DataAcquisitionDbContext(options))
        {
            var failingManager = new DataAcquisitionLogManager(
                new Mock<ILogger<DataAcquisitionLogManager>>().Object,
                scope.ServiceProvider.GetRequiredService<IDatabase>(),
                failingContext,
                scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>(),
                CreateSemaphoreProviderMock(),
                scope.ServiceProvider.GetRequiredService<IAcquisitionStatusPublisher>());

            await Assert.ThrowsAsync<InvalidOperationException>(() => failingManager.UpdateAsync(
                new UpdateDataAcquisitionLogModel { Id = log.Id, ResourceAcquiredIds = ["Observation/1"] }));
        }

        using var retryScope = _fixture.ServiceProvider.CreateScope();
        await CreateManager(retryScope).UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            ResourceAcquiredIds = ["Observation/1"]
        });

        Assert.Equal(new Dictionary<string, int> { ["Observation"] = 1 },
                     await GetResourceTypeCountsAsync(setupContext, log.Id));
    }

    private static async Task<DataAcquisitionLog> AddPendingLogAsync(DataAcquisitionDbContext dbContext)
    {
        var log = new DataAcquisitionLog
        {
            FacilityId = $"TypeCounts_{Guid.NewGuid():N}",
            Status = RequestStatus.Pending,
            CorrelationId = Guid.NewGuid().ToString()
        };
        dbContext.DataAcquisitionLogs.Add(log);
        await dbContext.SaveChangesAsync();

        return log;
    }

    private static async Task<Dictionary<string, int>> GetResourceTypeCountsAsync(DataAcquisitionDbContext dbContext,
                                                                                long logId)
    {
        return await dbContext.DataAcquisitionLogResourceTypeCounts
            .AsNoTracking()
            .Where(c => c.DataAcquisitionLogId == logId)
            .ToDictionaryAsync(c => c.ResourceType, c => c.Count);
    }

    /// <summary>
    /// Regression (run 24d4820a): a log's terminal status must not be visible before its resource-id rows.
    /// TryCompleteTailAsync builds ResourcesAcquired.CacheKeys from those rows once every sibling is terminal;
    /// publishing Status first let a sibling claim the tail without this log's resource type.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_PersistsResourceIdsBeforePublishingTerminalStatus()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var setupContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var reportTrackingId = Guid.NewGuid();
        setupContext.ScheduledReports.Add(new ScheduledReportEntity
        {
            ReportTrackingId = reportTrackingId,
            Frequency = ScheduledFrequency.Adhoc,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        });
        await setupContext.SaveChangesAsync();
        var created = await CreateManager(scope).CreateAsync(new CreateDataAcquisitionLogModel
        {
            FacilityId = "OrderFacility",
            CorrelationId = Guid.NewGuid().ToString(),
            ReportTrackingId = reportTrackingId.ToString(),
            QueryPhase = QueryPhase.Supplemental,
            QueryType = FhirQueryType.Search,
            Status = RequestStatus.Processing,
            Priority = AcquisitionPriority.Normal,
            FhirQuery = new List<CreateFhirQueryModel>()
        });

        var recorder = new CommandOrderRecorder();
        var options = new DbContextOptionsBuilder<DataAcquisitionDbContext>()
            .UseSqlServer(setupContext.Database.GetConnectionString(), sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(recorder)
            .Options;
        await using var recordingContext = new DataAcquisitionDbContext(options);
        var manager = new DataAcquisitionLogManager(
            new Mock<ILogger<DataAcquisitionLogManager>>().Object,
            scope.ServiceProvider.GetRequiredService<IDatabase>(),
            recordingContext,
            scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>(),
            CreateSemaphoreProviderMock(),
            scope.ServiceProvider.GetRequiredService<LantanaGroup.Link.DataAcquisition.Domain.Application.Services.IAcquisitionStatusPublisher>());

        await manager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = created.Id,
            Status = RequestStatus.Completed,
            CompletionDate = DateTime.UtcNow,
            ResourceAcquiredIds = ["Observation/obs-1", "Observation/obs-2"]
        });

        var insertIds = recorder.Commands.FindIndex(sql => sql.Contains("INSERT", StringComparison.OrdinalIgnoreCase) && sql.Contains("ResourceId", StringComparison.OrdinalIgnoreCase));
        var publishStatus = recorder.Commands.FindLastIndex(sql => sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) && sql.Contains("[Status]", StringComparison.Ordinal));
        Assert.True(insertIds >= 0, "resource ids were not inserted");
        Assert.True(publishStatus >= 0, "status was not updated");
        Assert.True(insertIds < publishStatus, "terminal status was published before the resource-id rows were saved");

        var log = await scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>().GetAsync(created.Id);
        Assert.Equal(RequestStatus.Completed, log!.Status);
        var ids = await setupContext.DataAcquisitionLogResourceIds.Where(r => r.DataAcquisitionLogId == created.Id).Select(r => r.ResourceId).ToListAsync();
        Assert.Equal(new[] { "Observation/obs-1", "Observation/obs-2" }, ids.OrderBy(id => id));
    }

    private sealed class CommandOrderRecorder : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public List<string> Commands { get; } = new();

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            lock (Commands) Commands.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            lock (Commands) Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    // Fails the first delete of a log's resource-type counts, after the resource-id delete has already committed.
    private sealed class FailFirstCountDelete : DbCommandInterceptor
    {
        private bool _failed;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!_failed &&
                command.CommandText.Contains("DELETE", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.Contains("DataAcquisitionLogResourceTypeCounts", StringComparison.Ordinal))
            {
                _failed = true;
                throw new InvalidOperationException("Simulated failure between the resource-id and count deletes.");
            }

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
