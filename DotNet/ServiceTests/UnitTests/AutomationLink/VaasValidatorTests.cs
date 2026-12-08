using FluentAssertions;
using Task = System.Threading.Tasks.Task;
using LantanaGroup.Automation.Helpers;
using LantanaGroup.Link.Automation.Link.Validation;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.Validation;
using Moq;

namespace UnitTests.AutomationLink;

[Trait("Category", "UnitTests")]
public class VaasValidatorTests
{
    private const string RubricId = "test-rubric";
    private const string Semver = "1.2.0";
    private const long VersionId = 42;
    private const string FacilityId = "test-facility";
    private const string ReportId = "test-report";
    private const int ResultPageSize = 100;
    private static readonly DateTimeOffset PublishedAt =
        new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Configuration_ValidRubricPrimary_ReturnsPublishedVersion()
    {
        var client = CreateClient();
        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var result = await sut.ValidateConfigurationAsync();

        result.RubricId.Should().Be(RubricId);
        result.RubricVersionId.Should().Be(VersionId);
        result.Semver.Should().Be(Semver);
        result.Mode.Should().Be("rubric-primary");

        output.Lines.Should().Contain(line =>
            line.Contains("VAAS CONFIGURATION: Passed"));

        client.Verify(c => c.GetRubricSettingsAsync(
            It.IsAny<CancellationToken>()), Times.Once);

        client.Verify(c => c.GetRubricAsync(
            RubricId,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(null, true)]
    public async Task Configuration_RubricPrimaryNotEnabled_Fails(
        bool? pipelineEnabled,
        bool shadowEnabled)
    {
        var client = CreateClient();

        SetupSettings(client, new RubricSettingsApiModel
        {
            PipelineEnabled = pipelineEnabled,
            PipelineShadowEnabled = shadowEnabled,
            PipelineRubricId = RubricId
        });

        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Rubric-primary validation is not enabled*");

        client.Verify(c => c.GetRubricAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Configuration_MissingRubricId_Fails(
        string? rubricId)
    {
        var client = CreateClient();

        SetupSettings(client, new RubricSettingsApiModel
        {
            PipelineEnabled = true,
            PipelineRubricId = rubricId
        });

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*No pipeline rubric is configured*");

        client.Verify(c => c.GetRubricAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(500)]
    public async Task Configuration_SettingsRequestFails_ReportsHttpStatus(
        int statusCode)
    {
        var client = CreateClient();

        client.Setup(c => c.GetRubricSettingsAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<VaasApiResponse<RubricSettingsApiModel>>
                {
                    StatusCode = statusCode
                });

        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*HTTP {statusCode}*");

        output.Lines.Should().Contain(line =>
            line.Contains("VAAS CONFIGURATION: Failed"));

        client.Verify(c => c.GetRubricAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Configuration_MissingSettingsData_Fails()
    {
        var client = CreateClient();
        SetupSettings(client, null);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*did not contain configuration data*");
    }

    [Theory]
    [InlineData(404)]
    [InlineData(403)]
    [InlineData(500)]
    public async Task Configuration_RubricRequestFails_ReportsHttpStatus(
        int statusCode)
    {
        var client = CreateClient();

        client.Setup(c => c.GetRubricAsync(
                RubricId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<VaasApiResponse<RubricDetailApiModel>>
                {
                    StatusCode = statusCode
                });

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*HTTP {statusCode}*");
    }

    [Fact]
    public async Task Configuration_MissingRubricData_Fails()
    {
        var client = CreateClient();
        SetupRubric(client, null);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*did not contain rubric data*");
    }

    [Fact]
    public async Task Configuration_UnexpectedRubricId_Fails()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();
        rubric.RubricId = "unexpected-rubric";

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Expected rubric*unexpected-rubric*");
    }

    [Fact]
    public async Task Configuration_NoPublishedVersion_Fails()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();

        rubric.LatestPublishedSemver = null;
        rubric.Versions!.Clear();

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*has no published version*");
    }

    [Theory]
    [InlineData("DRAFT")]
    [InlineData("RETIRED")]
    public async Task Configuration_VersionIsNotPublished_Fails(
        string status)
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();
        rubric.Versions![0].Status = status;

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*has no published version*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(-1L)]
    public async Task Configuration_InvalidVersionId_Fails(
        long? versionId)
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();
        rubric.Versions![0].RubricVersionId = versionId;

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*has no valid version ID*");
    }

    [Fact]
    public async Task Configuration_DuplicatePublishedVersions_Fails()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();

        rubric.Versions!.Add(new RubricVersionSummaryApiModel
        {
            RubricId = RubricId,
            RubricVersionId = 99,
            Semver = Semver,
            Status = "PUBLISHED",
            PublishedAt = PublishedAt
        });

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Unable to uniquely resolve the most recently published version*");
    }

    [Fact]
    public async Task Configuration_NewerDraftVersion_IsNotSelected()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();

        rubric.Versions!.Insert(0, new RubricVersionSummaryApiModel
        {
            RubricId = RubricId,
            RubricVersionId = 100,
            Semver = "2.0.0",
            Status = "DRAFT",
            PublishedAt = null
        });

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var result = await sut.ValidateConfigurationAsync();

        result.RubricVersionId.Should().Be(VersionId);
        result.Semver.Should().Be(Semver);
    }

    [Fact]
    public async Task Configuration_CancelledBeforeRequest_ThrowsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var client = CreateClient();
        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var act = () => sut.ValidateConfigurationAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        client.Verify(c => c.GetRubricSettingsAsync(
            It.IsAny<CancellationToken>()), Times.Never);

        output.Lines.Should().NotContain(line =>
            line.Contains("VAAS CONFIGURATION: Failed"));
    }

    [Fact]
    public async Task Configuration_LowerSemverPublishedLater_IsSelected()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();

        rubric.Versions!.Add(new RubricVersionSummaryApiModel
        {
            RubricId = RubricId,
            RubricVersionId = 99,
            Semver = "1.1.1",
            Status = "PUBLISHED",
            PublishedAt = PublishedAt.AddDays(1)
        });

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var result = await sut.ValidateConfigurationAsync();

        result.RubricVersionId.Should().Be(99);
        result.Semver.Should().Be("1.1.1");
    }

