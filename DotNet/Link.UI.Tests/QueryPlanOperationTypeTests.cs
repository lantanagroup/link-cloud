
using FluentAssertions;
using Xunit;
using System.Diagnostics;

namespace Link.UI.Tests;

public class QueryPlanOperationTypeTests
{
    private const string ViewPath =
        "DotNet/Link.UI/Views/QueryPlans/Index.cshtml";

    [Fact]
    public void Reference_query_editor_uses_an_operation_type_dropdown()
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain(
            "<select class=\"form-select form-select-sm qe-optype\"");

        view.Should().NotContain(
            "<input class=\"form-control form-control-sm qe-optype\"");

        view.Should().Contain("aria-label=\"Operation type\"");
    }

    [Theory]
    [InlineData(0, "Read")]
    [InlineData(1, "Search")]
    [InlineData(2, "SearchPost")]
    public void Operation_type_dropdown_preserves_numeric_enum_mapping(
        int value, string operation)
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain(
            $"<option value=\"{value}\"' + " +
            $"(operationType === '{value}' ? ' selected' : '') + " +
            $"'>{operation}</option>");
    }

    [Fact]
    public void Existing_operation_types_are_normalized_before_rendering()
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain("function normalizeOperationType(value)");
        view.Should().Contain("normalizeOperationType(q.operationType)");
        view.Should().Contain("String(value).trim().toLowerCase()");

        view.Should().Contain("case '0':");
        view.Should().Contain("case 'read':");

        view.Should().Contain("case '1':");
        view.Should().Contain("case 'search':");

        view.Should().Contain("case '2':");
        view.Should().Contain("case 'searchpost':");
    }

    [Fact]
    public void Missing_operation_type_retains_an_empty_selection()
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain("if (value == null) return '';");

        view.Should().Contain(
            "<option value=\"\"' + " +
            "(operationType === '' ? ' selected' : '') + " +
            "'>Select operation</option>");
    }

    [Fact]
    public void Reference_query_operation_type_is_serialized_as_a_number()
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain(
            "var opVal = card.querySelector('.qe-optype').value;");

        view.Should().Contain(
            "entry.operationType = opVal ? parseInt(opVal) : null;");
    }

    [Fact]
    public void Initial_and_supplemental_queries_use_the_same_editor()
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain(
            "buildQueryCard(q, initContainer)");

        view.Should().Contain(
            "buildQueryCard(q, suppContainer)");

        view.Should().Contain(
            "initialQueries: readQueriesFromContainer('initialQueryRows')");

        view.Should().Contain(
            "supplementalQueries: readQueriesFromContainer('supplementalQueryRows')");
    }

    [Fact]
    public void New_supplemental_reference_queries_default_to_search_post()
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain(
            "queryConfigType: 'Reference', operationType: 2, paged: 100");
    }

    [Fact]
    public void Json_import_preserves_existing_numeric_operation_types()
    {
        var view = File.ReadAllText(RepoFile(ViewPath));

        view.Should().Contain(
            "operationType: raw.operationType != null ? raw.operationType : " +
            "(raw.OperationType != null ? raw.OperationType : null)");

        view.Should().Contain(
            "buildQueryCard(normalizeQueryEntry(q), initContainer)");

        view.Should().Contain(
            "buildQueryCard(normalizeQueryEntry(q), suppContainer)");
    }

    [Fact]
    public async Task Operation_type_editor_preserves_values_and_serializes_correctly()
    {
        var test = RepoFile(
            "DotNet/Link.UI.Tests/query-plan-operation-type.test.js");

        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        start.ArgumentList.Add("--test");
        start.ArgumentList.Add(test);

        using var process = Process.Start(start);
        process.Should().NotBeNull();

        var stdoutTask = process!.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(30000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("node --test did not finish");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        process.ExitCode.Should().Be(
            0, stdout + Environment.NewLine + stderr);
    }

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);

        while (dir is not null &&
               !File.Exists(Path.Combine(
                   dir.FullName, "DotNet", "Link.UI", "Link.UI.csproj")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull();

        return Path.Combine(
            dir!.FullName,
            relative.Replace('/', Path.DirectorySeparatorChar));
    }
}
