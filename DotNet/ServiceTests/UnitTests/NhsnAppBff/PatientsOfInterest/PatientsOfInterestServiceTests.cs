using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.PatientsOfInterest;

[Trait("Category", "UnitTests")]
public class PatientsOfInterestServiceTests
{
    private const string FacilityId = "facility-1";

    private readonly Mock<ICensusSnapshotService> _snapshots = new();
    private readonly PatientsOfInterestService _service;

    public PatientsOfInterestServiceTests()
    {
        var userContext = new Mock<INhsnUserContext>();
        userContext.Setup(user => user.RequireFacilityId()).Returns(FacilityId);

        _service = new PatientsOfInterestService(
            Mock.Of<ISftpFileGateway>(),
            Mock.Of<ISftpConfigurationGateway>(),
            Mock.Of<IPatientListGateway>(),
            _snapshots.Object,
            Mock.Of<IAcknowledgementService>(),
            userContext.Object,
            new FacilityMemoryCache<IReadOnlyList<SftpFile>>(new MemoryCache(new MemoryCacheOptions()), "sftp-files", 30));
    }

    [Fact]
    public async Task GetPatientListPage_AsksTheSnapshotForTheTokensFacility()
    {
        var query = new CensusPatientQuery { Page = 2, PageSize = 10 };
        var page = new Paged<CensusPatient> { Items = [], Page = 2, PageSize = 10, TotalCount = 0 };
        _snapshots.Setup(s => s.GetPageAsync(FacilityId, "admit-lt-24", query, It.IsAny<CancellationToken>())).ReturnsAsync(page);

        (await _service.GetPatientListPageAsync("admit-lt-24", query)).Should().BeSameAs(page);
    }

    [Fact]
    public async Task QueryPatientList_ReturnsTheSnapshotsList()
    {
        var list = new CensusListResult { ListKey = "admit-lt-24", PatientCount = 1, Patients = [new CensusPatient { Id = "p1" }] };
        _snapshots.Setup(s => s.GetListAsync(FacilityId, "admit-lt-24", It.IsAny<CancellationToken>())).ReturnsAsync(list);

        (await _service.QueryPatientListAsync("admit-lt-24")).Should().BeSameAs(list);
    }

    [Fact]
    public async Task QueryPatientList_UnknownKey_IsAnEmptyListNotAnError()
    {
        _snapshots.Setup(s => s.GetListAsync(FacilityId, "nope", It.IsAny<CancellationToken>())).ReturnsAsync((CensusListResult?)null);

        var result = await _service.QueryPatientListAsync("nope");

        result.ListKey.Should().Be("nope");
        result.PatientCount.Should().Be(0);
        result.Patients.Should().BeEmpty();
    }

    [Fact]
    public async Task QueryPatientLists_ReturnsTheSnapshotsLists_NotAFreshEhrRead()
    {
        IReadOnlyList<CensusListResult> lists = [new CensusListResult { ListKey = "admit-lt-24", PatientCount = 0, Patients = [] }];
        _snapshots.Setup(s => s.GetListsAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(lists);

        (await _service.QueryPatientListsAsync()).Should().BeSameAs(lists);
    }
}
