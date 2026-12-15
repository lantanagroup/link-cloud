using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using System.Net;
using static LantanaGroup.Link.Shared.Application.Extensions.Security.BackendAuthenticationServiceExtension;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Tenant
{
    [Trait("Category", "UnitTests")]
    public class FacilityManagerTests
    {
        private readonly Mock<ILogger<FacilityManager>> _mockLogger;
        private readonly Mock<HttpMessageHandler> _mockHttpMessageHandler;
        private readonly HttpClient _httpClient;
        private readonly Mock<IEntityRepository<Facility>> _mockRepository;
        private readonly Mock<IFacilityQueries> _mockQueries;
        private readonly Mock<IOptions<ServiceRegistry>> _mockServiceRegistry;
        private readonly Mock<IOptions<MeasureConfig>> _mockMeasureConfig;
        private readonly Mock<IOptions<LinkTokenServiceSettings>> _mockLinkTokenServiceConfig;
        private readonly Mock<ICreateSystemToken> _mockCreateSystemToken;
        private readonly Mock<IOptions<LinkBearerServiceOptions>> _mockLinkBearerServiceOptions;

        private readonly FacilityManager _facilityManager;

        public FacilityManagerTests()
        {
            _mockLogger = new Mock<ILogger<FacilityManager>>();
            _mockHttpMessageHandler = new Mock<HttpMessageHandler>();
            _httpClient = new HttpClient(_mockHttpMessageHandler.Object);
            _mockRepository = new Mock<IEntityRepository<Facility>>();
            _mockQueries = new Mock<IFacilityQueries>();
            _mockServiceRegistry = new Mock<IOptions<ServiceRegistry>>();
            _mockMeasureConfig = new Mock<IOptions<MeasureConfig>>();
            _mockLinkTokenServiceConfig = new Mock<IOptions<LinkTokenServiceSettings>>();
            _mockCreateSystemToken = new Mock<ICreateSystemToken>();
            _mockLinkBearerServiceOptions = new Mock<IOptions<LinkBearerServiceOptions>>();

            var settings = new FacilityIdSettings
            {
                NumericOnlyFacilityId = false
            };


            _facilityManager = new FacilityManager(
                _mockLogger.Object,
                _httpClient,
                _mockRepository.Object,
                _mockQueries.Object,
                _mockServiceRegistry.Object,
                _mockMeasureConfig.Object,
                _mockLinkTokenServiceConfig.Object,
                _mockCreateSystemToken.Object,
                _mockLinkBearerServiceOptions.Object,
                settings);
        }

        [Fact]
        public async Task CreateAsync_SuccessfulCreation_CallsRepositoryAddAndSave()
        {
            var facility = CreateValidFacility();

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);

            _mockRepository.Setup(r => r.AddAsync(It.IsAny<Facility>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await _facilityManager.CreateAsync(facility);

            _mockRepository.Verify(r => r.AddAsync(It.Is<Facility>(f => f.FacilityId == facility.FacilityId), It.IsAny<CancellationToken>()), Times.Once);
            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task CreateAsync_TransientSaveFailure_ReusesMeasureEvalValidation()
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder()
                .UseSqlite(connection, sql => sql.ExecutionStrategy(dependencies =>
                    new SqlServerRetryingExecutionStrategy(dependencies)))
                .Options;
            await using var context = new DbContext(options);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = true });
            _mockServiceRegistry.Setup(c => c.Value).Returns(new ServiceRegistry { MeasureServiceUrl = "https://measure.example" });
            _mockLinkBearerServiceOptions.Setup(c => c.Value).Returns(new LinkBearerServiceOptions { AllowAnonymous = true });
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK));
            _mockRepository.SetupSequence(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException("Transient database failure"))
                .Returns(Task.CompletedTask);

            await context.ExecuteInTransactionAsync(token =>
            {
                var facility = CreateValidFacility();
                facility.ScheduledReports.Daily = ["report"];
                return _facilityManager.CreateAsync(facility, token);
            });

            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
            _mockHttpMessageHandler.Protected().Verify("SendAsync", Times.Once(),
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
        }

        [Fact]
        public async Task CreateAsync_PermanentConstraintFailureInStrategy_PreservesValidationException()
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder()
                .UseSqlite(connection, sql => sql.ExecutionStrategy(dependencies =>
                    new SqlServerRetryingExecutionStrategy(dependencies)))
                .Options;
            await using var context = new DbContext(options);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });
            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new DbUpdateException("Duplicate facility.",
                    UnitTests.Shared.SqlServerEntraRetryTests.CreateSqlException(
                        new InvalidOperationException("Duplicate key."), number: 2627)));

            await Assert.ThrowsAsync<ApplicationException>(() =>
                context.ExecuteInTransactionAsync(token => _facilityManager.CreateAsync(CreateValidFacility(), token)));
            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task DeleteAsync_WithOriginalIdentity_DoesNotDeleteReplacementFacility()
        {
            var replacement = CreateValidFacility(Guid.NewGuid());
            _mockRepository.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(replacement);

            await Assert.ThrowsAsync<ApplicationException>(() =>
                _facilityManager.DeleteAsync(replacement.FacilityId, Guid.NewGuid(), CancellationToken.None));

            _mockRepository.Verify(r => r.Remove(It.IsAny<Facility>()), Times.Never);
            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task CreateAsync_DuplicateFacility_ThrowsApplicationException()
        {
            var facility = CreateValidFacility();

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));
        }

        [Fact]
        public async Task CreateAsync_MissingFacilityId_ThrowsApplicationException()
        {
            var facility = new Facility
            {
                FacilityId = "",
                FacilityName = "FacilityName",
                TimeZone = "America/Chicago",
                ScheduledReports = new ScheduledReportModel { Daily = Array.Empty<string>(), Weekly = Array.Empty<string>(), Monthly = Array.Empty<string>() }
            };
            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });
            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));
        }

        [Fact]
        public async Task CreateAsync_MissingFacilityName_ThrowsApplicationException()
        {
            var facility = new Facility
            {
                FacilityId = "FacilityId",
                FacilityName = "",
                TimeZone = "America/Chicago",
                ScheduledReports = new ScheduledReportModel { Daily = Array.Empty<string>(), Weekly = Array.Empty<string>(), Monthly = Array.Empty<string>() }
            };
            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });
            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));
        }

        [Fact]
        public async Task CreateAsync_InvalidTimeZone_ThrowsApplicationException()
        {
            var facility = new Facility
            {
                FacilityId = "FacilityId",
                FacilityName = "FacilityName",
                TimeZone = "InvalidTimeZone",
                ScheduledReports = new ScheduledReportModel { Daily = Array.Empty<string>(), Weekly = Array.Empty<string>(), Monthly = Array.Empty<string>() }
            };
            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });
            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));
        }

        [Fact]
        public async Task CreateAsync_DuplicateReportTypesInSchedules_ThrowsApplicationException()
        {
            var facility = CreateValidFacility();
            facility.ScheduledReports.Daily = new[] { "Report1" };
            facility.ScheduledReports.Weekly = new[] { "Report1" };

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));
        }

        [Fact]
        public async Task CreateAsync_MeasureCheckEnabled_NonExistentMeasure_ThrowsApplicationException()
        {
            var facility = CreateValidFacility();
            facility.ScheduledReports.Daily = new[] { "InvalidReport" };

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = true });

            _mockServiceRegistry.Setup(s => s.Value).Returns(new ServiceRegistry { MeasureServiceUrl = "http://measure-service" });

            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.NotFound });

            _mockLinkBearerServiceOptions.Setup(o => o.Value).Returns(new LinkBearerServiceOptions { AllowAnonymous = true });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));
        }

        [Fact]
        public async Task UpdateAsync_SuccessfulUpdate_CallsRepositoryUpdateAndSave()
        {
            var id = Guid.NewGuid();
            var existingFacility = CreateValidFacility(id);
            var newFacility = CreateValidFacility(id);
            newFacility.FacilityName = "UpdatedName";

            _mockRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);

            _mockRepository.Setup(r => r.Update(It.IsAny<Facility>()));

            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            var result = await _facilityManager.UpdateAsync(id, newFacility);

            Assert.Equal(id.ToString(), result);
            _mockRepository.Verify(r => r.Update(It.Is<Facility>(f => f.FacilityName == "UpdatedName")), Times.Once);
            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task UpdateAsync_IsTest_CopiesOntoTheExistingFacility(bool isTest)
        {
            var id = Guid.NewGuid();
            var existingFacility = CreateValidFacility(id);
            existingFacility.IsTest = !isTest;
            var newFacility = CreateValidFacility(id);
            newFacility.IsTest = isTest;

            _mockRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);
            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);
            _mockRepository.Setup(r => r.Update(It.IsAny<Facility>()));
            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await _facilityManager.UpdateAsync(id, newFacility);

            Assert.Equal(isTest, existingFacility.IsTest);
        }

        [Fact]
        public async Task UpdateAsync_FacilityNotFound_ThrowsApplicationException()
        {
            var id = Guid.NewGuid();
            var newFacility = CreateValidFacility(id);

            _mockRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.UpdateAsync(id, newFacility));
        }

        [Fact]
        public async Task UpdateAsync_ChangeFacilityId_ThrowsApplicationException()
        {
            var id = Guid.NewGuid();
            var existingFacility = CreateValidFacility(id);
            var newFacility = CreateValidFacility(id);
            newFacility.FacilityId = "NewFacilityId";

            _mockRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.UpdateAsync(id, newFacility));
        }

        [Fact]
        public async Task UpdateAsync_DuplicateFacilityId_ThrowsApplicationException()
        {
            var id = Guid.NewGuid();
            var otherId = Guid.NewGuid();
            var existingFacility = CreateValidFacility(id);
            var otherFacility = CreateValidFacility(otherId);
            otherFacility.FacilityId = "OtherFacilityId";
            var newFacility = CreateValidFacility(id);
            newFacility.FacilityId = "OtherFacilityId";

            _mockRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(otherFacility);

            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.UpdateAsync(id, newFacility));
        }

        [Fact]
        public async Task DeleteAsync_SuccessfulDeletion_CallsRepositoryDeleteAndSave()
        {
            var facilityId = "FacilityId";
            var facility = CreateValidFacility();
            facility.FacilityId = facilityId;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            _mockRepository.Setup(r => r.Remove(It.IsAny<Facility>()));

            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _facilityManager.DeleteAsync(facilityId);

            Assert.Equal(facilityId, result);
            _mockRepository.Verify(r => r.Remove(It.Is<Facility>(f => f.FacilityId == facilityId)), Times.Once);
            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task DeleteAsync_FacilityNotFound_ThrowsApplicationException()
        {
            var facilityId = "FacilityId";

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.DeleteAsync(facilityId));
        }

        [Fact]
        public async Task MeasureDefinitionExists_CheckDisabled_DoesNotCallHttp()
        {
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await _facilityManager.MeasureDefinitionExists("ReportType");

            _mockHttpMessageHandler.Protected().Verify("SendAsync", Times.Never(), ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
        }

        [Fact]
        public async Task MeasureDefinitionExists_MissingServiceUrl_ThrowsApplicationException()
        {
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = true });
            _mockServiceRegistry.Setup(s => s.Value).Returns(new ServiceRegistry { MeasureServiceUrl = null });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.MeasureDefinitionExists("ReportType"));
        }

        [Fact]
        public async Task MeasureDefinitionExists_SuccessfulCheck_DoesNotThrow()
        {
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = true });
            _mockServiceRegistry.Setup(s => s.Value).Returns(new ServiceRegistry { MeasureServiceUrl = "http://measure-service" });

            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.OK });

            _mockLinkBearerServiceOptions.Setup(o => o.Value).Returns(new LinkBearerServiceOptions { AllowAnonymous = true });

            await _facilityManager.MeasureDefinitionExists("ReportType");
        }

        [Fact]
        public async Task MeasureDefinitionExists_FailedCheck_ThrowsApplicationException()
        {
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = true });
            _mockServiceRegistry.Setup(s => s.Value).Returns(new ServiceRegistry { MeasureServiceUrl = "http://measure-service" });

            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.NotFound });

            _mockLinkBearerServiceOptions.Setup(o => o.Value).Returns(new LinkBearerServiceOptions { AllowAnonymous = true });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.MeasureDefinitionExists("ReportType"));
        }

        [Fact]
        public async Task MeasureDefinitionExists_NonAnonymous_AddsBearerToken()
        {
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = true });
            _mockServiceRegistry.Setup(s => s.Value).Returns(new ServiceRegistry { MeasureServiceUrl = "http://measure-service" });

            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.Is<HttpRequestMessage>(req => req.Headers.Authorization != null), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.OK });

            _mockLinkBearerServiceOptions.Setup(o => o.Value).Returns(new LinkBearerServiceOptions { AllowAnonymous = false });
            _mockLinkTokenServiceConfig.Setup(c => c.Value).Returns(new LinkTokenServiceSettings { SigningKey = "key" });
            _mockCreateSystemToken.Setup(t => t.ExecuteAsync(It.IsAny<string>(), It.IsAny<int>()))
                .ReturnsAsync("token");

            await _facilityManager.MeasureDefinitionExists("ReportType");

            _mockCreateSystemToken.Verify(t => t.ExecuteAsync("key", 2), Times.Once);
        }

        #region SoftDelete Tests

        [Fact]
        public async Task SoftDeleteAsync_SuccessfulSoftDelete_SetsIsDeletedTrue()
        {
            var facilityId = "FacilityId";
            var facility = CreateValidFacility();
            facility.FacilityId = facilityId;
            facility.IsDeleted = false;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            _mockRepository.Setup(r => r.Update(It.IsAny<Facility>()));

            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _facilityManager.SoftDeleteAsync(facilityId);

            Assert.Equal(facilityId, result);
            _mockRepository.Verify(r => r.Update(It.Is<Facility>(f => f.IsDeleted == true)), Times.Once);
            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task SoftDeleteAsync_FacilityNotFound_ThrowsApplicationException()
        {
            var facilityId = "NonExistentFacility";

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);

            var exception = await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.SoftDeleteAsync(facilityId));
            Assert.Contains("Not Found", exception.Message);
        }

        [Fact]
        public async Task SoftDeleteAsync_UpdatesModifyDate()
        {
            var facilityId = "FacilityId";
            var facility = CreateValidFacility();
            facility.FacilityId = facilityId;
            var originalModifyDate = facility.ModifyDate;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            _mockRepository.Setup(r => r.Update(It.IsAny<Facility>()));

            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _facilityManager.SoftDeleteAsync(facilityId);

            _mockRepository.Verify(r => r.Update(It.Is<Facility>(f => f.ModifyDate > originalModifyDate || f.ModifyDate != null)), Times.Once);
        }

        #endregion

        #region Restore Tests

        [Fact]
        public async Task RestoreAsync_SuccessfulRestore_SetsIsDeletedFalse()
        {
            var facilityId = "FacilityId";
            var facility = CreateValidFacility();
            facility.FacilityId = facilityId;
            facility.IsDeleted = true;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            _mockRepository.Setup(r => r.Update(It.IsAny<Facility>()));

            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _facilityManager.RestoreAsync(facilityId);

            Assert.Equal(facilityId, result);
            _mockRepository.Verify(r => r.Update(It.Is<Facility>(f => f.IsDeleted == false)), Times.Once);
            _mockRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task RestoreAsync_FacilityNotFound_ThrowsApplicationException()
        {
            var facilityId = "NonExistentFacility";

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);

            var exception = await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.RestoreAsync(facilityId));
            Assert.Contains("Not Found", exception.Message);
        }

        [Fact]
        public async Task RestoreAsync_FacilityNotDeleted_ThrowsApplicationException()
        {
            var facilityId = "FacilityId";
            var facility = CreateValidFacility();
            facility.FacilityId = facilityId;
            facility.IsDeleted = false;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            var exception = await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.RestoreAsync(facilityId));
            Assert.Contains("is not deleted", exception.Message);
        }

        [Fact]
        public async Task RestoreAsync_UpdatesModifyDate()
        {
            var facilityId = "FacilityId";
            var facility = CreateValidFacility();
            facility.FacilityId = facilityId;
            facility.IsDeleted = true;
            var originalModifyDate = facility.ModifyDate;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);

            _mockRepository.Setup(r => r.Update(It.IsAny<Facility>()));

            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _facilityManager.RestoreAsync(facilityId);

            _mockRepository.Verify(r => r.Update(It.Is<Facility>(f => f.ModifyDate > originalModifyDate || f.ModifyDate != null)), Times.Once);
        }

        [Fact]
        public async Task RestoreAsync_WithCancellationToken_PassesTokenToRepository()
        {
            var facilityId = "FacilityId";
            var facility = CreateValidFacility();
            facility.FacilityId = facilityId;
            facility.IsDeleted = true;
            var cancellationToken = new CancellationToken();

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), cancellationToken))
                .ReturnsAsync(facility);

            _mockRepository.Setup(r => r.Update(It.IsAny<Facility>()));

            _mockRepository.Setup(r => r.SaveChangesAsync(cancellationToken))
                .Returns(Task.CompletedTask);

            await _facilityManager.RestoreAsync(facilityId, cancellationToken);

            _mockRepository.Verify(r => r.SaveChangesAsync(cancellationToken), Times.Once);
        }

        #endregion

        [Theory]
        [InlineData("1715")]
        [InlineData("171500")]
        [InlineData("17a50")]
        [InlineData("17-50")]
        [InlineData("١٧١٥٠")]
        public async Task CreateAsync_InvalidNhsnOrgId_ThrowsApplicationException(string nhsnOrgId)
        {
            var facility = CreateValidFacility();
            facility.NhsnOrgId = nhsnOrgId;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            var ex = await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));

            Assert.Contains("NHSN Org ID", ex.Message);
            _mockRepository.Verify(r => r.AddAsync(It.IsAny<Facility>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("17150", "17150")]
        [InlineData(" 01234 ", "01234")]
        [InlineData(null, null)]
        [InlineData("", null)]
        [InlineData("   ", null)]
        public async Task CreateAsync_NhsnOrgId_SavesNormalizedValue(string? nhsnOrgId, string? expected)
        {
            var facility = CreateValidFacility();
            facility.NhsnOrgId = nhsnOrgId;

            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Facility)null);
            _mockRepository.Setup(r => r.AddAsync(It.IsAny<Facility>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(facility);
            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await _facilityManager.CreateAsync(facility);

            _mockRepository.Verify(r => r.AddAsync(It.Is<Facility>(f => f.NhsnOrgId == expected), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task CreateAsync_OrgIdTakenByAnotherFacility_ThrowsApplicationException()
        {
            var facility = CreateValidFacility();
            facility.NhsnOrgId = "17150";

            _mockRepository.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            var ex = await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.CreateAsync(facility));

            Assert.Contains("17150", ex.Message);
            _mockRepository.Verify(r => r.AddAsync(It.IsAny<Facility>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("1715")]
        [InlineData("17150-hfhs")]
        public async Task FindNhsnOrgIdProblemAsync_NotFiveDigits_ReturnsTheFormatProblem(string nhsnOrgId)
        {
            var problem = await _facilityManager.FindNhsnOrgIdProblemAsync(null, "facility", nhsnOrgId);

            Assert.Equal("NHSN Org ID must be exactly 5 digits.", problem);
        }

        [Fact]
        public async Task FindNhsnOrgIdProblemAsync_FreeOrgId_ReturnsNull()
        {
            Assert.Null(await _facilityManager.FindNhsnOrgIdProblemAsync(Guid.NewGuid(), "facility", " 17150 "));
        }

        [Fact]
        public async Task UpdateAsync_NhsnOrgIdChanged_UpdatesExistingFacility()
        {
            var id = Guid.NewGuid();
            var existingFacility = CreateValidFacility(id);
            var newFacility = CreateValidFacility(id);
            newFacility.NhsnOrgId = "17150";

            _mockRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);
            _mockRepository.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Facility, bool>>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);
            _mockRepository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await _facilityManager.UpdateAsync(id, newFacility);

            _mockRepository.Verify(r => r.Update(It.Is<Facility>(f => f.NhsnOrgId == "17150")), Times.Once);
        }

        [Fact]
        public async Task UpdateAsync_InvalidNhsnOrgId_ThrowsApplicationException()
        {
            var id = Guid.NewGuid();
            var existingFacility = CreateValidFacility(id);
            var newFacility = CreateValidFacility(id);
            newFacility.NhsnOrgId = "17150-hfhs";

            _mockRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingFacility);
            _mockMeasureConfig.Setup(c => c.Value).Returns(new MeasureConfig { CheckIfMeasureExists = false });

            await Assert.ThrowsAsync<ApplicationException>(() => _facilityManager.UpdateAsync(id, newFacility));

            _mockRepository.Verify(r => r.Update(It.IsAny<Facility>()), Times.Never);
        }

        private static Facility CreateValidFacility(Guid? id = null)
        {
            return new Facility
            {
                Id = id ?? Guid.NewGuid(),
                FacilityId = "FacilityId",
                FacilityName = "FacilityName",
                TimeZone = "America/Chicago",
                ScheduledReports = new ScheduledReportModel
                {
                    Daily = Array.Empty<string>(),
                    Weekly = Array.Empty<string>(),
                    Monthly = Array.Empty<string>()
                }
            };
        }
    }
}
