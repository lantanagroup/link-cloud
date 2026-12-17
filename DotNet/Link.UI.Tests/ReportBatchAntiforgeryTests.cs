using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using FluentAssertions;
using Link.UI.Auth;
using Link.UI.Controllers.Api;
using Xunit;

namespace Link.UI.Tests;

[Collection("api-hosts")]
public sealed class ReportBatchAntiforgeryAnonymousTests : IClassFixture<BearerOffAnonymousHost>
{
    private readonly BearerOffAnonymousHost _host;

    public ReportBatchAntiforgeryAnonymousTests(BearerOffAnonymousHost host) => _host = host;

    [Theory]
    [InlineData("POST", "/api/report-batches")]
    [InlineData("POST", "/api/report-batches/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("PUT", "/api/report-batch-settings")]
    public async Task Anonymous_post_without_a_token_is_rejected_and_a_token_reaches_the_action(string method, string path)
    {
        using var missing = await _host.Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var caller = _host.CreatePlainClient();
        _host.AddAntiforgery(caller);
        using var accepted = await caller.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        accepted.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using var forged = _host.CreatePlainClient();
        forged.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-real-token");
        using var stillRejected = await forged.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        stillRejected.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void Start_and_cancel_carry_the_antiforgery_attribute()
    {
        Method(nameof(ReportBatchesApiController.Start))
            .GetCustomAttribute<ValidateAntiForgeryUnlessApiBearerAttribute>()
            .Should().NotBeNull();
        Method(nameof(ReportBatchesApiController.Cancel))
            .GetCustomAttribute<ValidateAntiForgeryUnlessApiBearerAttribute>()
            .Should().NotBeNull();
        typeof(ReportBatchSettingsApiController).GetMethod(nameof(ReportBatchSettingsApiController.Put))!
            .GetCustomAttribute<ValidateAntiForgeryUnlessApiBearerAttribute>()
            .Should().NotBeNull();
    }

    private static MethodInfo Method(string name) =>
        typeof(ReportBatchesApiController).GetMethod(name)
        ?? throw new InvalidOperationException($"Missing action {name}.");
}

[Collection("api-hosts")]
public sealed class ReportBatchAntiforgeryBearerTests : IClassFixture<BearerOnAnonymousHost>
{
    private readonly BearerOnAnonymousHost _host;

    public ReportBatchAntiforgeryBearerTests(BearerOnAnonymousHost host) => _host = host;

    [Theory]
    [InlineData("POST", "/api/report-batches")]
    [InlineData("POST", "/api/report-batches/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("PUT", "/api/report-batch-settings")]
    public async Task A_bearer_caller_does_not_need_an_antiforgery_token(string method, string path)
    {
        using var anonymous = await _host.Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var caller = _host.CreatePlainClient();
        _host.Authorize(caller, "api://link-ui-test");
        using var accepted = await caller.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        accepted.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }
}
