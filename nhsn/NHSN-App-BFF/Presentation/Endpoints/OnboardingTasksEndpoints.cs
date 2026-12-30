using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;

// The Phase 2 dashboard and its nine task pages: every task's status, one task's values, the
// auto-save, and the evidence actions (connection test, census pull and review, report completion).
//
// Writes carry the task's RowVersion in If-Match, as returned by the last read or save. Statuses are
// served here rather than on GET /onboarding, which keeps returning the Phase 1 draft envelope for
// cached UI bundles.
public class OnboardingTasksEndpoints : IApi
{
    private const string BasePath = "/api/nhsn-app-bff/onboarding/tasks";
    private const string Tag = "OnboardingTasks";
    private const string TaskRoute = "/{task}";
    private const string IfMatchField = "ifMatch";
    private const string ValuesField = "values";
    private const string WeakETagPrefix = "W/";

    public void RegisterEndpoints(WebApplication app)
    {
        var group = app.MapGroup(BasePath)
            .WithTags(Tag)
            .RequireAuthorization("AuthenticatedUser");

        group.MapGet("/", async (IOnboardingTaskService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetTasksAsync(cancellationToken)))
            .WithName("GetOnboardingTasks")
            .Produces<OnboardingTasksResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("Every onboarding task's status for the authenticated facility.")
            .WithDescription("Statuses are derived on each read from the stored In Progress / Complete state, the " +
                "re-check reason and the prerequisite rules, and read from BFF tables only, so the " +
                "dashboard loads without calling Link.");

        group.MapGet("/details", async (IOnboardingTaskService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetTaskDetailsAsync(cancellationToken)))
            .WithName("GetOnboardingTaskDetails")
            .Produces<OnboardingTaskDetailsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithSummary("Every available auto-saved task's values, RowVersion and evidence, in one read.")
            .WithDescription("The dashboard's task lines. Each entry is what GET /onboarding/tasks/{task} returns for " +
                "that task; tasks that are not yet available, and Test and Status, are left out. When the Link " +
                "service that owns a complete task's values can't be reached, that task's values are null and " +
                "the other tasks are still returned.");

        group.MapGet(TaskRoute, async (string task, IOnboardingTaskService service, CancellationToken cancellationToken) =>
                TryParseTask(task, out var key)
                    ? Results.Ok(await service.GetTaskAsync(key, cancellationToken))
                    : UnknownTask())
            .WithName("GetOnboardingTask")
            .Produces<OnboardingTaskDetail>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("One onboarding task's values, RowVersion and evidence.")
            .WithDescription("Values come from the task's draft while it is incomplete, otherwise from the Link " +
                "service that owns them (502 if it can't be reached). rowVersion is null until the " +
                "task is first saved; send it as If-Match on the next save.");

        group.MapPut(TaskRoute, async (
                string task,
                [FromBody] JsonElement values,
                HttpRequest request,
                IOnboardingTaskService service,
                CancellationToken cancellationToken) =>
            {
                if (!TryParseTask(task, out var key))
                {
                    return UnknownTask();
                }

                var errors = new Dictionary<string, string[]>();
                var ifMatch = ReadIfMatch(request, errors);
                if (values.ValueKind != JsonValueKind.Object)
                {
                    errors[ValuesField] = [OnboardingTaskErrorCodes.InvalidFormat];
                }

                if (errors.Count > 0)
                {
                    return Results.ValidationProblem(errors);
                }

                return Results.Accepted(value: await service.SaveTaskAsync(key, values, ifMatch, cancellationToken));
            })
            .WithName("SaveOnboardingTask")
            .Produces<TaskSaved>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("Auto-save one onboarding task.")
            .WithDescription("Called by the UI's debounced auto-save. A value in a bad format returns 422 with field " +
                "errors and saves nothing. Incomplete values are stored as a draft and Link is not " +
                "called. Complete values are written to the owning Link service and the task is marked " +
                "Complete in the same save; a Link failure (502) changes nothing, and resending the same " +
                "values is safe. Changing a Complete task's values resets the Complete tasks that depend " +
                "on it. If-Match must carry the task's current RowVersion (omit it only before the first " +
                "save): 412 means another tab or person saved first. 409 means the task isn't available " +
                "or another save for this facility is in flight.");

        group.MapPost("/server/test-connection", async (HttpRequest request, IOnboardingTaskService service, CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                var ifMatch = ReadIfMatch(request, errors);
                return errors.Count > 0
                    ? Results.ValidationProblem(errors)
                    : Results.Ok(await service.TestServerConnectionAsync(ifMatch, cancellationToken));
            })
            .WithName("TestOnboardingServerConnection")
            .Produces<ConnectionTestResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("Test the saved Server Connection values.")
            .WithDescription("Tests the values last saved for the task and records the result against their hash. " +
                "A failed test is a 200 with result.success=false. Returns the new RowVersion; send a " +
                "forced auto-save with it straight after, which is the save that completes the task.");

        group.MapPost("/poi/census-pull", async (HttpRequest request, IOnboardingTaskService service, CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                var ifMatch = ReadIfMatch(request, errors);
                return errors.Count > 0
                    ? Results.ValidationProblem(errors)
                    : Results.Ok(await service.PullCensusAsync(ifMatch, cancellationToken));
            })
            .WithName("PullOnboardingCensus")
            .Produces<CensusPullResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("Pull the census for the saved Patient of Interest List ids.")
            .WithDescription("Writes the six saved list ids to Data Acquisition (it can only read lists it has " +
                "configured; they stay inert until enrollment arms Census), reads every list, and records " +
                "whether all six were found for these ids. A list that can't be read is a 200 with " +
                "allListsFound=false and failedListKey. Clears any earlier review answer.");

        group.MapPost("/poi/sftp-validation", async (
                SftpCredentialsRequest credentials,
                HttpRequest request,
                IOnboardingTaskService service,
                CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                var ifMatch = ReadIfMatch(request, errors);
                if (!FieldValidationRules.IsValidSftpCredential(credentials.Username))
                {
                    errors[OnboardingTaskErrorCodes.UsernameField] = [OnboardingTaskErrorCodes.InvalidFormat];
                }

                if (!FieldValidationRules.IsValidSftpCredential(credentials.Password))
                {
                    errors[OnboardingTaskErrorCodes.PasswordField] = [OnboardingTaskErrorCodes.InvalidFormat];
                }

                return errors.Count > 0
                    ? Results.ValidationProblem(errors)
                    : Results.Ok(await service.ValidateCernerCensusAsync(credentials, ifMatch, cancellationToken));
            })
            .WithName("ValidateOnboardingCernerCensus")
            .Produces<CernerCensusResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("Validate the Cerner census files with the typed SFTP credentials.")
            .WithDescription("Reads the census files with the typed credentials and records what was read; the SFTP " +
                "location and credentials are saved only when the connection succeeds. A connection that fails is a 200 with result.success=false; a file with no " +
                "patients is listed as not readable. The credentials are never stored by the BFF or returned. " +
                "Clears any earlier review answer.");

        group.MapPost("/poi/census-review", async (
                CensusReviewRequest review,
                HttpRequest request,
                IOnboardingTaskService service,
                CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                var ifMatch = ReadIfMatch(request, errors);
                return errors.Count > 0
                    ? Results.ValidationProblem(errors)
                    : Results.Ok(await service.ReviewCensusAsync(review.Answer, review.UsernameHash, ifMatch, cancellationToken));
            })
            .WithName("ReviewOnboardingCensus")
            .Produces<TaskSaved>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .WithSummary("Record the reviewer's answer to the latest census pull.")
            .WithDescription("Valid, DoesNotMatch or NeedsApprover. Only Valid, on a pull that found all six lists for " +
                "the current ids, lets the task complete; the forced auto-save sent straight after does. " +
                "Also appends a census-accuracy acknowledgement.");

        group.MapPost($"{TaskRoute}/completion", async (string task, IOnboardingTaskService service, CancellationToken cancellationToken) =>
                TryParseTask(task, out var key)
                    ? Results.Ok(await service.CompleteTaskAsync(key, cancellationToken))
                    : UnknownTask())
            .WithName("CompleteOnboardingTask")
            .Produces<TaskSaved>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithSummary("Complete Test FHIR Reports or FHIR Report Status.")
            .WithDescription("test completes once a report exists (call it after Generate Report succeeds); status " +
                "once at least one report's latest accuracy acknowledgement accepts it (call it on Next). " +
                "Idempotent. Every other task completes through its own auto-save and answers 409.");
    }

