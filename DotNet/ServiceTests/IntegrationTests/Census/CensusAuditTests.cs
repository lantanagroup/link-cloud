using Census.Controllers;
using Census.Domain.Entities;
using IntegrationTests.Tenant;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Models.Payloads.Fhir.List;
using LantanaGroup.Link.Census.Controllers;
using LantanaGroup.Link.Census.Domain.Context;
using LantanaGroup.Link.Census.Domain.Entities.POI;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Census;

/// <summary>
/// LEGLINK-1342: the seven Census endpoints the story marks auditable - the five census configuration
/// endpoints and the two that delete patient events by hand - and the view rebuild it leaves alone.
/// </summary>
/// <remarks>
/// The markings are read off the real controller methods rather than restated, so a story row and an
/// endpoint that stop agreeing fail here rather than in QA. Each audited call runs in a scope of its
/// own, as a request does, so what one handler tells the audit context cannot reach the next event.
/// <para>
/// This fixture's database is in-memory and has no transactions, so these tests show what each event
/// carries, not that an Update's property changes wait for the handler's transaction to commit. That
/// half is the shared interceptor's and is covered with it.
/// </para>
/// </remarks>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class CensusAuditTests : IDisposable
{
    private const string CallerEmail = "census.admin@example.org";
    private const string Trigger = "0 0 * * * ?";
    private const string NewTrigger = "0 30 6 * * ?";
    private const string ConfigResource = "CensusConfig";
    private const string EventResource = "PatientEvents";

    private readonly CensusIntegrationTestFixture _fixture;
    private readonly TenantIntegrationTestFixture.RecordingAuditProducer _auditProducer;

    /// <summary>Each test gets a facility of its own, so the rows it leaves cannot reach another.</summary>
    private readonly string _facilityId = "AuditFacility" + Guid.NewGuid().ToString("N");

    public CensusAuditTests(CensusIntegrationTestFixture fixture)
    {
        _fixture = fixture;
        _auditProducer = fixture.ServiceProvider
            .GetRequiredService<TenantIntegrationTestFixture.RecordingAuditProducer>();
        _auditProducer.Clear();
    }

    public void Dispose()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CensusContext>();

        db.CensusConfigs.RemoveRange(db.CensusConfigs.Where(config => config.FacilityID == _facilityId));
        db.PatientEvents.RemoveRange(db.PatientEvents.Where(patientEvent => patientEvent.FacilityId == _facilityId));
        db.PatientEncounters.RemoveRange(db.PatientEncounters.Where(encounter => encounter.FacilityId == _facilityId));
        db.SaveChanges();

        var scheduler = scope.ServiceProvider.GetRequiredService<ISchedulerFactory>()
            .GetScheduler().GetAwaiter().GetResult();
        scheduler.DeleteJob(new JobKey($"{_facilityId}-PatientCensusScheduled", "PatientCensusScheduled"))
            .GetAwaiter().GetResult();

        _auditProducer.Clear();
    }

    // ---- the markings ----

    /// <summary>
    /// The story's five census configuration rows. Only the two job endpoints carry a note.
    /// </summary>
    [Fact]
    public void TheCensusConfigEndpoints_AreMarkedAsTheStorysRowsSay()
    {
        AssertMarked<CensusConfigController>(nameof(CensusConfigController.Create),
            AuditEventType.Create, ConfigResource, notes: null);
        AssertMarked<CensusConfigController>(nameof(CensusConfigController.Put),
            AuditEventType.Update, ConfigResource, notes: null);
        AssertMarked<CensusConfigController>(nameof(CensusConfigController.Delete),
            AuditEventType.Delete, ConfigResource, notes: null);
        AssertMarked<CensusConfigController>(nameof(CensusConfigController.DisableFacilityJobs),
            AuditEventType.Delete, ConfigResource, notes: "Job Deleted");
        AssertMarked<CensusConfigController>(nameof(CensusConfigController.EnableFacilityJobs),
            AuditEventType.Restore, ConfigResource, notes: "Job Restore");
    }

    [Fact]
    public void ThePatientEventEndpoints_AreMarkedAsTheStorysRowsSay()
    {
        AssertMarked<PatientEventsController>(nameof(PatientEventsController.DeletePatientEvent),
            AuditEventType.Delete, EventResource, notes: null);
        AssertMarked<PatientEventsController>(nameof(PatientEventsController.DeletePatientEventsByCorrelation),
            AuditEventType.Delete, EventResource, notes: "Visit deleted");
    }

    /// <summary>
    /// The ADR's patient-encounters row asks for a Restore with a note naming an id, an event type and
    /// a date. The only POST there rebuilds the materialised view from a facility and a correlation id:
    /// it restores nothing and has none of those values, so it stays unmarked until the row is
    /// corrected.
    /// </summary>
    [Fact]
    public void TheMaterialisedViewRebuild_IsNotMarked()
    {
        var rebuild = typeof(PatientEncountersController)
            .GetMethod(nameof(PatientEncountersController.RebuildMaterializedView))!;

        Assert.Null(rebuild.GetCustomAttribute<AuditableAttribute>());
    }

    // ---- census configuration ----

    [Fact]
    public async Task PostCensusConfig_PublishesACreateEventNamingTheConfigurationAndItsFacility()
    {
        await ConfigRequest(nameof(CensusConfigController.Create), new(),
            controller => controller.Create(AConfig(Trigger)));

        var published = Assert.Single(Events(ConfigResource));
        var config = await TheStoredConfigAsync();

        Assert.Equal(AuditEventType.Create, published.Value.Action);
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
    public async Task PutCensusConfig_PublishesAnUpdateEventListingTheOldAndNewTrigger()
    {
        var config = await AStoredConfigAsync();

        await ConfigRequest(nameof(CensusConfigController.Put), Route("facilityId", _facilityId),
            controller => controller.Put(AConfig(NewTrigger), _facilityId));

        var published = TheConfigEvent();
        Assert.Equal(AuditEventType.Update, published.Action);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Equal(CallerEmail, published.User);
        Assert.Null(published.Notes);

        var changed = Assert.Single(published.PropertyChanges!,
            change => change.PropertyName == nameof(CensusConfigEntity.ScheduledTrigger));
        Assert.Equal(Trigger, changed.InitialPropertyValue);
        Assert.Equal(NewTrigger, changed.NewPropertyValue);

        //the modify timestamp moves on every save and says nothing a reader wants.
        Assert.DoesNotContain(published.PropertyChanges!,
            change => change.PropertyName == nameof(CensusConfigEntity.ModifyDate));
    }

    /// <summary>
    /// The PUT writes two columns, the trigger and the enabled flag, and the event has to list every
    /// one that changed - a change the event leaves out cannot be seen by reading the event.
    /// </summary>
    [Fact]
    public async Task PutCensusConfig_ThatAlsoSwitchesItOff_ListsBothChanges()
    {
        await AStoredConfigAsync();

        await ConfigRequest(nameof(CensusConfigController.Put), Route("facilityId", _facilityId),
            controller => controller.Put(AConfig(NewTrigger, enabled: false), _facilityId));

        var changes = TheConfigEvent().PropertyChanges!;
        Assert.Equal(
            [nameof(CensusConfigEntity.Enabled), nameof(CensusConfigEntity.ScheduledTrigger)],
            changes.Select(change => change.PropertyName).Order());

        var enabled = changes.Single(change => change.PropertyName == nameof(CensusConfigEntity.Enabled));
        Assert.Equal(bool.TrueString, enabled.InitialPropertyValue);
        Assert.Equal(bool.FalseString, enabled.NewPropertyValue);
    }

    /// <summary>
    /// Both write endpoints go through one add-or-update, so each can do the other's job. The event
    /// reports what happened rather than which verb was used.
    /// </summary>
    [Fact]
    public async Task PutCensusConfig_ForAFacilityWithNone_ReportsACreate()
    {
        await ConfigRequest(nameof(CensusConfigController.Put), Route("facilityId", _facilityId),
            controller => controller.Put(AConfig(Trigger), _facilityId));

        var published = TheConfigEvent();
        Assert.Equal(AuditEventType.Create, published.Action);
        Assert.Equal((await TheStoredConfigAsync()).Id, published.ResourceId);
        Assert.Null(published.PropertyChanges);
    }

    [Fact]
    public async Task PostCensusConfig_ForAFacilityThatHasOne_ReportsAnUpdate()
    {
        var config = await AStoredConfigAsync();

        await ConfigRequest(nameof(CensusConfigController.Create), new(),
            controller => controller.Create(AConfig(NewTrigger)));

        var published = TheConfigEvent();
        Assert.Equal(AuditEventType.Update, published.Action);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.Contains(published.PropertyChanges!,
            change => change.PropertyName == nameof(CensusConfigEntity.ScheduledTrigger)
                      && change.NewPropertyValue == NewTrigger);
    }

    [Fact]
    public async Task DeleteCensusConfigJobs_PublishesADeleteEventWithTheJobNote()
    {
        var config = await AStoredConfigAsync();

        await ConfigRequest(nameof(CensusConfigController.DisableFacilityJobs), Route("facilityId", _facilityId),
            controller => controller.DisableFacilityJobs(_facilityId, CancellationToken.None));

        var published = TheConfigEvent();
        Assert.Equal(AuditEventType.Delete, published.Action);
        Assert.Equal("Job Deleted", published.Notes);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Equal(CallerEmail, published.User);

        //the configuration is kept and switched off; only an Update event lists what changed.
        Assert.Null(published.PropertyChanges);
        Assert.False((await TheStoredConfigAsync()).Enabled);
    }

    [Fact]
    public async Task RestoreCensusConfigJobs_PublishesARestoreEventWithTheJobNote()
    {
        var config = await AStoredConfigAsync(enabled: false);

        await ConfigRequest(nameof(CensusConfigController.EnableFacilityJobs), Route("facilityId", _facilityId),
            controller => controller.EnableFacilityJobs(_facilityId, CancellationToken.None));

        var published = TheConfigEvent();
        Assert.Equal(AuditEventType.Restore, published.Action);
        Assert.Equal("Job Restore", published.Notes);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Null(published.PropertyChanges);
        Assert.True((await TheStoredConfigAsync()).Enabled);
    }

    [Fact]
    public async Task DeleteCensusConfig_PublishesADeleteEventNamingTheConfigurationItRemoved()
    {
        var config = await AStoredConfigAsync();

        await ConfigRequest(nameof(CensusConfigController.Delete), Route("facilityId", _facilityId),
            controller => controller.Delete(_facilityId));

        var published = TheConfigEvent();
        Assert.Equal(AuditEventType.Delete, published.Action);
        Assert.Equal(config.Id, published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Equal(CallerEmail, published.User);
        Assert.Null(published.Notes);
        Assert.Empty(await StoredConfigsAsync());
    }

    /// <summary>
    /// The endpoint answers 202 whether or not the facility had a configuration, so an event is
    /// published either way. With no row there is no id to give, and the facility is never used in
    /// its place.
    /// </summary>
    [Fact]
    public async Task DeleteCensusConfig_ForAFacilityWithNone_NamesNoRow()
    {
        await ConfigRequest(nameof(CensusConfigController.Delete), Route("facilityId", _facilityId),
            controller => controller.Delete(_facilityId));

        var published = TheConfigEvent();
        Assert.Equal(AuditEventType.Delete, published.Action);
        Assert.Null(published.ResourceId);
        Assert.Equal(_facilityId, published.FacilityId);
    }

    // ---- patient events ----

    [Fact]
    public async Task DeletePatientEvent_PublishesADeleteEventNamingTheEventAndThePatient()
    {
        var patientId = APatient();
        var admit = await AnAdmitAsync(patientId, Guid.NewGuid().ToString());

        await EventRequest(nameof(PatientEventsController.DeletePatientEvent), Route("id", admit.Id),
            controller => controller.DeletePatientEvent(admit.Id, CancellationToken.None));

        var published = Assert.Single(Events(EventResource));
        Assert.Equal(AuditEventType.Delete, published.Value.Action);
        Assert.Equal(admit.Id, published.Value.ResourceId);
        Assert.Equal(CallerEmail, published.Value.User);
        Assert.Null(published.Value.Notes);

        //neither is in the route: the handler reads them off the row before the delete takes it.
        Assert.Equal(patientId, published.Value.PatientId);
        Assert.Equal(_facilityId, published.Value.FacilityId);
        Assert.Equal(_facilityId, published.Key);

        Assert.Empty(await StoredEventsAsync());
    }

    [Fact]
    public async Task DeletePatientEvent_ThatDoesNotExist_AnswersNotFoundAndPublishesNothing()
    {
        var missing = Guid.NewGuid().ToString();
        IActionResult? result = null;

        await EventRequest(nameof(PatientEventsController.DeletePatientEvent), Route("id", missing),
            async controller => result = await controller.DeletePatientEvent(missing, CancellationToken.None));

        Assert.IsType<NotFoundObjectResult>(result);
        Assert.Empty(_auditProducer.Produced);
    }

    [Fact]
    public async Task DeleteVisit_PublishesOneDeleteEventWithTheVisitNoteAndThePatient()
    {
        var patientId = APatient();
        var correlationId = Guid.NewGuid().ToString();
        await AnAdmitAsync(patientId, correlationId);
        await ADischargeAsync(patientId, correlationId);

        await EventRequest(nameof(PatientEventsController.DeletePatientEventsByCorrelation),
            Route("correlationId", correlationId),
            controller => controller.DeletePatientEventsByCorrelation(correlationId, CancellationToken.None));

        var published = Assert.Single(Events(EventResource)).Value;
        Assert.Equal(AuditEventType.Delete, published.Action);
        Assert.Equal("Visit deleted", published.Notes);
        Assert.Equal(patientId, published.PatientId);
        Assert.Equal(_facilityId, published.FacilityId);
        Assert.Equal(CallerEmail, published.User);

        //a visit is several rows, so the event names none of them, and never the facility instead.
        Assert.Null(published.ResourceId);
        Assert.Empty(await StoredEventsAsync());
    }

    /// <summary>
    /// A patient merge leaves a visit's events under more than one patient id. The event carries one,
    /// and it is the id on the most recent event.
    /// </summary>
    [Fact]
    public async Task DeleteVisit_WhoseEventsNameTwoPatients_NamesTheMostRecentOne()
    {
        var correlationId = Guid.NewGuid().ToString();
        var survivingPatientId = APatient();
        await AnAdmitAsync(APatient(), correlationId);
        await ADischargeAsync(survivingPatientId, correlationId);

        await EventRequest(nameof(PatientEventsController.DeletePatientEventsByCorrelation),
            Route("correlationId", correlationId),
            controller => controller.DeletePatientEventsByCorrelation(correlationId, CancellationToken.None));

        Assert.Equal(survivingPatientId, Assert.Single(Events(EventResource)).Value.PatientId);
    }

    /// <summary>
    /// The endpoint answers 202 for a correlation id that matches nothing, so an event is published
    /// with nobody to name. Pinned so that it is a known behaviour rather than a surprise.
    /// </summary>
    [Fact]
    public async Task DeleteVisit_ThatMatchesNoEvents_PublishesAnEventNamingNoOne()
    {
        var correlationId = Guid.NewGuid().ToString();

        await EventRequest(nameof(PatientEventsController.DeletePatientEventsByCorrelation),
            Route("correlationId", correlationId),
            controller => controller.DeletePatientEventsByCorrelation(correlationId, CancellationToken.None));

        var published = Assert.Single(Events(EventResource)).Value;
        Assert.Equal(AuditEventType.Delete, published.Action);
        Assert.Equal("Visit deleted", published.Notes);
        Assert.Null(published.ResourceId);
        Assert.Null(published.PatientId);
        Assert.True(string.IsNullOrEmpty(published.FacilityId));
    }

    // ---- running one audited request ----

    private async Task ConfigRequest(string action, RouteValueDictionary routeValues,
        Func<CensusConfigController, Task<IActionResult>> call)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var endpoint = new AuditedEndpoint<CensusConfigController>(
            scope.ServiceProvider.GetRequiredService<CensusConfigController>(), scope.ServiceProvider, CallerEmail);

        await endpoint.RunAsync(action, routeValues, () => call(endpoint.Controller));
    }

    /// <summary>For the PUT, which is declared as <see cref="ActionResult{TValue}"/>.</summary>
    private Task ConfigRequest(string action, RouteValueDictionary routeValues,
        Func<CensusConfigController, Task<ActionResult<CensusConfigModel>>> call) =>
        ConfigRequest(action, routeValues,
            async controller => AuditedEndpoint<CensusConfigController>.Unwrap(await call(controller)));

    private async Task EventRequest(string action, RouteValueDictionary routeValues,
        Func<PatientEventsController, Task<IActionResult>> call)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var endpoint = new AuditedEndpoint<PatientEventsController>(
            scope.ServiceProvider.GetRequiredService<PatientEventsController>(), scope.ServiceProvider, CallerEmail);

        await endpoint.RunAsync(action, routeValues, () => call(endpoint.Controller));
    }

    private static RouteValueDictionary Route(string key, string value) => new() { [key] = value };

    private static void AssertMarked<TController>(string action, AuditEventType expectedAction,
        string expectedResource, string? notes) where TController : ControllerBase
    {
        var attribute = AuditedEndpoint<TController>.AttributeOn(action);

        Assert.Equal(expectedAction, attribute.Action);
        Assert.Equal(expectedResource, attribute.Resource);
        Assert.Equal(notes, attribute.Notes);
    }

    // ---- fixture helpers ----

    private List<(string Key, AuditEventMessage Value)> Events(string resource) =>
        _auditProducer.Produced.Where(produced => produced.Value.Resource == resource).ToList();

    private AuditEventMessage TheConfigEvent() => Assert.Single(Events(ConfigResource)).Value;

    private CensusConfigModel AConfig(string trigger, bool enabled = true) => new()
    {
        FacilityId = _facilityId,
        ScheduledTrigger = trigger,
        Enabled = enabled
    };

    private static string APatient() => "Patient" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// A configuration created through the endpoint, as an admin would. The event that publishes is
    /// cleared, so a test sees only its own.
    /// </summary>
    private async Task<CensusConfigEntity> AStoredConfigAsync(bool enabled = true)
    {
        await ConfigRequest(nameof(CensusConfigController.Create), new(),
            controller => controller.Create(AConfig(Trigger, enabled)));
        _auditProducer.Clear();

        return await TheStoredConfigAsync();
    }

    private async Task<CensusConfigEntity> TheStoredConfigAsync() => Assert.Single(await StoredConfigsAsync());

    private async Task<List<CensusConfigEntity>> StoredConfigsAsync()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<CensusContext>().CensusConfigs
            .AsNoTracking()
            .Where(config => config.FacilityID == _facilityId)
            .ToListAsync();
    }

    private async Task<List<PatientEvent>> StoredEventsAsync()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<CensusContext>().PatientEvents
            .AsNoTracking()
            .Where(patientEvent => patientEvent.FacilityId == _facilityId)
            .ToListAsync();
    }

    /// <summary>Seeded directly: the event is a precondition here, not the thing under test.</summary>
    private Task<PatientEvent> AnAdmitAsync(string patientId, string correlationId) =>
        AnEventAsync(new FHIRListAdmitPayload(patientId, DateTime.UtcNow.AddDays(-2))
            .CreatePatientEvent(_facilityId, correlationId));

    private Task<PatientEvent> ADischargeAsync(string patientId, string correlationId) =>
        AnEventAsync(new FHIRListDischargePayload(patientId, DateTime.UtcNow.AddDays(-1))
            .CreatePatientEvent(_facilityId, correlationId));

    private async Task<PatientEvent> AnEventAsync(PatientEvent patientEvent)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CensusContext>();

        await db.PatientEvents.AddAsync(patientEvent);
        await db.SaveChangesAsync();

        return patientEvent;
    }
}
