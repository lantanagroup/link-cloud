using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Sdk.ApiClient;
using Link.UI.Controllers;
using Link.UI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Link.UI.Tests;

public class RubricSafetyTests
{
    [Theory]
    [InlineData("https://evil.example/Configuration/Rubrics")]
    [InlineData("//evil.example/Configuration/Rubrics")]
    [InlineData("/\\evil.example")]
    [InlineData("/Configuration/Rubrics\\..\\evil")]
    [InlineData("/%2F%2Fevil.example")]
    [InlineData("/%5Cevil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData(null)]
    public void Editor_and_import_redirects_that_leave_the_site_fall_back_to_the_rubric_list(string? target)
    {
        var result = Controller().RedirectLocal(target);

        var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
        redirect.ActionName.Should().Be("Rubrics");
        redirect.ControllerName.Should().BeNull();
    }

    [Fact]
    public void A_server_built_rubric_editor_path_stays_on_this_site()
    {
        const string target = "/Configuration/Rubrics/piqi.core/Versions/1.0.0/Edit";

        var result = Controller().RedirectLocal(target).Should().BeOfType<LocalRedirectResult>().Subject;

        result.Url.Should().Be(target);
    }

    [Fact]
    public void An_encoded_protocol_relative_url_is_not_followed()
    {
        var controller = Controller();

        controller.Url.IsLocalUrl("/%2F%2Fevil.example").Should().BeTrue();
        controller.RedirectLocal("/%2F%2Fevil.example").Should().BeOfType<RedirectToActionResult>();
    }

    [Theory]
    [InlineData("piqi.core", "piqi.core")]
    [InlineData("piqi.core\n", "piqi.core")]
    [InlineData("piqi.core\r\n", "piqi.core")]
    [InlineData("1.0.0\r\nfake line", "1.0.0fake line")]
    public void Log_values_lose_carriage_returns_and_line_feeds(string value, string expected)
    {
        RubricService.ForLog(value).Should().Be(expected);
        RubricService.ForLog(value).Should().NotContain("\r").And.NotContain("\n");
    }

    [Fact]
    public async Task A_rubric_id_with_a_newline_is_logged_without_it()
    {
        var logger = new CaptureLogger();
        var service = new RubricService(new ThrowingRegistry(), logger);

        var page = await service.LoadDetailAsync("piqi.core\n", CancellationToken.None);

        page.LoadError.Should().Be("Validation service call failed.");
        logger.Messages.Should().ContainSingle().Which.Should().Be("Rubric detail failed for piqi.core");
        Logged(logger, "RubricId").Should().Be("piqi.core");
    }

    [Fact]
    public async Task A_version_with_line_breaks_is_logged_without_them()
    {
        var logger = new CaptureLogger();
        var service = new RubricService(new ThrowingRegistry(), logger);

        var page = await service.LoadVersionAsync("piqi.core\n", "1.0.0\n", null, CancellationToken.None);

        page.LoadError.Should().Be("Validation service call failed.");
        logger.Messages.Should().ContainSingle().Which.Should().Be("Rubric version failed for piqi.core 1.0.0");
        Logged(logger, "RubricId").Should().Be("piqi.core");
        Logged(logger, "Semver").Should().Be("1.0.0");
    }

    [Fact]
    public void Problem_details_detail_is_the_message_when_message_is_absent()
    {
        var read = RubricResponses.Read<JsonElement>(new LinkApiResponse<string>
        {
            StatusCode = 400,
            Body = """{"status":400,"detail":"The rubric id is not valid.","traceId":"abc"}"""
        });

        read.Status.Should().Be(400);
        read.Message.Should().Be("The rubric id is not valid.");
        read.Errors.Should().BeEmpty();
    }

    [Fact]
    public void An_envelope_message_wins_over_detail()
    {
        var read = RubricResponses.Read<JsonElement>(new LinkApiResponse<string>
        {
            StatusCode = 400,
            Body = """{"message":"Saved.","detail":"ignored","errors":["one"]}"""
        });

        read.Message.Should().Be("Saved.");
        read.Errors.Should().ContainSingle().Which.Should().Be("one");
    }

    private static string? Logged(CaptureLogger logger, string name) =>
        logger.Values.Single(pair => pair.Key == name).Value?.ToString();

    private static ConfigurationController Controller()
    {
        var http = new DefaultHttpContext();
        var descriptor = new ControllerActionDescriptor();
        var action = new ActionContext(http, new RouteData(), descriptor);
        var controller = new ConfigurationController(null!, new RubricService(null, NullLogger<RubricService>.Instance));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = http,
            RouteData = action.RouteData,
            ActionDescriptor = descriptor
        };
        controller.Url = new UrlHelper(action);
        return controller;
    }

    private sealed class ThrowingRegistry : IRubricRegistry
    {
        public Task<LinkApiResponse<string>> SendAsync(
            HttpMethod method,
            string relativePath,
            string? body,
            string? contentType,
            IReadOnlyDictionary<string, string>? headers,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("validation down");
    }

    private sealed class CaptureLogger : ILogger<RubricService>
    {
        public List<string> Messages { get; } = [];
        public List<KeyValuePair<string, object?>> Values { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                foreach (var pair in values)
                {
                    if (pair.Key != "{OriginalFormat}")
                        Values.Add(pair);
                }
            }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }
}
