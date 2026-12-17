using global::Census.Controllers;
using global::Census.Domain.Entities;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Domain.Managers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.ServiceTests.UnitTests.Census;

/// <summary>
/// The census configuration endpoints hand the request's cancellation token to the manager, so an
/// abandoned request stops its database work rather than running it to the end.
/// </summary>
public class CensusConfigCancellationTests
{
    private const string FacilityId = "facility-1";
    private const string Trigger = "0 0 6 * * ?";

    private readonly Mock<ICensusConfigManager> _manager = new(MockBehavior.Strict);
    private readonly CancellationTokenSource _cancellation = new();

    private CancellationToken Token => _cancellation.Token;

    private CensusConfigController Controller() =>
        new(NullLogger<CensusConfigController>.Instance, _manager.Object);

    private static CensusConfigModel AModel() => new() { FacilityId = FacilityId, ScheduledTrigger = Trigger };

    private static CensusConfigEntity AConfig() =>
        new() { Id = "config-1", FacilityID = FacilityId, ScheduledTrigger = Trigger, Enabled = true };

    [Fact]
    public async Task Post_HandsTheRequestTokenToTheSave()
    {
        var model = AModel();
        _manager.Setup(m => m.AddOrUpdateCensusConfig(model, Token))
            .ReturnsAsync(new CensusConfigSaveResult(AConfig(), Created: true));

        await Controller().Create(model, Token);

        _manager.VerifyAll();
    }

    [Fact]
    public async Task Put_HandsTheRequestTokenToTheSave()
    {
        var model = AModel();
        _manager.Setup(m => m.AddOrUpdateCensusConfig(model, Token))
            .ReturnsAsync(new CensusConfigSaveResult(AConfig(), Created: false));

        await Controller().Put(model, FacilityId, Token);

        _manager.VerifyAll();
    }

    [Fact]
    public async Task Get_HandsTheRequestTokenToTheLookup()
    {
        _manager.Setup(m => m.GetCensusConfigByFacilityId(FacilityId, Token)).ReturnsAsync(AConfig());

        await Controller().Get(FacilityId, Token);

        _manager.VerifyAll();
    }

    [Fact]
    public async Task Delete_HandsTheRequestTokenToTheDelete()
    {
        _manager.Setup(m => m.DeleteCensusConfigByFacilityId(FacilityId, Token)).ReturnsAsync(AConfig());

        await Controller().Delete(FacilityId, Token);

        _manager.VerifyAll();
    }
}