    [Fact]
    public async Task Configuration_NullPublicationDate_IsTreatedAsOlder()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();

        rubric.LatestPublishedSemver = "2.0.0";

        rubric.Versions!.Add(new RubricVersionSummaryApiModel
        {
            RubricId = RubricId,
            RubricVersionId = 99,
            Semver = "2.0.0",
            Status = "PUBLISHED",
            PublishedAt = null
        });

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var result = await sut.ValidateConfigurationAsync();

        result.RubricVersionId.Should().Be(VersionId);
        result.Semver.Should().Be(Semver);
    }

    [Fact]
    public async Task Configuration_RetiredVersionPublishedLater_IsIgnored()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();

        rubric.Versions!.Add(new RubricVersionSummaryApiModel
        {
            RubricId = RubricId,
            RubricVersionId = 99,
            Semver = "2.0.0",
            Status = "RETIRED",
            PublishedAt = PublishedAt.AddDays(1)
        });

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var result = await sut.ValidateConfigurationAsync();

        result.RubricVersionId.Should().Be(VersionId);
        result.Semver.Should().Be(Semver);
    }

    [Fact]
    public async Task Configuration_PublishedVersionMissingSemver_Fails()
    {
        var client = CreateClient();
        var rubric = CreatePublishedRubric();

        rubric.Versions![0].Semver = null;

        SetupRubric(client, rubric);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateConfigurationAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*has no valid semantic version*");
    }

    [Fact]
    public async Task Configuration_CancelledDuringRequest_ThrowsCancellation()
    {
        using var cts = new CancellationTokenSource();

        var client = CreateClient();

        client.Setup(c => c.GetRubricSettingsAsync(cts.Token))
            .ReturnsAsync(() =>
            {
                cts.Cancel();

                return new LinkApiResponse<
                    VaasApiResponse<RubricSettingsApiModel>>
                {
                    StatusCode = 0
                };
            });

        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var act = () => sut.ValidateConfigurationAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        output.Lines.Should().NotContain(line =>
            line.Contains("VAAS CONFIGURATION: Failed"));
    }

    [Fact]
    public async Task Results_SinglePage_ReturnsAllResults()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 3, 1, 1, 3);

        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var results = await sut.GetReportResultsAsync(
            FacilityId, ReportId);

        results.Should().HaveCount(3);

        results.Select(result => result.ResultId)
            .Should().Equal(1L, 2L, 3L);

        client.Verify(c => c.GetRubricResultsAsync(
            FacilityId,
            ReportId,
            null,
            0,
            ResultPageSize,
            It.IsAny<CancellationToken>()), Times.Once);

        output.Lines.Should().Contain(line =>
            line.Contains("Retrieved 3 rubric result(s)"));
    }

    [Fact]
    public async Task Results_MultiplePages_ReturnsAllResults()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 205, 3, 1, 100);
        SetupResultPage(client, 1, 205, 3, 101, 100);
        SetupResultPage(client, 2, 205, 3, 201, 5);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var results = await sut.GetReportResultsAsync(
            FacilityId, ReportId);

        results.Should().HaveCount(205);

        results.Select(result => result.ResultId)
            .Should().OnlyHaveUniqueItems();

        client.Verify(c => c.GetRubricResultsAsync(
            FacilityId,
            ReportId,
            null,
            It.IsAny<int>(),
            ResultPageSize,
            It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task Results_EmptyPage_ReturnsEmptyCollection()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 0, 0, 1, 0);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var results = await sut.GetReportResultsAsync(
            FacilityId, ReportId);

        results.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(500)]
    public async Task Results_RequestFails_ReportsHttpStatus(
        int statusCode)
    {
        var client = CreateClient();

        client.Setup(c => c.GetRubricResultsAsync(
                FacilityId,
                ReportId,
                null,
                0,
                ResultPageSize,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<
                    VaasPagedData<RubricResultSummaryApiModel>>
                {
                    StatusCode = statusCode
                });

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*HTTP {statusCode}*");
    }

    [Fact]
    public async Task Results_MissingResponseBody_Fails()
    {
        var client = CreateClient();

        client.Setup(c => c.GetRubricResultsAsync(
                FacilityId,
                ReportId,
                null,
                0,
                ResultPageSize,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<
                    VaasPagedData<RubricResultSummaryApiModel>>
                {
                    StatusCode = 200,
                    Body = null
                });

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*did not contain result data*");
    }

    [Fact]
    public async Task Results_InconsistentPaginationTotals_Fails()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 205, 2, 1, 100);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*inconsistent pagination totals*");
    }

    [Fact]
    public async Task Results_PaginationTotalsChange_Fails()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 101, 2, 1, 100);
        SetupResultPage(client, 1, 102, 2, 101, 2);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*pagination totals changed*");
    }

    [Fact]
    public async Task Results_IncompletePage_Fails()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 101, 2, 1, 99);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*99 result(s), but 100 were expected*");
    }

    [Fact]
    public async Task Results_DuplicateResultIdAcrossPages_Fails()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 101, 2, 1, 100);
        SetupResultPage(client, 1, 101, 2, 100, 1);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Duplicate rubric result ID '100'*");
    }

    [Fact]
    public async Task Results_InvalidResultId_Fails()
    {
        var client = CreateClient();

        SetupResultPage(client, 0, 1, 1, 0, 1);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*without a valid result ID*");
    }

    [Fact]
    public async Task Results_CancelledBeforeRequest_ThrowsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var client = CreateClient();

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        client.Verify(c => c.GetRubricResultsAsync(
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<string?>(),
            It.IsAny<int>(),
            It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Results_CancelledDuringRequest_ThrowsCancellation()
    {
        using var cts = new CancellationTokenSource();

        var client = CreateClient();

        client.Setup(c => c.GetRubricResultsAsync(
                FacilityId,
                ReportId,
                null,
                0,
                ResultPageSize,
                cts.Token))
            .ReturnsAsync(() =>
            {
                cts.Cancel();

                return new LinkApiResponse<
                    VaasPagedData<RubricResultSummaryApiModel>>
                {
                    StatusCode = 0
                };
            });

        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var act = () => sut.GetReportResultsAsync(
            FacilityId, ReportId, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        output.Lines.Should().NotContain(line =>
            line.Contains("VAAS RESULTS: Retrieval failed"));
    }

    [Theory]
    [InlineData("ACCEPTABLE", true)]
    [InlineData("ACCEPTABLE_WITH_WARNINGS", true)]
    [InlineData("INCONCLUSIVE", true)]
    [InlineData("UNACCEPTABLE", false)]
    public async Task Validation_MatchingOutcome_Passes(
    string status,
    bool expectedOutcome)
    {
        var client = CreateClient();

        SetupRuntimeResults(
            client,
            CreateValidResult(status: status));

        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var results = await sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = expectedOutcome
            });

        results.Should().ContainSingle();

        output.Lines.Should().Contain(line =>
            line.Contains("VAAS VALIDATION: Passed"));
    }

    [Fact]
    public async Task Validation_MultiplePatients_Passes()
    {
        var client = CreateClient();

        SetupRuntimeResults(
            client,
            CreateValidResult(1, "patient-1"),
            CreateValidResult(2, "patient-2", "UNACCEPTABLE"),
            CreateValidResult(
                3, "patient-3", "ACCEPTABLE_WITH_WARNINGS"));

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var results = await sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true,
                ["patient-2"] = false,
                ["patient-3"] = true
            });

        results.Should().HaveCount(3);
    }

    [Fact]
    public async Task Validation_NoExpectedPatients_Fails()
    {
        var client = CreateClient();

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>());

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*No patients underwent validation*");
    }

    [Fact]
    public async Task Validation_NoResults_Fails()
    {
        var client = CreateClient();

        SetupRuntimeResults(client);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true
            });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*No persisted rubric results were found*");
    }

    [Fact]
    public async Task Validation_MissingPatient_Fails()
    {
        var client = CreateClient();

        SetupRuntimeResults(client, CreateValidResult());

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true,
                ["patient-2"] = true
            });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage(
                "*Missing rubric execution evidence for patient 'patient-2'*");
    }

    [Theory]
    [InlineData("facility", "Unexpected facility ID")]
    [InlineData("report", "Unexpected report ID")]
    [InlineData("rubric", "Expected rubric")]
    [InlineData("version", "Expected rubric version ID")]
    [InlineData("request-null", "Missing or invalid request ID")]
    [InlineData("request-empty", "Missing or invalid request ID")]
    [InlineData("trace-null", "Missing or invalid execution timestamps")]
    [InlineData("completed-null", "Missing or invalid execution timestamps")]
    [InlineData("timestamps", "Missing or invalid execution timestamps")]
    [InlineData("execution-error", "Rubric execution errors")]
    [InlineData("execution-unknown", "execution-error evidence was missing")]
    [InlineData("status-null", "Unrecognized rubric status")]
    [InlineData("status-unknown", "Unrecognized rubric status")]
    [InlineData("patient-null", "Missing patient ID")]
    [InlineData("patient-unexpected", "Unexpected patient")]
    [InlineData("outcome", "does not match the expected validation outcome")]
    [InlineData("stale-result", "Rubric execution predates")]
    [InlineData("future-result", "completion timestamp is unexpectedly in the future")]
    public async Task Validation_InvalidEvidence_Fails(
    string invalidField,
    string expectedMessage)
    {
        var client = CreateClient();
        var result = CreateValidResult();

        switch (invalidField)
        {
            case "facility":
                result.Subject!.FacilityId = "wrong-facility";
                break;

            case "report":
                result.Subject!.ReportId = "wrong-report";
                break;

            case "rubric":
                result.RubricId = "wrong-rubric";
                break;

            case "version":
                result.RubricVersionId = 999;
                break;

            case "request-null":
                result.RequestId = null;
                break;

            case "request-empty":
                result.RequestId = Guid.Empty;
                break;

            case "trace-null":
                result.Trace = null;
                break;

            case "completed-null":
                result.Trace!.CompletedAt = null;
                break;

            case "timestamps":
                result.Trace!.CompletedAt =
                    PublishedAt.AddDays(-1);
                break;

            case "execution-error":
                result.HasExecutionErrors = true;
                break;

            case "execution-unknown":
                result.HasExecutionErrors = null;
                break;

            case "status-null":
                result.Status = null;
                break;

            case "status-unknown":
                result.Status = "UNKNOWN";
                break;

            case "patient-null":
                result.Subject!.PatientId = null;
                break;

            case "patient-unexpected":
                result.Subject!.PatientId = "wrong-patient";
                break;

            case "outcome":
                result.Status = "UNACCEPTABLE";
                break;

            case "stale-result":
                result.Trace!.RequestedAt = PublishedAt.AddMinutes(-1);
                result.Trace.CompletedAt = PublishedAt.AddSeconds(-30);
                break;

            case "future-result":
                result.Trace!.RequestedAt = DateTimeOffset.UtcNow.AddMinutes(1);
                result.Trace.CompletedAt = DateTimeOffset.UtcNow.AddMinutes(2);
                break;
        }

        SetupRuntimeResults(client, result);

        var output = new CapturingOutput();
        var sut = new VaasValidator(client.Object, output);

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true
            });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{expectedMessage}*");

        output.Lines.Should().Contain(line =>
            line.Contains("VAAS VALIDATION: Failed"));
    }

    [Fact]
    public async Task Validation_DuplicateRequestId_Fails()
    {
        var client = CreateClient();

        var first = CreateValidResult(1, "patient-1");
        var second = CreateValidResult(2, "patient-2");

        second.RequestId = first.RequestId;

        SetupRuntimeResults(client, first, second);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true,
                ["patient-2"] = true
            });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Duplicate request ID*");
    }

    [Fact]
    public async Task Validation_Cancelled_ThrowsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var client = CreateClient();
        var output = new CapturingOutput();

        var sut = new VaasValidator(client.Object, output);

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true
            },
            cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        output.Lines.Should().NotContain(line =>
            line.Contains("VAAS VALIDATION: Failed"));
    }

    [Fact]
    public async Task Validation_Success_CapturesEvidence()
    {
        var client = CreateClient();
        var result = CreateValidResult();

        SetupRuntimeResults(client, result);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        IReadOnlyList<RubricResultSummaryApiModel>? evidence = null;

        var results = await sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true
            },
            captureEvidence: captured => evidence = captured);

        evidence.Should().NotBeNull();
        evidence.Should().ContainSingle();
        evidence.Should().BeSameAs(results);

        client.Verify(c => c.GetRubricResultsAsync(
            FacilityId,
            ReportId,
            null,
            0,
            ResultPageSize,
            It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Validation_Failure_CapturesEvidence()
    {
        var client = CreateClient();
        var result = CreateValidResult();

        result.HasExecutionErrors = true;

        SetupRuntimeResults(client, result);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        IReadOnlyList<RubricResultSummaryApiModel>? evidence = null;

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true
            },
            captureEvidence: captured => evidence = captured);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*Rubric execution errors*");

        evidence.Should().NotBeNull();
        evidence.Should().ContainSingle();
        evidence!.Single().HasExecutionErrors.Should().BeTrue();

        client.Verify(c => c.GetRubricResultsAsync(
            FacilityId,
            ReportId,
            null,
            0,
            ResultPageSize,
            It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Validation_EmptyResults_CapturesEvidence()
    {
        var client = CreateClient();

        SetupRuntimeResults(client);

        var sut = new VaasValidator(
            client.Object, new CapturingOutput());

        IReadOnlyList<RubricResultSummaryApiModel>? evidence = null;

        var act = () => sut.ValidateReportResultsAsync(
            FacilityId,
            ReportId,
            CreateConfiguration(),
            new Dictionary<string, bool>
            {
                ["patient-1"] = true
            },
            captureEvidence: captured => evidence = captured);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*No persisted rubric results were found*");

        evidence.Should().NotBeNull();
        evidence.Should().BeEmpty();
    }

    private static VaasValidator.RubricConfiguration
    CreateConfiguration()
    {
        return new VaasValidator.RubricConfiguration(
            RubricId,
            VersionId,
            Semver,
            "rubric-primary",
            PublishedAt);
    }

    private static RubricResultSummaryApiModel
        CreateValidResult(
            long resultId = 1,
            string patientId = "patient-1",
            string status = "ACCEPTABLE")
    {
        return new RubricResultSummaryApiModel
        {
            ResultId = resultId,
            RequestId = Guid.NewGuid(),
            RubricId = RubricId,
            RubricVersionId = VersionId,
            Status = status,
            HasExecutionErrors = false,
            Subject = new RubricSubjectApiModel
            {
                FacilityId = FacilityId,
                ReportId = ReportId,
                PatientId = patientId
            },
            Trace = new RubricTraceApiModel
            {
                RequestedAt = PublishedAt.AddDays(1),
                CompletedAt = PublishedAt.AddDays(1).AddSeconds(2),
                DurationMs = 2000
            }
        };
    }

    private static void SetupRuntimeResults(
        Mock<IValidationServiceClient> client,
        params RubricResultSummaryApiModel[] results)
    {
        client.Setup(c => c.GetRubricResultsAsync(
                FacilityId,
                ReportId,
                null,
                0,
                ResultPageSize,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<
                    VaasPagedData<RubricResultSummaryApiModel>>
                {
                    StatusCode = 200,
                    Body = new VaasPagedData<
                        RubricResultSummaryApiModel>
                    {
                        Page = 0,
                        Size = ResultPageSize,
                        TotalElements = results.Length,
                        TotalPages = results.Length == 0 ? 0 : 1,
                        Content = results.ToList()
                    }
                });
    }

    private static void SetupResultPage(
    Mock<IValidationServiceClient> client,
    int page,
    long totalElements,
    int totalPages,
    int firstResultId,
    int count)
    {
        var results = Enumerable.Range(firstResultId, count)
            .Select(id => new RubricResultSummaryApiModel
            {
                ResultId = id,
                RequestId = Guid.NewGuid(),
                RubricId = RubricId,
                RubricVersionId = VersionId,
                Status = "ACCEPTABLE",
                HasExecutionErrors = false,
                Subject = new RubricSubjectApiModel
                {
                    FacilityId = FacilityId,
                    ReportId = ReportId,
                    PatientId = $"patient-{id}"
                }
            })
            .ToList();

        client.Setup(c => c.GetRubricResultsAsync(
                FacilityId,
                ReportId,
                null,
                page,
                ResultPageSize,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<
                    VaasPagedData<RubricResultSummaryApiModel>>
                {
                    StatusCode = 200,
                    Body = new VaasPagedData<
                        RubricResultSummaryApiModel>
                    {
                        Page = page,
                        Size = ResultPageSize,
                        TotalElements = totalElements,
                        TotalPages = totalPages,
                        Content = results
                    }
                });
    }

    private static Mock<IValidationServiceClient> CreateClient()
    {
        var client = new Mock<IValidationServiceClient>(
            MockBehavior.Strict);

        SetupSettings(client, new RubricSettingsApiModel
        {
            PipelineEnabled = true,
            PipelineShadowEnabled = false,
            PipelineRubricId = RubricId
        });

        SetupRubric(client, CreatePublishedRubric());

        return client;
    }

    private static void SetupSettings(
        Mock<IValidationServiceClient> client,
        RubricSettingsApiModel? settings)
    {
        client.Setup(c => c.GetRubricSettingsAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<VaasApiResponse<RubricSettingsApiModel>>
                {
                    StatusCode = 200,
                    Body = new VaasApiResponse<RubricSettingsApiModel>
                    {
                        Data = settings
                    }
                });
    }

    private static void SetupRubric(
        Mock<IValidationServiceClient> client,
        RubricDetailApiModel? rubric)
    {
        client.Setup(c => c.GetRubricAsync(
                RubricId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new LinkApiResponse<VaasApiResponse<RubricDetailApiModel>>
                {
                    StatusCode = 200,
                    Body = new VaasApiResponse<RubricDetailApiModel>
                    {
                        Data = rubric
                    }
                });
    }

    private static RubricDetailApiModel CreatePublishedRubric()
    {
        return new RubricDetailApiModel
        {
            RubricId = RubricId,
            LatestPublishedSemver = Semver,
            Versions =
            [
                new RubricVersionSummaryApiModel
            {
                RubricId = RubricId,
                RubricVersionId = VersionId,
                Semver = Semver,
                Status = "PUBLISHED",
                PublishedAt = PublishedAt
            }
            ]
        };
    }

    private sealed class CapturingOutput : IAutomationOutput
    {
        public List<string> Lines { get; } = [];

        public void WriteLine(string message) =>
            Lines.Add(message);

        public void WriteLine(string format, params object[] args) =>
            Lines.Add(string.Format(format, args));
    }
}