    // A {task} that names no task: a ProblemDetails 404 carrying errorCode unknownTask, like every
    // other error these routes send, rather than an empty body.
    internal static IResult UnknownTask() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: OnboardingTaskProblemText.UnknownTaskTitle,
        extensions: new Dictionary<string, object?>
        {
            [OnboardingTaskProblemText.ErrorCodeExtension] = OnboardingTaskErrorCodes.UnknownTask
        });

    // Names only, case-insensitive: Enum.TryParse alone would also accept "3" or "Server,Poi".
    private static bool TryParseTask(string value, out OnboardingTaskKey task)
    {
        var name = Enum.GetNames<OnboardingTaskKey>()
            .FirstOrDefault(candidate => string.Equals(candidate, value, StringComparison.OrdinalIgnoreCase));

        task = name is null ? default : Enum.Parse<OnboardingTaskKey>(name);
        return name is not null;
    }

    // The RowVersion from If-Match, quoted or not. Null when absent, which is valid only before a
    // task's first save; the service decides that.
    private static byte[]? ReadIfMatch(HttpRequest request, Dictionary<string, string[]> errors)
    {
        var raw = request.Headers[HeaderNames.IfMatch].ToString().Trim();
        if (raw.Length == 0)
        {
            return null;
        }

        if (raw.StartsWith(WeakETagPrefix, StringComparison.Ordinal))
        {
            raw = raw[WeakETagPrefix.Length..];
        }

        var token = raw.Trim('"');
        var buffer = new byte[token.Length];
        if (Convert.TryFromBase64String(token, buffer, out var length) && length > 0)
        {
            return buffer[..length];
        }

        errors[IfMatchField] = [OnboardingTaskErrorCodes.InvalidFormat];
        return null;
    }
}
