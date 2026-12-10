using LantanaGroup.Link.DMRP.Config;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Tenant.Business;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Quartz;
using Quartz.Spi;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Tenant;

/// <summary>
/// The facility API model uses a nullable test flag so an update can omit it.
/// These tests pin what create and update persist.
/// </summary>
[Trait("Category", "UnitTests")]
public class TenantFacilityOperationsTests
{
    private readonly List<Facility> _saved = [];
    private readonly TenantFacilityOperations _operations;

    public TenantFacilityOperationsTests()
    {
        var manager = new Mock<IFacilityManager>();
        manager.Setup(m => m.CreateAsync(It.IsAny<Facility>(), It.IsAny<CancellationToken>()))
            .Callback<Facility, CancellationToken>((facility, _) => _saved.Add(facility))
            .Returns(Task.CompletedTask);
        manager.Setup(m => m.UpdateAsync(It.IsAny<Guid>(), It.IsAny<Facility>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, Facility, CancellationToken>((_, facility, _) => _saved.Add(facility))
            .ReturnsAsync("saved");

        // DMRP on makes schedule changes return before they touch Quartz.
        var schedule = new ScheduleService(
            NullLogger<ScheduleService>.Instance,
            Mock.Of<ISchedulerFactory>(),
            Mock.Of<IServiceScopeFactory>(),
            Mock.Of<IJobFactory>(),
            Options.Create(new DmrpSettings { Enabled = true }));

        _operations = new TenantFacilityOperations(manager.Object, Mock.Of<IFacilityQueries>(), schedule);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Create_stores_an_omitted_test_flag_as_false(bool? isTest, bool expected)
    {
        await _operations.CreateAsync(Model(isTest));

        Assert.Equal(expected, _saved.Single().IsTest);
    }

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(false, null, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public async Task Update_keeps_an_omitted_test_flag_and_applies_an_explicit_one(
        bool existing,
        bool? updated,
        bool expected)
    {
        var id = Guid.NewGuid();

        await _operations.UpdateAsync(Model(existing, id), Model(updated, id));

        Assert.Equal(expected, _saved.Single().IsTest);
    }

    private static FacilityModel Model(bool? isTest, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        FacilityId = "facility-1",
        FacilityName = "Facility One",
        TimeZone = "UTC",
        IsTest = isTest,
        ScheduledReports = new TenantScheduledReportConfig()
    };
}
