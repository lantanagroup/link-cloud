using System.Reflection;
using Confluent.Kafka;
using IntegrationTests.Tenant;
using LantanaGroup.Link.QueryDispatch.Application.Factory;
using LantanaGroup.Link.QueryDispatch.Application.Interfaces;
using LantanaGroup.Link.QueryDispatch.Application.Models;
using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.QueryDispatch.Presentation.Controllers;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Quartz;
using QueryDispatch.Application.Settings;
using QueryDispatch.Domain;
using QueryDispatch.Domain.Context;
using QueryDispatch.Domain.Managers;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.QueryDispatch;

/// <summary>
/// LEGLINK-1338: the three QueryDispatch configuration endpoints the story moves onto the shared audit
/// mechanism, and the pipeline that no longer raises audit events of its own.
/// </summary>
/// <remarks>
/// The markings are read off the real controller methods rather than restated, and each audited call
/// runs the real controller, manager and repository in a scope of its own, as a request does, so the
/// event asserted on is the one the shared filter would publish.
/// <para>
/// The database is in-memory and has no transactions, so these tests show what each event carries, not
/// that an Update's property changes wait for the handler's transaction to commit. That half is the
/// shared interceptor's and is covered with it.
/// </para>
/// </remarks>
[Collection(IntegrationTestCollection.Name)]
[Trait("Category", "IntegrationTests")]
public sealed class QueryDispatchAuditTests : IDisposable
{
    private const string CallerEmail = "querydispatch.admin@example.org";
    private const string Resource = "QueryDispatchConfiguration";
    private const string FacilityRouteKey = "facilityId";

    private readonly IHost _host;
    private readonly TenantIntegrationTestFixture.RecordingAuditProducer _auditProducer;
    private readonly string _facilityId = "AuditFacility" + Guid.NewGuid().ToString("N");

    public QueryDispatchAuditTests()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.SetupServiceInformation(QueryDispatchConstants.ServiceName, "1.0.0-test");

        // Recording producer, registered before AddLinkAuditing, whose own producer registration is a
        // TryAdd and so leaves this one in place.
        builder.Services.AddSingleton<TenantIntegrationTestFixture.RecordingAuditProducer>();
        builder.Services.AddSingleton<IProducer<string, AuditEventMessage>>(sp =>
            sp.GetRequiredService<TenantIntegrationTestFixture.RecordingAuditProducer>());

        // As Program.cs does. The audit metrics counter is built on IMeterFactory.
        builder.Services.AddLinkAuditing<QueryDispatchDbContext>();
        builder.Services.AddMetrics();

        var databaseName = $"QueryDispatchAudit_{Guid.NewGuid():N}";
        builder.Services.AddDbContext<QueryDispatchDbContext>((sp, options) =>
        {
            options.UseInMemoryDatabase(databaseName);
            options.ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning));

