using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Link.UI.Controllers;
using Link.UI.Models;
using Link.UI.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Link.UI.Tests;

public class SecurityHardeningTests
{
    [Fact]
    public async Task Security_headers_are_applied_to_responses()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/health");

        response.Headers.GetValues("Content-Security-Policy").Should().ContainSingle()
            .Which.Should().Be(SecurityHeadersMiddleware.ContentSecurityPolicy);
        response.Headers.GetValues("X-Frame-Options").Should().ContainSingle()
            .Which.Should().Be("DENY");
        response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle()
            .Which.Should().Be("nosniff");
        response.Headers.GetValues("Referrer-Policy").Should().ContainSingle()
            .Which.Should().Be("strict-origin-when-cross-origin");
    }

    [Fact]
    public async Task Unknown_browser_route_renders_custom_404_page()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");

        var response = await client.GetAsync("/this-route-does-not-exist-anywhere");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("Page not found");
        body.Should().NotContain("StackTrace");
    }

    [Theory]
    [InlineData("GET", "/does-not-exist", "text/html", null, true)]
    [InlineData("GET", "/api/runs/does-not-exist", "text/html", null, false)]
    [InlineData("GET", "/hubs/runs", "text/html", null, false)]
    [InlineData("GET", "/does-not-exist", "application/json", null, false)]
    [InlineData("GET", "/does-not-exist", "text/html", "fetch", false)]
    [InlineData("POST", "/does-not-exist", "text/html", null, false)]
    public void Browser_not_found_filter_leaves_api_and_ajax_requests_untouched(
        string method,
        string path,
        string accept,
        string? requestedWith,
        bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.Headers.Accept = accept;
        if (requestedWith is not null)
            context.Request.Headers["X-Requested-With"] = requestedWith;

        SecurityHeadersMiddleware.IsBrowserNotFoundCandidate(context.Request).Should().Be(expected);
    }

    [Fact]
    public void All_cdn_assets_in_views_have_sri_and_crossorigin()
    {
        var viewsDir = Path.Combine(FindLinkUiDir(), "Views");
        var tagRegex = new Regex(@"<(?:script|link)\b[^>]+(?:src|href)=""https://[^""]+""[^>]*>", RegexOptions.IgnoreCase);

        var matches = new List<(string File, string Tag)>();
        foreach (var file in Directory.GetFiles(viewsDir, "*.cshtml", SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(file);
            foreach (Match m in tagRegex.Matches(content))
                matches.Add((Path.GetRelativePath(viewsDir, file), m.Value));
        }

        matches.Should().NotBeEmpty();
        foreach (var (file, tag) in matches)
        {
            tag.Should().Contain("integrity=\"sha384-", $"CDN tag in {file} should include SHA-384 SRI");
            tag.Should().Contain("crossorigin=\"anonymous\"", $"CDN tag in {file} should include crossorigin=anonymous");
        }
    }

    [Fact]
    public void UploadImportedBundle_enforces_finite_request_size_limit()
    {
        var method = typeof(ScenariosController).GetMethod(nameof(ScenariosController.UploadImportedBundle))!;

        method.GetCustomAttribute<DisableRequestSizeLimitAttribute>().Should().BeNull();
        var sizeLimit = method.GetCustomAttribute<RequestSizeLimitAttribute>();
        sizeLimit.Should().NotBeNull();
        var formLimits = method.GetCustomAttribute<RequestFormLimitsAttribute>();
        formLimits.Should().NotBeNull();
        formLimits!.MultipartBodyLengthLimit.Should().Be(ScenariosController.MaxImportedBundleUploadBytes);
        ScenariosController.MaxImportedBundleUploadBytes.Should().Be(100L * 1024 * 1024);
    }

    [Fact]
    public void SaveVendor_preserves_form_field_names_without_secret_parameter_names()
    {
        var method = typeof(ConfigurationController).GetMethod(nameof(ConfigurationController.SaveVendor))!;
        var parameters = method.GetParameters();

        parameters.Select(p => p.Name).Should().NotContain(n => n != null && n.Contains("secret", StringComparison.OrdinalIgnoreCase));
        parameters.Single(p => p.GetCustomAttribute<FromFormAttribute>()?.Name == "secret").Name.Should().Be("signingKeyId");
        parameters.Single(p => p.GetCustomAttribute<FromFormAttribute>()?.Name == "clearSecret").Name.Should().Be("clearSigningKey");
    }

    [Fact]
    public void Bound_request_and_query_models_have_DataContract_and_DataMember()
    {
        var assembly = typeof(HomeController).Assembly;
        var controllerTypes = assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));

        var boundTypes = new HashSet<Type>();
        foreach (var controller in controllerTypes)
        {
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                foreach (var p in method.GetParameters())
                {
                    if (p.GetCustomAttribute<FromBodyAttribute>() is not null
                        || p.GetCustomAttribute<FromFormAttribute>() is not null
                        || p.GetCustomAttribute<FromQueryAttribute>() is not null)
                    {
                        var pt = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
                        if (pt.IsClass && pt != typeof(string) && !typeof(IFormFile).IsAssignableFrom(pt)
                            && (pt.Assembly == assembly || pt.Namespace?.StartsWith("LantanaGroup.Link.Automation.Link", StringComparison.Ordinal) == true))
                        {
                            boundTypes.Add(pt);
                        }
                    }
                }
            }
        }

        boundTypes.Should().NotBeEmpty();
        foreach (var type in boundTypes)
        {
            type.GetCustomAttribute<DataContractAttribute>().Should().NotBeNull($"{type.FullName} should have [DataContract]");
            var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(prop => prop.CanRead && prop.CanWrite && prop.GetCustomAttribute<JsonIgnoreAttribute>() is null && prop.GetCustomAttribute<IgnoreDataMemberAttribute>() is null);
            foreach (var prop in props)
            {
                prop.GetCustomAttribute<DataMemberAttribute>().Should().NotBeNull($"{type.Name}.{prop.Name} should have [DataMember]");
            }
        }
    }

    [Fact]
    public void Cleanup_flash_uses_text_nodes_instead_of_innerHTML()
    {
        var view = File.ReadAllText(Path.Combine(FindLinkUiDir(), "Views", "Cleanup", "Index.cshtml"));
        var match = Regex.Match(view, @"function setFlash\(message, isError\) \{[\s\S]*?\n    \}");
        match.Success.Should().BeTrue();
        match.Value.Should().NotContain("innerHTML");
        match.Value.Should().Contain("createTextNode");
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseContentRoot(FindLinkUiDir());
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ExternalConfigurationSource"] = "",
                    ["Telemetry:EnableTelemetry"] = "false",
                    ["Authentication:EnableAnonymousAccess"] = "true",
                    ["Authentication:RequireBffSession"] = "false",
                    ["LinkUi:AutomationEnabled"] = "false"
                });
            });
        });
    }

    private static string FindLinkUiDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var nested = Path.Combine(dir.FullName, "DotNet", "Link.UI", "Link.UI.csproj");
            if (File.Exists(nested))
                return Path.Combine(dir.FullName, "DotNet", "Link.UI");
            var sibling = Path.Combine(dir.FullName, "Link.UI", "Link.UI.csproj");
            if (File.Exists(sibling))
                return Path.Combine(dir.FullName, "Link.UI");
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate DotNet/Link.UI directory.");
    }
}