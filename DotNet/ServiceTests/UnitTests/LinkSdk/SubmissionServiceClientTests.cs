using System.Net.Http.Headers;
using Flurl.Http.Testing;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.LinkSdk;

[Trait("Category", "UnitTests")]
public class SubmissionServiceClientTests
{
    [Fact]
    public async Task CopyDiagnosticSubmissionAsync_RequestsPartialInternalFiles()
    {
        using var http = new HttpTest();
        http.RespondWith("zip");
        using var client = new SubmissionServiceClient(
            Options.Create(new ServiceRegistry { SubmissionServiceUrl = "http://link.test" }),
            Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = true }),
            Options.Create(new LinkTokenServiceSettings { SigningKey = "test" }),
            new Mock<ICreateSystemToken>().Object);
        using var destination = new MemoryStream();

        var result = await client.CopyDiagnosticSubmissionAsync("facility-1", "report-1", destination);

        http.ShouldHaveCalled("http://link.test/api/Submission/facility-1/report-1*")
            .WithQueryParam("allowPartial", "true")
            .WithQueryParam("external", "false")
            .Times(1);
        Assert.True(result.IsSuccess);
        Assert.Equal("zip", System.Text.Encoding.UTF8.GetString(destination.ToArray()));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(409)]
    public async Task CopyReportEntryFilesAsync_CopiesZipOrReturnsError(int status)
    {
        var entryId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var zipBytes = new byte[] { 0x50, 0x4B, 0x05, 0x06 };
        const string problem = """{"status":409,"detail":"The report entry is unavailable."}""";
        using var http = new HttpTest();
        if (status == 200)
        {
            http.RespondWith(() => new ByteArrayContent(zipBytes)
            {
                Headers = { ContentType = new MediaTypeHeaderValue("application/zip") }
            });
        }
        else
        {
            http.RespondWith(problem, status);
        }

        using var client = new SubmissionServiceClient(
            Options.Create(new ServiceRegistry { SubmissionServiceUrl = "http://link.test" }),
            Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = true }),
            Options.Create(new LinkTokenServiceSettings { SigningKey = "test" }),
            new Mock<ICreateSystemToken>().Object);
        using var destination = new MemoryStream();

        var result = await client.CopyReportEntryFilesAsync(entryId, destination);

        var call = Assert.Single(http.CallLog);
        Assert.Equal("GET", call.Request.Verb.Method);
        Assert.Equal($"/api/Submission/entries/{entryId}/files", new Uri(call.Request.Url.ToString()).AbsolutePath);
        Assert.Equal(status, result.StatusCode);
        if (status == 200)
        {
            Assert.Equal(zipBytes, destination.ToArray());
            Assert.Null(result.ErrorBody);
        }
        else
        {
            Assert.Equal(0L, destination.Length);
            Assert.Equal(problem, result.ErrorBody);
        }
    }
}
