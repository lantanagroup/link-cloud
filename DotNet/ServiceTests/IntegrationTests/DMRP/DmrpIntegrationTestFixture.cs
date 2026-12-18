using Confluent.Kafka;
using IntegrationTests.Tenant;
using LantanaGroup.Link.DMRP.Business;
using LantanaGroup.Link.DMRP.DependencyInjection;
using LantanaGroup.Link.DMRP.Scheduling;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Extensions.Quartz;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Domain.Repositories.Interceptors;
using LantanaGroup.Link.Tenant.Repository.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Reflection;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DMRP
{
    /// <summary>
    /// DMRP persists through the Tenant service's context, so the fixture stands up a
    /// <see cref="TenantDbContext"/> and registers the module against it through
    /// <see cref="DmrpModuleExtensions.AddDmrpModule{TDbContext}"/> — the same entry point the Tenant
    /// service uses, so the two cannot drift.
    /// </summary>
    public class DmrpIntegrationTestFixture : IDisposable
    {
        public IServiceProvider ServiceProvider { get; private set; }

        public Mock<IFacilityExistence> FacilityExistenceMock { get; } = new();

        /// <summary>
        /// Stands in for the host's directory of facilities - both where a single one is, and which
        /// ones exist by timezone for the nightly job. Defaults every facility to UTC, so a test that
        /// does not care about timezones is anchored exactly as it was before the reads took the
        /// facility's timezone into account. Registered for both <see cref="IFacilityTimeZoneSource"/>
        /// and <see cref="IFacilityDirectory"/>, since the latter extends the former.
        /// </summary>
        public Mock<IFacilityDirectory> FacilityDirectoryMock { get; } = new();

        /// <summary>
        /// Stands in for the host's facility operations, which the module puts its own behavior in front
        /// of. Tests that care what the host was asked to do set this up; the rest leave it with its
        /// default behavior.
        /// </summary>
        public Mock<IFacilityOperations> FacilityOperationsMock { get; } = new();

        /// <summary>
        /// The named type the module wraps. It forwards to <see cref="FacilityOperationsMock"/>, which a
        /// generic type argument cannot name.
        /// </summary>
        public sealed class HostFacilityOperations : IFacilityOperations
        {
            private readonly IFacilityOperations _mock;

            public HostFacilityOperations(IFacilityOperations mock) => _mock = mock;

            public Task CreateAsync(FacilityModel facility, CancellationToken cancellationToken = default) =>
                _mock.CreateAsync(facility, cancellationToken);

            public Task UpdateAsync(FacilityModel existingFacility, FacilityModel updatedFacility,
                CancellationToken cancellationToken = default) =>
                _mock.UpdateAsync(existingFacility, updatedFacility, cancellationToken);

            public Task DeleteAsync(string facilityId, CancellationToken cancellationToken = default) =>
                _mock.DeleteAsync(facilityId, cancellationToken);

            public Task SoftDeleteAsync(string facilityId, CancellationToken cancellationToken = default) =>
                _mock.SoftDeleteAsync(facilityId, cancellationToken);

            public Task RestoreAsync(FacilityModel facility, CancellationToken cancellationToken = default) =>
                _mock.RestoreAsync(facility, cancellationToken);
        }

        /// <summary>
        /// The real <see cref="IDmrpReportingPlanSync"/> talks to the DMRP API over HTTP, which this
        /// fixture has no server for. A facility create now refreshes from DMRP before deriving its
        /// schedule, so every create needs a sync that succeeds without reaching out; the schedule
        /// tests here care about rows already seeded in the database, not about what a sync would add.
        /// </summary>
        private sealed class NoOpReportingPlanSync : IDmrpReportingPlanSync
        {
            public Task<DmrpSyncResult> SyncAsync(string facilityId, int month, int year,
                CancellationToken cancellationToken = default) => Task.FromResult(DmrpSyncResult.Nothing);

            public Task<DmrpSyncResult> SyncAsync(FacilityModel facility, int month, int year,
                CancellationToken cancellationToken = default) => Task.FromResult(DmrpSyncResult.Nothing);

            public Task<DmrpReportingPlanSnapshot> FetchAsync(FacilityModel facility, int month, int year,
                CancellationToken cancellationToken)
                => Task.FromResult(new DmrpReportingPlanSnapshot(facility.FacilityId!, month, year, []));

            public Task<DmrpSyncResult> ApplyAsync(DmrpReportingPlanSnapshot snapshot, CancellationToken cancellationToken)
                => Task.FromResult(DmrpSyncResult.Nothing);
        }

        private readonly WebApplication _host;
        private readonly string _dbPath;

        public DmrpIntegrationTestFixture()
        {
            var builder = WebApplication.CreateBuilder();

            var assemblyVersion = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

            builder.SetupServiceInformation("DMRP", assemblyVersion);

            builder.Services.AddSingleton<UpdateBaseEntityInterceptor>();

            string dbName = $"dmrp_testdb_{Guid.NewGuid()}.db";
            _dbPath = Path.Combine(Path.GetTempPath(), dbName);
            var sqliteConnectionString = $"Data Source={_dbPath};";

            // Recording producer, so a test can assert on the event a real request would emit. It is
            // registered before AddLinkAuditing, whose own producer registration is a TryAdd and so
            // leaves this one in place. Shared with Tenant's fixture rather than copied: there is one
            // recorder, and DMRP's events are published by the same mechanism Tenant registers.
            builder.Services.AddSingleton<TenantIntegrationTestFixture.RecordingAuditProducer>();
            builder.Services.AddSingleton<IProducer<string, AuditEventMessage>>(sp =>
                sp.GetRequiredService<TenantIntegrationTestFixture.RecordingAuditProducer>());

            //LEGLINK-1343: DMRP's endpoints are marked [Auditable] and are served, in production, by
            //Tenant's host and Tenant's registration. This fixture is their host here, so it registers
            //the mechanism too - without it every request to a marked endpoint fails with an error
            //naming the missing call.
            builder.Services.AddLinkAuditing<TenantDbContext>();

            //the audit metrics counter is built on IMeterFactory.
            builder.Services.AddMetrics();

            builder.Services.AddDbContext<TenantDbContext>((sp, options) =>
            {
                var updateBaseEntityInterceptor = sp.GetRequiredService<UpdateBaseEntityInterceptor>();
                options.UseSqlite(sqliteConnectionString);
                options.AddInterceptors(updateBaseEntityInterceptor);

                //EF calls only the interceptors handed to the options, so an Update event carries the
                //properties that changed only because of this line - as in Tenant's own Program.cs.
                options.AddLinkAuditInterceptor(sp);
            });

            // The module only registers itself when the flag is set, so turn it on for the fixture.
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DMRP:Enabled"] = "true"
            });

            ResetFacilityExistence();
            ResetFacilityDirectory();

            builder.Services.AddSingleton<IFacilityExistence>(FacilityExistenceMock.Object);
            builder.Services.AddSingleton<IFacilityTimeZoneSource>(FacilityDirectoryMock.Object);
            builder.Services.AddSingleton<IFacilityDirectory>(FacilityDirectoryMock.Object);
            // DmrpNightlyJob produces through this factory; the fixture never publishes, so a mock satisfies DI validation.
            builder.Services.AddSingleton(new Mock<LantanaGroup.Link.Shared.Application.Interfaces.IKafkaProducerFactory<string, object>>().Object);

            // The module puts its own behavior in front of the host's facility operations rather than
            // supplying them, so the fixture stands in for the host here as it does for the facility
            // lookup above. The module needs a named type, so the mock is reached through one.
            builder.Services.AddScoped(_ => new HostFacilityOperations(FacilityOperationsMock.Object));

            builder.Services.RegisterQuartzDatabaseInTest();

            var registered = builder.AddDmrpModule<TenantDbContext, HostFacilityOperations>(
                builder.Services.AddControllers(), ReportSchedulingJobs.ClassicJobGroup);
            if (!registered)
            {
                throw new InvalidOperationException("The DMRP module did not register; the fixture cannot resolve its services.");
            }

            // Registered after the module so it overrides the real, HTTP-backed sync the module wired up.
            builder.Services.AddScoped<IDmrpReportingPlanSync, NoOpReportingPlanSync>();

            builder.Services.AddLogging();

            // Built but never started: AddDmrpModule needs a WebApplicationBuilder, and starting the
            // result would bind Kestrel to a port for a fixture that only resolves services.
            _host = builder.Build();
            ServiceProvider = _host.Services;

            using var scope = ServiceProvider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
            dbContext.Database.EnsureCreated();
        }

        /// <summary>
        /// Restores the default "every facility exists" stub, dropping any setup a test added to the
        /// shared mock.
        /// </summary>
        public void ResetFacilityExistence()
        {
            FacilityExistenceMock.Reset();

            FacilityExistenceMock
                .Setup(s => s.ExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
        }

        /// <summary>
        /// Restores the default "every facility is in UTC" stub, dropping any setup a test added to the
        /// shared mock.
        /// </summary>
        public void ResetFacilityDirectory()
        {
            FacilityDirectoryMock.Reset();

            FacilityDirectoryMock
                .Setup(s => s.GetTimeZoneAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("UTC");
        }

        public void Dispose()
        {
            using (var disposeScope = ServiceProvider.CreateScope())
            {
                var ctx = disposeScope.ServiceProvider.GetRequiredService<TenantDbContext>();
                ctx.Database.EnsureDeleted();
            }

            _host.DisposeAsync().AsTask().GetAwaiter().GetResult();

            if (File.Exists(_dbPath))
            {
                try { File.Delete(_dbPath); } catch (IOException) { /* best effort cleanup */ }
            }
        }
    }
}
