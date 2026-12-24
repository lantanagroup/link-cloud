using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace UnitTests.NhsnAppBff.PatientsOfInterest;

[Trait("Category", "UnitTests")]
public class CensusSnapshotServiceTests
{
    private const string FacilityId = "facility-1";
    private static readonly string SnapshotKey = $"{NhsnAppConstants.Poi.SnapshotCacheKeyPrefix}:{FacilityId}";

    private readonly Mock<IPatientListGateway> _gateway = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly CensusSnapshotService _service;

    public CensusSnapshotServiceTests()
    {
        _service = new CensusSnapshotService(_gateway.Object, _cache, NullLogger<CensusSnapshotService>.Instance);
    }

    [Fact]
    public async Task Pull_EverySixListsRead_ReportsCountsAndKeepsTheSnapshot()
    {
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(SixLists());

        var outcome = await _service.PullAsync(FacilityId);

        outcome.AllListsFound.Should().BeTrue();
        outcome.FailedListKey.Should().BeNull();
        outcome.Lists.Select(list => list.ListKey).Should().Equal(CensusListKeys.All);
        outcome.Lists.Should().OnlyContain(list => list.Found && list.PatientCount == 2);
        _cache.TryGetValue(SnapshotKey, out _).Should().BeTrue();
    }

    [Fact]
    public async Task Pull_FewerThanSixListsComeBack_IsNotAllFound()
    {
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(SixLists().Take(5).ToList());

        var outcome = await _service.PullAsync(FacilityId);

        outcome.AllListsFound.Should().BeFalse();
    }

    [Fact]
    public async Task Pull_AListCannotBeRead_NamesItWithNoCounts_AndDropsTheOldSnapshot()
    {
        _gateway.SetupSequence(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SixLists())
            .ThrowsAsync(new PatientListRetrievalFailedException(FacilityId, "List abc not found.", CensusListKeys.AdmitGt48));
        await _service.PullAsync(FacilityId);

        var outcome = await _service.PullAsync(FacilityId);

        outcome.AllListsFound.Should().BeFalse();
        outcome.FailedListKey.Should().Be(CensusListKeys.AdmitGt48);
        outcome.Lists.Should().BeEmpty();
        _cache.TryGetValue(SnapshotKey, out _).Should().BeFalse();
    }

    [Fact]
    public async Task Pull_AListCannotBeRead_AndTheKeyIsUnknown_StillReportsTheFailure()
    {
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PatientListRetrievalFailedException(FacilityId, "The EHR is down."));

        var outcome = await _service.PullAsync(FacilityId);

        outcome.AllListsFound.Should().BeFalse();
        outcome.FailedListKey.Should().BeNull();
    }

    [Fact]
    public async Task Evict_RemovesOnlyThatFacilitysSnapshot()
    {
        _gateway.Setup(g => g.QueryAllAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(SixLists());
        await _service.PullAsync(FacilityId);
        await _service.PullAsync("facility-2");

        _service.Evict(FacilityId);

        _cache.TryGetValue(SnapshotKey, out _).Should().BeFalse();
        _cache.TryGetValue($"{NhsnAppConstants.Poi.SnapshotCacheKeyPrefix}:facility-2", out _).Should().BeTrue();
    }

    private static List<CensusListResult> SixLists() =>
        CensusListKeys.All
            .Select(key => new CensusListResult
            {
                ListKey = key,
                PatientCount = 2,
                Patients = [new CensusPatient { Id = "p1" }, new CensusPatient { Id = "p2" }]
            })
            .ToList();
}
