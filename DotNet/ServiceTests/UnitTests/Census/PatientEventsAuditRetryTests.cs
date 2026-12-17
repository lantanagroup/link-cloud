using LantanaGroup.Link.Census.Controllers;
using LantanaGroup.Link.Census.Domain.Entities.POI;
using LantanaGroup.Link.Census.Domain.Managers;
using LantanaGroup.Link.Census.Domain.Queries;
using LantanaGroup.Link.Shared.Application.Auditing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.ServiceTests.UnitTests.Census;

public class PatientEventsAuditRetryTests
{
    /// <summary>
    /// A visit delete whose first attempt rolls back is retried. If someone else removed the visit
    /// in between, the attempt that commits deletes nothing - and the event must then name no one,
    /// as it does for a visit that never matched, rather than the patient the lost attempt found.
    /// </summary>
    [Fact]
    public async Task DeleteVisit_WhoseRetryFindsNothing_DoesNotNameThePatientARolledBackAttemptFound()
    {
        const string correlationId = "visit-1";
        var audit = new AuditContext();

        var queries = new Mock<IPatientEventQueries>();
        //stands in for the retrying transaction: the first run is the attempt that rolled back,
        //the second the one that commits.
        queries.Setup(q => q.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task> operation, CancellationToken token) =>
            {
                await operation(token);
                await operation(token);
            });

        IReadOnlyList<PatientEvent> foundByTheLostAttempt =
        [
            new PatientEvent { Id = "event-1", FacilityId = "facility-1", SourcePatientId = "patient-1", CorrelationId = correlationId }
        ];
        IReadOnlyList<PatientEvent> foundByTheRetry = [];
        queries.SetupSequence(q => q.DeletePatientEventByCorrelationId(correlationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(foundByTheLostAttempt)
            .ReturnsAsync(foundByTheRetry);

        var controller = new PatientEventsController(
            NullLogger<PatientEventsController>.Instance,
            Mock.Of<IPatientEventManager>(),
            queries.Object,
            Mock.Of<IPatientEncounterQueries>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    RequestServices = new ServiceCollection()
                        .AddSingleton<IAuditContext>(audit)
                        .BuildServiceProvider()
                }
            }
        };

        var result = await controller.DeletePatientEventsByCorrelation(correlationId, CancellationToken.None);

        Assert.IsType<AcceptedResult>(result);
        Assert.Null(audit.FacilityId);
        Assert.Null(audit.PatientId);
    }
}
