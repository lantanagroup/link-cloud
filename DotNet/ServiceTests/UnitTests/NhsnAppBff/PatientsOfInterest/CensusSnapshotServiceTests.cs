using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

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

    [Fact]
    public async Task GetPage_AfterAPull_ReadsNoMoreFromTheEhr()
    {
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(SixLists());
        await _service.PullAsync(FacilityId);

        await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query());
        await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitGt48, Query());

        _gateway.Verify(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetPage_WithNoSnapshot_ReadsOnceAndKeepsIt()
    {
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(SixLists());

        await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query());
        await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query(page: 2));

        _gateway.Verify(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
        _cache.TryGetValue(SnapshotKey, out _).Should().BeTrue();
    }

    [Fact]
    public async Task GetPage_UnknownListKey_IsNullWithoutReadingTheEhr()
    {
        var page = await _service.GetPageAsync(FacilityId, "not-a-list", Query());

        page.Should().BeNull();
        _gateway.Verify(g => g.QueryAllAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetPage_WhenTheEhrCannotBeRead_Throws()
    {
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PatientListRetrievalFailedException(FacilityId, "List abc not found.", CensusListKeys.AdmitLt24));

        var act = () => _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query());

        await act.Should().ThrowAsync<PatientListRetrievalFailedException>();
    }

    [Fact]
    public async Task GetPage_ReturnsTheRequestedSliceAndTheMatchingTotal()
    {
        SeedSnapshot(Patients(25));

        var page = (await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query(page: 3, pageSize: 10)))!;

        page.TotalCount.Should().Be(25);
        page.Page.Should().Be(3);
        page.Items.Select(patient => patient.Id).Should().Equal("p21", "p22", "p23", "p24", "p25");
    }

    [Fact]
    public async Task GetPage_Search_MatchesIdOrNameIgnoringCase_AndCountsOnlyMatches()
    {
        SeedSnapshot(
        [
            new CensusPatient { Id = "p1", Name = "Smith, Jane", LastName = "Smith", FirstName = "Jane" },
            new CensusPatient { Id = "p2", Name = "Jones, Amy", LastName = "Jones", FirstName = "Amy" },
            new CensusPatient { Id = "smith-3", Name = null }
        ]);

        var page = (await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query(search: "SMITH")))!;

        page.TotalCount.Should().Be(2);
        page.Items.Select(patient => patient.Id).Should().Equal("p1", "smith-3");
    }

    [Fact]
    public async Task GetPage_SortByLastName_UsesTheWholeNameWhenItDidNotSplit_AndCanDescend()
    {
        SeedSnapshot(
        [
            new CensusPatient { Id = "p1", Name = "Smith, Jane", LastName = "Smith", FirstName = "Jane" },
            new CensusPatient { Id = "p2", Name = "Adams", LastName = null, FirstName = null },
            new CensusPatient { Id = "p3", Name = "Jones, Amy", LastName = "Jones", FirstName = "Amy" }
        ]);

        var ascending = await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query(sortBy: CensusPatientSort.LastName));
        var descending = await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query(sortBy: CensusPatientSort.LastName, descending: true));

        ascending!.Items.Select(patient => patient.Id).Should().Equal("p2", "p3", "p1");
        descending!.Items.Select(patient => patient.Id).Should().Equal("p1", "p3", "p2");
    }

    [Fact]
    public async Task GetPage_SortByFirstName_PutsPatientsWithoutOneFirst_ThenBreaksTiesById()
    {
        SeedSnapshot(
        [
            new CensusPatient { Id = "p3", FirstName = "Amy" },
            new CensusPatient { Id = "p2", FirstName = "Amy" },
            new CensusPatient { Id = "p1" }
        ]);

        var page = await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query(sortBy: CensusPatientSort.FirstName));

        page!.Items.Select(patient => patient.Id).Should().Equal("p1", "p2", "p3");
    }

    [Fact]
    public async Task GetList_ReturnsEveryPatientOnTheList_AndNullForAnUnknownKey()
    {
        SeedSnapshot(Patients(25));

        var list = await _service.GetListAsync(FacilityId, CensusListKeys.AdmitLt24);

        list!.Patients.Should().HaveCount(25);
        (await _service.GetListAsync(FacilityId, "not-a-list")).Should().BeNull();
    }

    [Fact]
    public async Task GetLists_ReturnsAllSixLists_AndSharesTheSnapshotWithPaging()
    {
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(SixLists());

        var lists = await _service.GetListsAsync(FacilityId);
        await _service.GetPageAsync(FacilityId, CensusListKeys.AdmitLt24, Query());

        lists.Select(list => list.ListKey).Should().Equal(CensusListKeys.All);
        _gateway.Verify(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
    }

    private void SeedSnapshot(IReadOnlyList<CensusPatient> patients) =>
        _gateway.Setup(g => g.QueryAllAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CensusListKeys.All
                .Select(key => new CensusListResult { ListKey = key, PatientCount = patients.Count, Patients = patients })
                .ToList());

    private static List<CensusPatient> Patients(int count) =>
        Enumerable.Range(1, count).Select(index => new CensusPatient { Id = $"p{index:D2}" }).ToList();

    private static CensusPatientQuery Query(int page = 1, int pageSize = 10, string? search = null, CensusPatientSort sortBy = CensusPatientSort.Id, bool descending = false) =>
        new() { Page = page, PageSize = pageSize, Search = search, SortBy = sortBy, Descending = descending };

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
