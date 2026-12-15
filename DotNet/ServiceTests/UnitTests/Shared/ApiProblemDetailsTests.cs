using FluentValidation;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Filters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Task = System.Threading.Tasks.Task;
using BffFilters = LantanaGroup.Link.LinkAdmin.BFF.Application.Filters;
using BffProblemDetails = LantanaGroup.Link.LinkAdmin.BFF.Infrastructure.Extensions.ProblemDetailsExtension;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class ApiProblemDetailsTests
{
    [Theory]
    [InlineData("/missing", 404, null)]
    [InlineData("/api/bad-request", 400, "The request is invalid.")]
    [InlineData("/api/unauthorized", 401, null)]
    [InlineData("/api/forbidden", 403, null)]
    [InlineData("/api/conflict", 409, "The resource already exists.")]
    [InlineData("/api/malformed-request", 413, null)]
    [InlineData("/api/exception", 500, "An error occurred in our API. Please use the trace id when requesting assistance.")]
    [InlineData("/api/explicit-error", 500, "An error occurred in our API. Please use the trace id when requesting assistance.")]
    [InlineData("/api/json-error", 500, "An error occurred in our API. Please use the trace id when requesting assistance.")]
    [InlineData("/api/test-mvc/error/false", 500, "An error occurred in our API. Please use the trace id when requesting assistance.")]
    [InlineData("/api/test-mvc/error/true", 500, "A safe explanation.")]
    [InlineData("/api/user-facing-error", 500, "A safe explanation.")]
    [InlineData("/api/upstream-error", 502, "The upstream request failed.")]
    [InlineData("/api/unavailable", 503, null)]
    public async Task Errors_ReturnProblemDetails(string path, int statusCode, string? detail)
    {
        await using var app = await StartApiAsync(useBffOptions: path == "/api/user-facing-error");
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");

        using var response = await client.GetAsync(path);

        Assert.Equal(statusCode, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(statusCode, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
        Assert.Equal(detail, problem.Detail);
        Assert.False(string.IsNullOrWhiteSpace(problem.Extensions["traceId"]?.ToString()));
        Assert.False(problem.Extensions.ContainsKey(ApiProblemDetailsExtensions.UserFacingErrorKey));
        Assert.False(problem.Extensions.ContainsKey("exception"));
        if (statusCode == StatusCodes.Status401Unauthorized)
            Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }

    [Fact]
    public async Task MethodNotAllowed_PreservesAllowHeader()
    {
        await using var app = await StartApiAsync();
        using var client = app.GetTestClient();

        using var response = await client.DeleteAsync("/api/bad-request");

        Assert.Equal(StatusCodes.Status405MethodNotAllowed, (int)response.StatusCode);
        Assert.Equal("GET", Assert.Single(response.Content.Headers.Allow));
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/api/bff-validation")]
    [InlineData("/api/account-validation")]
    public async Task LegacyValidationErrors_RemainAtTheTopLevelOfProblemDetails(string path)
    {
        await using var app = await StartApiAsync();
        using var client = app.GetTestClient();

        using var invalidResponse = await client.PostAsJsonAsync(path, new ValidationRequest(""));
        using var validResponse = await client.PostAsJsonAsync(path, new ValidationRequest("valid"));

        Assert.Equal(StatusCodes.Status400BadRequest, (int)invalidResponse.StatusCode);
        Assert.Equal("application/problem+json", invalidResponse.Content.Headers.ContentType?.MediaType);
        var problem = await invalidResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.False(problem.Extensions.ContainsKey("error"));
        var errors = Assert.IsType<JsonElement>(problem.Extensions["errors"]);
        Assert.Equal("Name is required.", Assert.Single(errors.EnumerateArray()).GetString());
        Assert.Equal(StatusCodes.Status204NoContent, (int)validResponse.StatusCode);
    }

    [Fact]
    public async Task ProblemDetails_UsesBareTraceIdWithLegacyOptions()
    {
        await using var app = await StartApiAsync(useBffOptions: true);
        var options = app.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.ProblemDetailsOptions>>();
        const string traceId = "0123456789abcdef0123456789abcdef";
        using var activity = new Activity("API request").SetIdFormat(ActivityIdFormat.W3C)
            .SetParentId($"00-{traceId}-0123456789abcdef-01").Start();
        var problem = new ProblemDetails { Status = StatusCodes.Status400BadRequest };

        options.Value.CustomizeProblemDetails!(new ProblemDetailsContext
        {
            HttpContext = new DefaultHttpContext(),
            ProblemDetails = problem
        });

        Assert.Equal(traceId, problem.Extensions["traceId"]);
    }

    [Theory]
    [InlineData("/api/nested-validation")]
    [InlineData("/api/test-mvc/validation")]
    public async Task ValidationProblemDetails_PreserveFieldErrors(string path)
    {
        await using var app = await StartApiAsync();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");

        using var response = await client.GetAsync(path);

        Assert.Equal(StatusCodes.Status400BadRequest, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Equal("Name is required.", Assert.Single(problem.Errors["name"]));
        Assert.True(problem.Extensions.ContainsKey("traceId"));
    }

    [Theory]
    [InlineData("/outside/test-mvc/error", 500, "text/plain", "An MVC page error.")]
    [InlineData("/api/protocol-error", 400, "application/json", "{\"error\":\"invalid_request\"}")]
    [InlineData("/api/protocol-empty-error", 404, null, "")]
    public async Task ExcludedResponses_KeepTheirOriginalFormat(string path, int statusCode, string? mediaType, string body)
    {
        await using var app = await StartApiAsync();
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(statusCode, (int)response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false, "application/json")]
    [InlineData(false, "text/plain")]
    [InlineData(true, "application/json")]
    [InlineData(true, "text/plain")]
    public async Task MvcErrors_WriteJsonRegardlessOfRegistrationOrder(bool registerMvcFirst, string accept)
    {
        await using var app = await StartApiAsync(registerMvcFirst: registerMvcFirst);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Accept.ParseAdd(accept);

        using var response = await client.GetAsync("/api/test-mvc/text-error");

        Assert.Equal(StatusCodes.Status400BadRequest, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal("The request is invalid.", problem.Detail);
        Assert.True(problem.Extensions.ContainsKey("traceId"));
    }

    [Theory]
    [InlineData(499, true)]
    [InlineData(500, false)]
    public async Task StructuredErrorDetails_AreOnlyPreservedForClientErrors(int statusCode, bool hasError)
    {
        await using var app = await StartApiAsync();
        using var client = app.GetTestClient();

        using var response = await client.GetAsync($"/api/structured-error/{statusCode}");

        Assert.Equal(statusCode, (int)response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(hasError, problem.Extensions.TryGetValue("error", out var error));
        if (hasError)
            Assert.Equal("failure", Assert.IsType<JsonElement>(error).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(false, "/api/bad-request", 400, "Customized detail.")]
    [InlineData(true, "/api/bad-request", 400, "Customized detail.")]
    [InlineData(false, "/api/json-error", 500, "An error occurred in our API. Please use the trace id when requesting assistance.")]
    [InlineData(true, "/api/json-error", 500, "An error occurred in our API. Please use the trace id when requesting assistance.")]
    public async Task ProblemDetailsWriter_SerializesTheCustomizedProblem(bool replace, string path, int statusCode, string detail)
    {
        await using var app = await StartApiAsync(customizeProblem: context =>
        {
            if (replace)
                context.ProblemDetails = new ProblemDetails();
            context.ProblemDetails.Title = "Customized title";
            context.ProblemDetails.Detail = "Customized detail.";
        });
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(statusCode, (int)response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(statusCode, problem.Status);
        Assert.Equal("Customized title", problem.Title);
        Assert.Equal(detail, problem.Detail);
        Assert.False(string.IsNullOrWhiteSpace(problem.Type));
        Assert.True(problem.Extensions.ContainsKey("traceId"));
    }

    private static async Task<WebApplication> StartApiAsync(bool useBffOptions = false, bool registerMvcFirst = false,
        Action<ProblemDetailsContext>? customizeProblem = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        if (useBffOptions)
            BffProblemDetails.AddBffProblemDetailsService(builder.Services, options => options.Environment = builder.Environment);
        if (customizeProblem is not null)
            builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = customizeProblem);
        if (registerMvcFirst)
            RegisterTestControllers(builder.Services);
        builder.Services.AddApiProblemDetails("/api");
        if (!registerMvcFirst)
            RegisterTestControllers(builder.Services);
        var validator = new InlineValidator<ValidationRequest>();
        validator.RuleFor(request => request.Name).NotEmpty().WithMessage("Name is required.");
        builder.Services.AddSingleton<IValidator<ValidationRequest>>(validator);
        var app = builder.Build();
        app.UseApiProblemDetails();
        app.MapControllers();

        var api = app.MapGroup("/api").WithApiProblemDetails();
        api.MapGet("/bad-request", () => Results.BadRequest("The request is invalid."));
        api.MapGet("/unauthorized", (HttpContext context) =>
        {
            context.Response.Headers.WWWAuthenticate = "Bearer";
            context.Response.ContentLength = 0;
            return Results.Unauthorized();
        });
        api.MapGet("/forbidden", () => Results.StatusCode(StatusCodes.Status403Forbidden));
        api.MapGet("/conflict", () => Results.Conflict("The resource already exists."));
        api.MapGet("/malformed-request", IResult () => throw new BadHttpRequestException("Internal details", 413));
        api.MapGet("/exception", IResult () => throw new InvalidOperationException("Internal details"));
        api.MapGet("/explicit-error", () => Results.Problem(detail: "Internal details"));
        api.MapGet("/json-error", () => Results.Json(new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Detail = "Internal details",
            Extensions = { ["exception"] = "Internal exception" }
        }));
        api.MapGet("/nested-validation", Results<Ok<string>, JsonHttpResult<ValidationProblemDetails>> () =>
            TypedResults.Json(new ValidationProblemDetails(new Dictionary<string, string[]> { ["name"] = ["Name is required."] })
            {
                Status = StatusCodes.Status400BadRequest
            }));
        api.MapGet("/user-facing-error", () => BffProblemDetails.UserFacingProblem("A safe explanation.", 500));
        api.MapGet("/upstream-error", () => Results.Problem(detail: "The upstream request failed.", statusCode: 502));
        api.MapGet("/unavailable", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
        api.MapGet("/structured-error/{statusCode:int}", (int statusCode) =>
            Results.Json(new { code = "failure" }, statusCode: statusCode));
        api.MapPost("/bff-validation", (ValidationRequest _) => Results.NoContent())
            .AddEndpointFilter<BffFilters.ValidationFilter<ValidationRequest>>();
        api.MapPost("/account-validation", (ValidationRequest _) => Results.NoContent())
            .AddEndpointFilter<ValidationFilter<ValidationRequest>>();
        api.MapGet("/protocol-error", () => Results.BadRequest(new { error = "invalid_request" }))
            .WithMetadata(new SkipStatusCodePagesAttribute());
        api.MapGet("/protocol-empty-error", () => Results.NotFound())
            .WithMetadata(new SkipStatusCodePagesAttribute());

        await app.StartAsync();
        return app;
    }

    private sealed record ValidationRequest(string Name);

    private static void RegisterTestControllers(IServiceCollection services) =>
        services.AddControllers(options => options.ReturnHttpNotAcceptable = true)
            .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new TestControllerFeatureProvider()));

    private sealed class TestControllerFeatureProvider : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature) =>
            feature.Controllers.Add(typeof(TestProblemController).GetTypeInfo());
    }

    [Route("api/test-mvc")]
    [ApiController]
    public sealed class TestProblemController : ControllerBase
    {
        [HttpGet("error/{userFacing:bool}")]
        public IActionResult ServerError(bool userFacing) => StatusCode(StatusCodes.Status500InternalServerError, new ProblemDetails
        {
            Title = "Internal Server Error",
            Detail = userFacing ? "A safe explanation." : "Internal details",
            Extensions = { [ApiProblemDetailsExtensions.UserFacingErrorKey] = userFacing, ["exception"] = "Internal exception" }
        });

        [HttpGet("validation")]
        public IActionResult ValidationError()
        {
            ModelState.AddModelError("name", "Name is required.");
            return BadRequest(ModelState);
        }

        [HttpGet("text-error")]
        public IActionResult TextError() => BadRequest("The request is invalid.");

        [HttpGet("/outside/test-mvc/error")]
        public IActionResult PageError() => new ContentResult
        {
            StatusCode = StatusCodes.Status500InternalServerError,
            ContentType = "text/plain",
            Content = "An MVC page error."
        };
    }
}