            // The running service gets this from the shared AddSQLServerEF helper.
            options.AddLinkAuditInterceptor(sp);
        });

        builder.Services.AddTransient<IBaseEntityRepository<ScheduledReportEntity>, DataEntityRepository<ScheduledReportEntity>>();
        builder.Services.AddTransient<IBaseEntityRepository<PatientDispatchEntity>, DataEntityRepository<PatientDispatchEntity>>();
        builder.Services.AddTransient<IBaseEntityRepository<QueryDispatchConfigurationEntity>, DataEntityRepository<QueryDispatchConfigurationEntity>>();
        builder.Services.AddTransient<IDatabase, Database>();
        builder.Services.AddTransient<IQueryDispatchConfigurationManager, QueryDispatchConfigurationManager>();
        builder.Services.AddTransient<IQueryDispatchConfigurationFactory, QueryDispatchConfigurationFactory>();

        var tenant = new Mock<ITenantApiService>();
        tenant.Setup(service => service.CheckFacilityExists(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        builder.Services.AddSingleton(tenant.Object);

        // The delete also removes the facility's Quartz job; there is none here to remove.
        var schedulerFactory = new Mock<ISchedulerFactory>();
        schedulerFactory.Setup(factory => factory.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IScheduler>());
        builder.Services.AddSingleton(schedulerFactory.Object);

        builder.Services.AddLogging(logging => logging.ClearProviders());
        builder.Services.AddTransient<QueryDispatchController>();

        _host = builder.Build();
        _auditProducer = _host.Services.GetRequiredService<TenantIntegrationTestFixture.RecordingAuditProducer>();
    }

    public void Dispose() => _host.Dispose();

    // ---- the markings ----

    [Fact]
    public void TheThreeConfigurationEndpoints_AreMarkedAsTheStorysRowsSay()
    {
        AssertMarked(nameof(QueryDispatchController.CreateQueryDispatchConfigurationAsync), AuditEventType.Create);
        AssertMarked(nameof(QueryDispatchController.UpdateQueryDispatchConfiguration), AuditEventType.Update);
        AssertMarked(nameof(QueryDispatchController.DeleteQueryDispatchConfiguration), AuditEventType.Delete);
    }

    /// <summary>The ADR gives QueryDispatch no Query row, so the read stays unmarked.</summary>
    [Fact]
    public void TheConfigurationGet_IsNotMarked()
    {
        var get = typeof(QueryDispatchController).GetMethod(nameof(QueryDispatchController.GetFacilityConfiguration))!;

        Assert.Null(get.GetCustomAttribute<AuditableAttribute>());
    }

    // ---- create ----

    [Fact]
    public async Task Post_PublishesACreateEventNamingTheConfigurationAndItsFacility()
    {
        await Request(nameof(QueryDispatchController.CreateQueryDispatchConfigurationAsync), new(),
            controller => controller.CreateQueryDispatchConfigurationAsync(AModel("PT1H", _facilityId), CancellationToken.None));

        var published = Assert.Single(Events());
        var config = await TheStoredConfigAsync();

        Assert.Equal(AuditEventType.Create, published.Value.Action);
        Assert.Equal(Resource, published.Value.Resource);
        Assert.Equal(QueryDispatchConstants.ServiceName, published.Value.ServiceName);
        Assert.Equal(CallerEmail, published.Value.User);
        Assert.Null(published.Value.Notes);
        Assert.Null(published.Value.PropertyChanges);

        //the configuration's own id, which the handler supplies because no route carries it - never
        //the facility it belongs to.
        Assert.Equal(config.Id, published.Value.ResourceId);
        Assert.NotEqual(_facilityId, published.Value.ResourceId);

        //the facility arrives in the body on this route, and is also the Kafka key.
        Assert.Equal(_facilityId, published.Value.FacilityId);
        Assert.Equal(_facilityId, published.Key);
    }

    [Fact]
    public async Task Post_ForAFacilityThatAlreadyHasOne_IsRefusedAndPublishesNothing()
    {
        await AStoredConfigAsync("PT1H");

        var result = await Request(nameof(QueryDispatchController.CreateQueryDispatchConfigurationAsync), new(),
            controller => controller.CreateQueryDispatchConfigurationAsync(AModel("PT2H", _facilityId), CancellationToken.None));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(Events());
    }

    // ---- update ----

    [Fact]
    public async Task Put_PublishesAnUpdateEventWithTheOldAndNewSchedules()
    {
        var config = await AStoredConfigAsync("PT1H");

        await Request(nameof(QueryDispatchController.UpdateQueryDispatchConfiguration), FacilityRoute(),
            controller => controller.UpdateQueryDispatchConfiguration(_facilityId, AModel("PT2H"), CancellationToken.None));

        var published = TheEvent();
        Assert.Equal(AuditEventType.Update, published.Action);
        Assert.Equal(Resource, published.Resource);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Equal(CallerEmail, published.User);
        Assert.Null(published.Notes);

        //the schedules are one JSON column, so the change is one entry holding the stored form before
        //and after - see dev-docs/auditing-known-limits.md. The modify timestamp is not reported.
        var changed = Assert.Single(published.PropertyChanges!);
        Assert.Equal(nameof(QueryDispatchConfigurationEntity.DispatchSchedules), changed.PropertyName);
        Assert.Contains("PT1H", changed.InitialPropertyValue);
        Assert.DoesNotContain("PT2H", changed.InitialPropertyValue);
        Assert.Contains("PT2H", changed.NewPropertyValue);
        Assert.DoesNotContain("PT1H", changed.NewPropertyValue);

        Assert.Equal("PT2H", Assert.Single((await TheStoredConfigAsync()).DispatchSchedules).Duration);
    }

    /// <summary>
    /// The request succeeded, so it is recorded, but a schedule replaced with an equal one is not
    /// reported as a change.
    /// </summary>
    [Fact]
    public async Task Put_ThatChangesNothing_PublishesAnUpdateEventWithNoPropertyChanges()
    {
        var config = await AStoredConfigAsync("PT1H");

        await Request(nameof(QueryDispatchController.UpdateQueryDispatchConfiguration), FacilityRoute(),
            controller => controller.UpdateQueryDispatchConfiguration(_facilityId, AModel("PT1H"), CancellationToken.None));

        var published = TheEvent();
        Assert.Equal(AuditEventType.Update, published.Action);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.True(published.PropertyChanges is null or { Count: 0 });
    }

    /// <summary>
    /// A PUT for a facility with no configuration creates one and answers 201, so the event reports
    /// what happened rather than which verb was used.
    /// </summary>
    [Fact]
    public async Task Put_ForAFacilityWithNone_ReportsACreateNamingTheNewConfiguration()
    {
        var result = await Request(nameof(QueryDispatchController.UpdateQueryDispatchConfiguration), FacilityRoute(),
            controller => controller.UpdateQueryDispatchConfiguration(_facilityId, AModel("PT1H"), CancellationToken.None));

        Assert.IsType<CreatedResult>(result);

        var published = TheEvent();
        Assert.Equal(AuditEventType.Create, published.Action);
        Assert.Equal((await TheStoredConfigAsync()).Id, published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Null(published.Notes);
        Assert.Null(published.PropertyChanges);
    }

    // ---- delete ----

    [Fact]
    public async Task Delete_PublishesADeleteEventNamingTheConfigurationItRemoved()
    {
        var config = await AStoredConfigAsync("PT1H");

        await Request(nameof(QueryDispatchController.DeleteQueryDispatchConfiguration), FacilityRoute(),
            controller => controller.DeleteQueryDispatchConfiguration(_facilityId, CancellationToken.None));

        var published = TheEvent();
        Assert.Equal(AuditEventType.Delete, published.Action);
        Assert.Equal(Resource, published.Resource);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.NotEqual(_facilityId, published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Equal(CallerEmail, published.User);
        Assert.Null(published.Notes);
        Assert.Null(published.PropertyChanges);

        Assert.Empty(await StoredConfigsAsync());
    }

    /// <summary>
    /// The endpoint answers 204 whether or not the facility had a configuration, and the mechanism
    /// records every successful response. The event names no row rather than falling back to the
    /// facility. The hand-built sender this replaces published nothing here.
    /// </summary>
    [Fact]
    public async Task Delete_ForAFacilityWithNone_PublishesADeleteEventNamingNoRow()
    {
        var result = await Request(nameof(QueryDispatchController.DeleteQueryDispatchConfiguration), FacilityRoute(),
            controller => controller.DeleteQueryDispatchConfiguration(_facilityId, CancellationToken.None));

        Assert.IsType<NoContentResult>(result);

        var published = TheEvent();
        Assert.Equal(AuditEventType.Delete, published.Action);
        Assert.Null(published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
    }

    // ---- refused requests ----

    [Fact]
    public async Task Post_WithAnInvalidDuration_IsRefusedAndPublishesNothing()
    {
        var result = await Request(nameof(QueryDispatchController.CreateQueryDispatchConfigurationAsync), new(),
            controller => controller.CreateQueryDispatchConfigurationAsync(AModel("one hour", _facilityId), CancellationToken.None));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(Events());
        Assert.Empty(await StoredConfigsAsync());
    }

    [Fact]
    public async Task Put_WithAnInvalidDuration_IsRefusedAndPublishesNothing()
    {
        await AStoredConfigAsync("PT1H");

        var result = await Request(nameof(QueryDispatchController.UpdateQueryDispatchConfiguration), FacilityRoute(),
            controller => controller.UpdateQueryDispatchConfiguration(_facilityId, AModel("one hour"), CancellationToken.None));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(Events());
        Assert.Equal("PT1H", Assert.Single((await TheStoredConfigAsync()).DispatchSchedules).Duration);
    }

    // ---- the pipeline ----

    /// <summary>
    /// The patient dispatch and scheduled report managers, the dispatch job and the two Kafka listeners
    /// each took an audit producer and published events of their own. Nothing in the service holds one
    /// now, so a patient event, a scheduled report and the dispatch job have nothing to publish through.
    /// </summary>
    [Fact]
    public void NothingInQueryDispatch_HoldsAnAuditProducerOfItsOwn()
    {
        var auditProducer = typeof(IProducer<string, AuditEventMessage>);
        var types = typeof(QueryDispatchController).Assembly.GetTypes();

        var takesIt = types
            .SelectMany(type => type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(constructor => constructor.GetParameters().Any(parameter => parameter.ParameterType == auditProducer))
            .Select(constructor => constructor.DeclaringType!.FullName!)
            .ToList();

        var holdsIt = types
            .SelectMany(type => type.GetFields(BindingFlags.Instance | BindingFlags.Static |
                                               BindingFlags.Public | BindingFlags.NonPublic))
            .Where(field => field.FieldType == auditProducer)
            .Select(field => field.DeclaringType!.FullName!)
            .ToList();

        Assert.Empty(takesIt);
        Assert.Empty(holdsIt);
    }

    // ---- running one audited request ----

    private async Task<IActionResult> Request(string action, RouteValueDictionary routeValues,
        Func<QueryDispatchController, Task<ActionResult<RequestResponse>>> call)
    {
        using var scope = _host.Services.CreateScope();
        var endpoint = new AuditedEndpoint<QueryDispatchController>(
            scope.ServiceProvider.GetRequiredService<QueryDispatchController>(), scope.ServiceProvider, CallerEmail);

        IActionResult? result = null;
        await endpoint.RunAsync(action, routeValues, async () =>
            result = AuditedEndpoint<QueryDispatchController>.Unwrap(await call(endpoint.Controller)));

        return result!;
    }

    private RouteValueDictionary FacilityRoute() => new() { [FacilityRouteKey] = _facilityId };

    private static void AssertMarked(string action, AuditEventType expectedAction)
    {
        var attribute = AuditedEndpoint<QueryDispatchController>.AttributeOn(action);

        Assert.Equal(expectedAction, attribute.Action);
        Assert.Equal(Resource, attribute.Resource);

        //the story's rows say to remove the notes the hand-built events carried
        Assert.Null(attribute.Notes);
    }

    // ---- helpers ----

    private List<(string Key, AuditEventMessage Value)> Events() => _auditProducer.Produced.ToList();

    private AuditEventMessage TheEvent() => Assert.Single(Events()).Value;

    private static QueryDispatchConfiguration AModel(string duration, string? facilityId = null) => new()
    {
        FacilityId = facilityId,
        DispatchSchedules = [new DispatchSchedule { Event = QueryDispatchConstants.EventType.Discharge, Duration = duration }]
    };

    private async Task<QueryDispatchConfigurationEntity> AStoredConfigAsync(string duration)
    {
        using var scope = _host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QueryDispatchDbContext>();

        var config = new QueryDispatchConfigurationEntity
        {
            Id = Guid.NewGuid().ToString(),
            FacilityId = _facilityId,
            CreateDate = DateTime.UtcNow,
            DispatchSchedules = [new DispatchSchedule { Event = QueryDispatchConstants.EventType.Discharge, Duration = duration }]
        };
        db.QueryDispatchConfigurations.Add(config);
        await db.SaveChangesAsync();

        return config;
    }

    private async Task<QueryDispatchConfigurationEntity> TheStoredConfigAsync() => Assert.Single(await StoredConfigsAsync());

    private async Task<List<QueryDispatchConfigurationEntity>> StoredConfigsAsync()
    {
        using var scope = _host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QueryDispatchDbContext>();

        return await db.QueryDispatchConfigurations.AsNoTracking()
            .Where(config => config.FacilityId == _facilityId)
            .ToListAsync();
    }
}
