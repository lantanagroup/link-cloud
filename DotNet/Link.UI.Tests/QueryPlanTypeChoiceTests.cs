using FluentAssertions;
using Xunit;

namespace Link.UI.Tests;

/// <summary>
/// The facility Query plan section lets a new plan be any of the four types
/// (Discharge, Daily, Weekly, Monthly), matching the Admin UI Type dropdown.
/// </summary>
public class QueryPlanTypeChoiceTests
{
    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DotNet", "Link.UI", "Link.UI.csproj")))
            dir = dir.Parent;

        dir.Should().NotBeNull();
        return Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private static string Editor() => File.ReadAllText(RepoFile("DotNet/Link.UI/Views/Shared/_FhirQueryEditor.cshtml"));

    private static string Script() => File.ReadAllText(RepoFile("DotNet/Link.UI/wwwroot/js/facility-save.js"));

    [Fact]
    public void New_plan_editor_offers_a_type_choice_built_from_every_query_plan_type()
    {
        var editor = Editor();
        var addStart = editor.IndexOf("@if (planAdding)", StringComparison.Ordinal);
        var formStart = editor.IndexOf("id=\"queryPlanForm\"", StringComparison.Ordinal);
        addStart.Should().BeGreaterThan(-1);
        formStart.Should().BeGreaterThan(addStart);

        var addHeader = editor.Substring(addStart, formStart - addStart);
        addHeader.Should().Contain("<select id=\"queryPlanType\"");
        addHeader.Should().Contain("@foreach (var planType in FacilityAcquisitionRules.QueryPlanTypes)");
        addHeader.Should().Contain("<option value=\"@planType\"");
        addHeader.Should().NotContain("New @plan.Type plan");

        Link.UI.Services.FacilityAcquisitionRules.QueryPlanTypes
            .Should().BeEquivalentTo(new[] { "Discharge", "Daily", "Weekly", "Monthly" });
    }

    [Fact]
    public void Type_choice_leaves_out_types_the_facility_already_has_and_keeps_the_current_one()
    {
        var editor = Editor();
        editor.Should().Contain("var typeTaken = Model.ExistingQueryPlanTypes.Contains(planType, StringComparer.OrdinalIgnoreCase);");
        editor.Should().Contain("if (isCurrentType || !typeTaken)");
        editor.Should().Contain("selected=\"@(isCurrentType ? \"selected\" : null)\"");
    }

    [Fact]
    public void Saved_plan_type_is_posted_from_the_hidden_type_field_for_create_and_update()
    {
        var editor = Editor();
        editor.Should().Contain("<input type=\"hidden\" name=\"Type\" value=\"@plan.Type\" />");
        editor.Should().Contain("asp-action=\"SaveQueryPlan\"");
    }

    [Fact]
    public void Existing_plans_of_any_type_keep_their_own_edit_and_delete_actions()
    {
        var editor = Editor();
        editor.Should().Contain("data-plan-type=\"@summary.Type\"");
        editor.Should().Contain("asp-route-planType=\"@summary.Type\" asp-route-planEdit=\"edit\"");
        editor.Should().Contain("<input type=\"hidden\" name=\"type\" value=\"@summary.Type\" />");
    }

    [Fact]
    public void Changing_the_type_reloads_the_new_plan_editor_for_that_type()
    {
        var js = Script();
        var start = js.IndexOf("function wirePlanSelect(", StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1);
        var body = js.Substring(start, 2200);
        body.Should().Contain("#queryPlanType");
        body.Should().Contain("url.searchParams.set(\"planType\", next);");
        body.Should().Contain("swapItem(url.toString(), item.id)");
        // planEdit is left on the URL, so the reloaded section stays in add mode.
        body.Should().NotContain("searchParams.delete(\"planEdit\")");
    }

    [Fact]
    public void Switching_type_on_an_untouched_new_plan_does_not_ask_to_discard()
    {
        var js = Script();
        js.Should().Contain("form.setAttribute(\"data-plan-edited\", \"1\");");
        js.Should().Contain("if (sectionDirty(item) && !armedUntouched) {");
    }

    [Fact]
    public void Query_plan_swaps_keep_a_plan_type_that_the_link_already_names()
    {
        Script().Should().Contain("if (select && select.value && (swapId !== \"queryPlanItem\" || !url.searchParams.has(\"planType\"))) url.searchParams.set(\"planType\", select.value);");
    }

    [Fact]
    public void Swaps_in_other_sections_follow_the_current_new_plan_type()
    {
        // Reporting organization choices carry the plan type from the original page load.
        Editor().Should().Contain("data-facility-swap=\"reportingOrgItem\"");
        Script().Should().Contain("swapId !== \"queryPlanItem\"");
        Script().Should().NotContain("withPlanType(url)");
    }

    [Fact]
    public void Untouched_exception_only_applies_when_the_armed_new_plan_is_the_only_pending_change()
    {
        Script().Should().Contain("dirtyElements.length === 1 && dirtyElements[0] === armed;");
    }

    [Fact]
    public void A_second_type_change_is_ignored_while_the_previous_swap_is_loading()
    {
        var js = Script();
        js.Should().Contain("if (select.getAttribute(\"data-swapping\") === \"1\")");
        js.Should().Contain("select.setAttribute(\"data-swapping\", \"1\")");
        js.Should().Contain("select.removeAttribute(\"data-swapping\")");
    }

    [Fact]
    public void Facility_save_button_is_disabled_while_a_query_plan_type_swap_is_in_flight()
    {
        var js = Script();
        js.Should().Contain("function planTypeSwapPending()");
        js.Should().Contain("button.disabled = !dirty || saving || planTypeSwapPending();");
    }

    [Fact]
    public void Save_all_does_not_submit_while_a_query_plan_type_swap_is_in_flight()
    {
        var js = Script();
        var start = js.IndexOf("function saveAll()", StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1);
        js.Substring(start, 200).Should().Contain("if (saving || planTypeSwapPending() || !isDirty()) return;");
    }

    [Fact]
    public void In_flight_type_swap_state_is_cleared_after_success_and_failure()
    {
        var js = Script();
        var start = js.IndexOf("function wirePlanSelect(", StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1);
        var body = js.Substring(start, 2600);
        var fin = body.IndexOf("}).finally(function () {", StringComparison.Ordinal);
        fin.Should().BeGreaterThan(-1);
        var after = body.Substring(fin, 400);
        after.Should().Contain("select.removeAttribute(\"data-swapping\");");
        after.Should().Contain("refreshFlag();");
    }
}
