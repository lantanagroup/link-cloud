using LantanaGroup.Link.DMRP.Business;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using Moq.AutoMock;
using System.Text.Json;
using static LantanaGroup.Link.Shared.Application.Extensions.Security.BackendAuthenticationServiceExtension;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Tenant;

/// <summary>
/// What a facility update does to the stored NHSN Org ID. The bodies are JSON because the difference under
/// test, a field left out against one sent as null, only exists there.
/// </summary>
[Trait("Category", "UnitTests")]
public class FacilityControllerNhsnOrgIdTests
{
    private const string FacilityId = "17150-hfhs";
    private const string StoredOrgId = "17150";

    private static readonly JsonSerializerOptions WebDefaults = new(JsonSerializerDefaults.Web);

    private readonly AutoMocker _mocker = new();

    public FacilityControllerNhsnOrgIdTests()
    {
        _mocker.Use<IOptions<ServiceRegistry>>(Options.Create(new ServiceRegistry()));
        _mocker.Use<IOptions<LinkTokenServiceSettings>>(Options.Create(new LinkTokenServiceSettings()));
        _mocker.Use<IOptions<LinkBearerServiceOptions>>(Options.Create(new LinkBearerServiceOptions()));

        _mocker.GetMock<IFacilityQueries>()
            .Setup(q => q.GetAsync(FacilityId, null, It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(() => new FacilityModel
            {
                Id = Guid.NewGuid(),
                FacilityId = FacilityId,
                FacilityName = "Before",
                NhsnOrgId = StoredOrgId,
                TimeZone = "UTC"
            });
    }

    [Theory]
    [InlineData("", StoredOrgId)]
    [InlineData("\"nhsnOrgId\": \"54321\",", "54321")]
    [InlineData("\"nhsnOrgId\": null,", null)]
    [InlineData("\"nhsnOrgId\": \"\",", "")]
    public async Task PutFacility_NhsnOrgIdInBody_KeepsItOnlyWhenLeftOut(string orgIdJson, string? expected)
    {
        FacilityModel? saved = null;
        _mocker.GetMock<IFacilityOperations>()
            .Setup(o => o.UpdateAsync(It.IsAny<FacilityModel>(),
                                      It.IsAny<FacilityModel>(),
                                      It.IsAny<CancellationToken>()))
            .Callback((FacilityModel _, FacilityModel updated, CancellationToken _) => saved = updated)
            .Returns(Task.CompletedTask);

        await PutAsync(orgIdJson);

        Assert.NotNull(saved);
        Assert.Equal("After", saved.FacilityName);
        Assert.Equal(expected, saved.NhsnOrgId);
        _mocker.GetMock<IFacilityManager>()
            .Verify(m => m.FindNhsnOrgIdProblemAsync(It.IsAny<Guid?>(),
                                                     FacilityId,
                                                     expected,
                                                     It.IsAny<CancellationToken>()),
                    Times.Once);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("\"nhsnOrgId\": null,", 1)]
    public async Task PutFacility_DmrpEnabled_SyncsOnlyWhenTheOrgIdChanges(string orgIdJson, int expectedSyncs)
    {
        var dmrp = new AutoMocker();
        dmrp.GetMock<IReportingPlanSource>()
            .Setup(p => p.GetForPeriodAsync(It.IsAny<string>(),
                                            It.IsAny<int>(),
                                            It.IsAny<int>(),
                                            It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        // AutoMocker's own stand-in for this delegate returns a task that never completes.
        dmrp.Use<Func<Func<CancellationToken, Task>, CancellationToken, Task>>((operation, token) => operation(token));
        _mocker.Use<IFacilityOperations>(dmrp.CreateInstance<DmrpFacilityOperations>());

        await PutAsync(orgIdJson);

        dmrp.GetMock<IDmrpReportingPlanSync>()
            .Verify(s => s.FetchAsync(It.IsAny<FacilityModel>(),
                                      It.IsAny<int>(),
                                      It.IsAny<int>(),
                                      It.IsAny<CancellationToken>()),
                    Times.Exactly(expectedSyncs));
        dmrp.GetMock<IDmrpReportingPlanSync>()
            .Verify(s => s.ApplyAsync(It.IsAny<DmrpReportingPlanSnapshot>(), It.IsAny<CancellationToken>()),
                    Times.Exactly(expectedSyncs));
    }

    private async Task PutAsync(string orgIdJson)
    {
        var body = JsonSerializer.Deserialize<FacilityModel>(
            $$"""
              {
                "facilityId": "{{FacilityId}}",
                "facilityName": "After",
                {{orgIdJson}}
                "timeZone": "UTC",
                "scheduledReports": { "daily": [], "weekly": [], "monthly": [] }
              }
              """,
            WebDefaults);

        var result = await _mocker.CreateInstance<FacilityController>()
            .PutFacility(FacilityId, body!, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
    }
}
