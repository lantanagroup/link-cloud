using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Moq.AutoMock;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Nhsn;

/// <summary>
/// Organization Identification keeps the rows a facility entered under a method it then switched
/// away from (LEGLINK-1766). Data Acquisition holds only the selected method, so the others are
/// kept with the draft and merged back in on load.
/// </summary>
[Trait("Category", "UnitTests")]
public class LocationOrgParkedRowsTests : IDisposable
{
    private const string FacilityId = "17150";

    private static readonly LocationIdentifierEntry Identifier = new() { System = "urn:oid:1.2.3", Code = "ICU-1" };
    private static readonly LocationIdentifierEntry UnfinishedIdentifier = new() { System = "urn:oid:1.2.3", Code = "" };
    private static readonly LocationTypeEntry LocationType = new() { Code = "ICU", Alias = "North Tower" };

    private readonly AutoMocker _mocker = new();
    private readonly NhsnAppDbContext _dbContext;
    private StoredDraft? _saved;

    public LocationOrgParkedRowsTests()
    {
        _dbContext = new NhsnAppDbContext(
            new DbContextOptionsBuilder<NhsnAppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _mocker.Use(_dbContext);

        var userContext = _mocker.GetMock<INhsnUserContext>();
        userContext.Setup(c => c.RequireFacilityId()).Returns(FacilityId);
        userContext.SetupGet(c => c.ExternalUserId).Returns("tester");

        _mocker.GetMock<IFacilityWriteLock>()
            .Setup(l => l.AcquireAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IFacilityWriteLockHandle>());

        var draftStore = _mocker.GetMock<IOnboardingDraftStore>();
        draftStore.Setup(s => s.GetAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StoredDraft());
        draftStore.Setup(s => s.SaveAsync(FacilityId, It.IsAny<StoredDraft>(), It.IsAny<CancellationToken>()))
            .Callback<string, StoredDraft, CancellationToken>((_, draft, _) => _saved = draft)
            .Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        _dbContext.Dispose();
    }

    private Mock<IOrganizationLocationConfigurationGateway> DataAcquisition =>
        _mocker.GetMock<IOrganizationLocationConfigurationGateway>();

    private OnboardingWriteService CreateService()
    {
        _mocker.Use(Options.Create(new MeasureReportingAutoEnrollSettings()));
        _mocker.Use(Options.Create(new QueryPlanAutoSeedSettings()));
        return _mocker.CreateInstance<OnboardingWriteService>();
    }

    private static FacilityDraftResponse LocationOrgDraft(LocationOrgSection section) =>
        new() { CurrentStepId = "location-org", LocationOrg = section };

    // ---------------------------------------------------------------- saving

    [Fact]
    public async Task Save_KeepsEveryMethodsRowsWithTheDraft_NotOnlyTheSelectedOnes()
    {
        var section = new LocationOrgSection
        {
            Method = "custom-fhir-path",
            CustomFhirPath = "Location.name = 'Main Campus'",
            LocationIdentifiers = [Identifier, UnfinishedIdentifier],
            LocationTypes = [LocationType],
            ManagingOrganizationIds = ["org-1"]
        };

        await CreateService().SaveAsync(LocationOrgDraft(section));

        var kept = Assert.IsType<StoredDraft>(_saved).State.LocationOrg;
        Assert.Equal("custom-fhir-path", kept.Method);
        Assert.Equal("Location.name = 'Main Campus'", kept.CustomFhirPath);
        // The unfinished row is the facility's work in progress, so it is kept as it is.
        Assert.Equal([Identifier, UnfinishedIdentifier], kept.LocationIdentifiers);
        Assert.Equal([LocationType], kept.LocationTypes);
        Assert.Equal(["org-1"], kept.ManagingOrganizationIds);

        // Data Acquisition is still handed the section as before, and picks the selected method.
        DataAcquisition.Verify(g => g.SaveAsync(
            It.Is<OrganizationLocationConfigurationSave>(save => save.FacilityId == FacilityId && save.LocationOrg == section),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Save_DataAcquisitionRejectsTheSelectedMethod_StillKeepsTheRows()
    {
        DataAcquisition.Setup(g => g.SaveAsync(It.IsAny<OrganizationLocationConfigurationSave>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new LinkServiceException("DataAcquisition", "SaveAsync", 400, null, null));

        await Assert.ThrowsAsync<LinkServiceException>(() => CreateService().SaveAsync(LocationOrgDraft(new LocationOrgSection
        {
            Method = "custom-fhir-path",
            CustomFhirPath = "this is not FHIRPath(((",
            LocationIdentifiers = [Identifier]
        })));

        Assert.Equal([Identifier], Assert.IsType<StoredDraft>(_saved).State.LocationOrg.LocationIdentifiers);
    }

    [Fact]
    public async Task Save_OfAnotherStep_LeavesTheKeptRowsAlone()
    {
        var stored = new StoredDraft
        {
            State = new OnboardingDraftState
            {
                LocationOrg = new LocationOrgWorkflowState { Method = "location-identifier", LocationIdentifiers = [Identifier] }
            }
        };
        _mocker.GetMock<IOnboardingDraftStore>()
            .Setup(s => s.GetAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored);

        // The hsloc save carries whatever the client has for locationOrg - here, nothing.
        await CreateService().SaveAsync(new FacilityDraftResponse { CurrentStepId = "hsloc" });

        Assert.Equal([Identifier], Assert.IsType<StoredDraft>(_saved).State.LocationOrg.LocationIdentifiers);
    }

    [Fact]
    public void ToWorkflowState_ListsSentAsNull_AreKeptAsEmpty()
    {
        var kept = LocationOrgDraftMerge.ToWorkflowState(new LocationOrgSection
        {
            Method = "location-type",
            ManagingOrganizationIds = null!,
            LocationTypes = null!,
            LocationIdentifiers = null!
        });

        Assert.Empty(kept.ManagingOrganizationIds);
        Assert.Empty(kept.LocationTypes);
        Assert.Empty(kept.LocationIdentifiers);
    }

    // ---------------------------------------------------------------- loading

    [Fact]
    public void Merge_DataAcquisitionWinsForTheMethodItReports_AndTheRestComesFromTheDraft()
    {
        var fromDataAcquisition = new LocationOrgSection
        {
            Method = "location-identifier",
            LocationIdentifiers = [Identifier]
        };
        var stored = new LocationOrgWorkflowState
        {
            Method = "location-identifier",
            // What the draft has for the active method is ignored: Data Acquisition owns it.
            LocationIdentifiers = [Identifier, UnfinishedIdentifier],
            LocationTypes = [LocationType],
            ManagingOrganizationIds = ["org-1"],
            CustomFhirPath = "Location.name = 'Main Campus'"
        };

        var merged = LocationOrgDraftMerge.Merge(fromDataAcquisition, stored);

        Assert.Equal("location-identifier", merged.Method);
        Assert.Equal([Identifier], merged.LocationIdentifiers);
        Assert.Equal([LocationType], merged.LocationTypes);
        Assert.Equal(["org-1"], merged.ManagingOrganizationIds);
        Assert.Equal("Location.name = 'Main Campus'", merged.CustomFhirPath);
    }

    [Fact]
    public void Merge_DataAcquisitionReportsADifferentMethodThanTheDraft_ShowsDataAcquisitions()
    {
        // The facility selected Custom FHIRPath and left it blank, so nothing was sent and Data
        // Acquisition still resolves with the identifiers. That is what the step must show.
        var fromDataAcquisition = new LocationOrgSection { Method = "location-identifier", LocationIdentifiers = [Identifier] };
        var stored = new LocationOrgWorkflowState { Method = "custom-fhir-path", LocationIdentifiers = [Identifier] };

        var merged = LocationOrgDraftMerge.Merge(fromDataAcquisition, stored);

        Assert.Equal("location-identifier", merged.Method);
        Assert.Equal([Identifier], merged.LocationIdentifiers);
        Assert.Null(merged.CustomFhirPath);
    }

    [Fact]
    public void Merge_DataAcquisitionOwnsACustomFhirPath_KeepsTheParkedRows()
    {
        var merged = LocationOrgDraftMerge.Merge(
            new LocationOrgSection { Method = "custom-fhir-path", CustomFhirPath = "Location.name = 'Saved'" },
            new LocationOrgWorkflowState
            {
                Method = "custom-fhir-path",
                CustomFhirPath = "Location.name = 'Stale'",
                LocationIdentifiers = [Identifier]
            });

        Assert.Equal("Location.name = 'Saved'", merged.CustomFhirPath);
        Assert.Equal([Identifier], merged.LocationIdentifiers);
    }

    [Fact]
    public void Merge_NothingFromDataAcquisition_ShowsTheDraftWhole()
    {
        var stored = new LocationOrgWorkflowState
        {
            Method = "location-identifier",
            LocationIdentifiers = [UnfinishedIdentifier],
            CustomFhirPath = "Location.name = 'Main Campus'"
        };

        foreach (var nothing in new[] { null, new LocationOrgSection() })
        {
            var merged = LocationOrgDraftMerge.Merge(nothing, stored);

            Assert.Equal("location-identifier", merged.Method);
            Assert.Equal([UnfinishedIdentifier], merged.LocationIdentifiers);
            Assert.Equal("Location.name = 'Main Campus'", merged.CustomFhirPath);
        }
    }

    [Fact]
    public void Merge_NothingKept_IsDataAcquisitionsAnswerUnchanged()
    {
        var fromDataAcquisition = new LocationOrgSection { Method = "managing-org", ManagingOrganizationIds = ["org-1"] };

        foreach (var nothing in new[] { null, new LocationOrgWorkflowState() })
        {
            var merged = LocationOrgDraftMerge.Merge(fromDataAcquisition, nothing);

            Assert.Equal("managing-org", merged.Method);
            Assert.Equal(["org-1"], merged.ManagingOrganizationIds);
            Assert.Empty(merged.LocationTypes);
            Assert.Empty(merged.LocationIdentifiers);
            Assert.Null(merged.CustomFhirPath);
        }
    }

    // ---------------------------------------------------------------- stored JSON

    [Fact]
    public void DraftJson_RoundTripsTheKeptRows()
    {
        var json = DraftSchema.Write(new OnboardingDraftState
        {
            LocationOrg = new LocationOrgWorkflowState
            {
                Method = "custom-fhir-path",
                CustomFhirPath = "Location.name = 'Main Campus'",
                LocationIdentifiers = [Identifier, UnfinishedIdentifier],
                LocationTypes = [LocationType],
                ManagingOrganizationIds = ["org-1"]
            }
        });

        var kept = DraftSchema.Read(json, DraftSchema.CurrentVersion).LocationOrg;

        Assert.Equal("custom-fhir-path", kept.Method);
        Assert.Equal("Location.name = 'Main Campus'", kept.CustomFhirPath);
        Assert.Equal([Identifier, UnfinishedIdentifier], kept.LocationIdentifiers);
        Assert.Equal([LocationType], kept.LocationTypes);
        Assert.Equal(["org-1"], kept.ManagingOrganizationIds);
    }

    [Fact]
    public void DraftJson_WrittenBeforeRowsWereKept_ReadsAsNothingKept()
    {
        // A draft stored by a build that had no locationOrg slice. No schema version bump is
        // needed: the slice is simply absent, and absent reads as empty.
        const string json = """{"fhir":{"connectionTested":true},"reportingPlan":{"reviewed":true}}""";

        var state = DraftSchema.Read(json, DraftSchema.CurrentVersion);

        Assert.True(state.Fhir.ConnectionTested);
        Assert.Null(state.LocationOrg.Method);
        Assert.Empty(state.LocationOrg.LocationIdentifiers);
        Assert.Empty(state.LocationOrg.LocationTypes);
        Assert.Empty(state.LocationOrg.ManagingOrganizationIds);
        Assert.Null(state.LocationOrg.CustomFhirPath);
    }
}
