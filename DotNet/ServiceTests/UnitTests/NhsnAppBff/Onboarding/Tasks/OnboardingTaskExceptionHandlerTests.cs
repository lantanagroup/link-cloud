using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class OnboardingTaskExceptionHandlerTests
{
    private readonly Mock<IProblemDetailsService> _problemDetailsService = new();
    private ProblemDetailsContext? _written;

    public OnboardingTaskExceptionHandlerTests()
    {
        _problemDetailsService.Setup(s => s.TryWriteAsync(It.IsAny<ProblemDetailsContext>()))
            .Callback<ProblemDetailsContext>(context => _written = context)
            .ReturnsAsync(true);
    }

    [Fact]
    public async Task Validation_Writes422WithTheFieldErrors()
    {
        var handler = new OnboardingTaskValidationExceptionHandler(_problemDetailsService.Object);
        var context = new DefaultHttpContext();
        var exception = new OnboardingTaskValidationException(OnboardingTaskKey.Server,
            new Dictionary<string, string[]> { ["fhirServerBaseUrl"] = [OnboardingTaskErrorCodes.InvalidUrl] });

        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        _written!.ProblemDetails.Should().BeOfType<HttpValidationProblemDetails>()
            .Which.Errors.Should().ContainKey("fhirServerBaseUrl");
    }

    [Fact]
    public async Task Concurrency_Writes412()
    {
        var handler = new OnboardingTaskConcurrencyExceptionHandler(_problemDetailsService.Object);
        var context = new DefaultHttpContext();

        var handled = await handler.TryHandleAsync(context,
            new OnboardingTaskConcurrencyException(TaskRows.FacilityId, OnboardingTaskKey.Server), CancellationToken.None);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status412PreconditionFailed);
        _written!.ProblemDetails.Status.Should().Be(StatusCodes.Status412PreconditionFailed);
    }

    // The English message names the facility; only the code reaches the browser.
    [Fact]
    public async Task State_Writes409WithTheErrorCodeButNotTheMessage()
    {
        var handler = new OnboardingTaskStateExceptionHandler(_problemDetailsService.Object);
        var context = new DefaultHttpContext();
        var exception = new OnboardingTaskStateException(TaskRows.FacilityId, OnboardingTaskKey.Poi,
            OnboardingTaskErrorCodes.CensusPullRequired, "internal detail for FAC-001");

        await handler.TryHandleAsync(context, exception, CancellationToken.None);

        context.Response.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        _written!.ProblemDetails.Extensions[OnboardingTaskProblemText.ErrorCodeExtension]
            .Should().Be(OnboardingTaskErrorCodes.CensusPullRequired);
        _written.ProblemDetails.Detail.Should().BeNull();
        _written.ProblemDetails.Title.Should().NotContain(TaskRows.FacilityId);
    }

    [Fact]
    public async Task AdminRequired_Writes403()
    {
        var handler = new FacilityAdminRequiredExceptionHandler(_problemDetailsService.Object);
        var context = new DefaultHttpContext();

        await handler.TryHandleAsync(context, new FacilityAdminRequiredException(TaskRows.FacilityId), CancellationToken.None);

        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task EachHandler_IgnoresOtherExceptions()
    {
        IExceptionHandler[] handlers =
        [
            new OnboardingTaskValidationExceptionHandler(_problemDetailsService.Object),
            new OnboardingTaskConcurrencyExceptionHandler(_problemDetailsService.Object),
            new OnboardingTaskStateExceptionHandler(_problemDetailsService.Object),
            new FacilityAdminRequiredExceptionHandler(_problemDetailsService.Object)
        ];

        foreach (var handler in handlers)
        {
            (await handler.TryHandleAsync(new DefaultHttpContext(), new InvalidOperationException(), CancellationToken.None))
                .Should().BeFalse();
        }

        _problemDetailsService.Verify(s => s.TryWriteAsync(It.IsAny<ProblemDetailsContext>()), Times.Never);
    }
}
