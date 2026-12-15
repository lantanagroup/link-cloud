using FluentAssertions;
using Link.UI.Models;
using Link.UI.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Link.UI.Tests;

public class ShellAccessGateTests
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/api/login")]
    [InlineData("/api/user")]
    public void Anonymous_off_keeps_health_and_api_open(string path)
    {
        var decision = ShellAccessGate.Evaluate(false, false, path, user: null, out var message);

        decision.Should().Be(ShellAccessGate.Decision.Continue);
        message.Should().BeNull();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Tenants")]
    [InlineData("/css/site.css")]
    [InlineData("/hubs/link")]
    [InlineData("/hubs/runs")]
    [InlineData("/hubs/cleanup")]
    [InlineData("/Home/overview")]
    [InlineData("/Home/overview/data")]
    public void Anonymous_off_blocks_the_shell(string path)
    {
        var decision = ShellAccessGate.Evaluate(false, false, path, user: null, out var message);

        decision.Should().Be(ShellAccessGate.Decision.Unavailable);
        message.Should().Be(ShellAccessGate.AnonymousBlockedMessage);
    }

    [Fact]
    public void Require_session_redirects_when_anonymous_access_is_off()
    {
        var decision = ShellAccessGate.Evaluate(
            allowAnonymousAccess: false,
            requireBffSession: true,
            path: "/",
            user: new AdminBffUser { IsAuthenticated = false },
            out var message);

        decision.Should().Be(ShellAccessGate.Decision.RedirectToLogin);
        message.Should().BeNull();
    }

    [Fact]
    public void Require_session_returns_503_when_admin_bff_cannot_be_checked()
    {
        var decision = ShellAccessGate.Evaluate(true, true, "/Tenants", user: null, out var message);

        decision.Should().Be(ShellAccessGate.Decision.Unavailable);
        message.Should().Be(ShellAccessGate.SessionCheckFailedMessage);
    }

    [Fact]
    public void Require_session_allows_a_signed_in_user_and_static_files()
    {
        ShellAccessGate.Evaluate(
                true,
                true,
                "/",
                new AdminBffUser { IsAuthenticated = true, Email = "ada@example.com" },
                out _)
            .Should().Be(ShellAccessGate.Decision.Continue);

        ShellAccessGate.Evaluate(false, true, "/css/site.css", user: null, out _)
            .Should().Be(ShellAccessGate.Decision.Continue);

        ShellAccessGate.Evaluate(false, true, "/logout", user: null, out _)
            .Should().Be(ShellAccessGate.Decision.Continue);
    }

    [Theory]
    [InlineData("/hubs/link")]
    [InlineData("/hubs/runs")]
    [InlineData("/hubs/cleanup")]
    public void Require_session_signs_in_before_a_hub_connects(string path)
    {
        ShellAccessGate.Evaluate(
                false,
                true,
                path,
                new AdminBffUser { IsAuthenticated = false },
                out _)
            .Should().Be(ShellAccessGate.Decision.RedirectToLogin);
    }

    [Fact]
    public void A_signed_in_user_may_open_the_link_hub_without_being_an_operator()
    {
        ShellAccessGate.Evaluate(false, true, "/hubs/link", SignedIn(), out var message)
            .Should().Be(ShellAccessGate.Decision.Continue);
        message.Should().BeNull();
    }

    [Theory]
    [InlineData("/Home/overview")]
    [InlineData("/Home/overview/data")]
    public void Overview_requires_the_same_sign_in_as_the_shell(string path)
    {
        ShellAccessGate.Evaluate(false, false, path, user: null, out var blocked)
            .Should().Be(ShellAccessGate.Decision.Unavailable);
        blocked.Should().Be(ShellAccessGate.AnonymousBlockedMessage);

        ShellAccessGate.Evaluate(
                false,
                true,
                path,
                new AdminBffUser { IsAuthenticated = false },
                out _)
            .Should().Be(ShellAccessGate.Decision.RedirectToLogin);

        ShellAccessGate.Evaluate(
                false,
                true,
                path,
                new AdminBffUser { IsAuthenticated = true, Email = "ada@example.com" },
                out _)
            .Should().Be(ShellAccessGate.Decision.Continue);

        ShellAccessGate.Evaluate(true, false, path, user: null, out var open)
            .Should().Be(ShellAccessGate.Decision.Continue);
        open.Should().BeNull();
    }

    [Fact]
    public void Anonymous_on_leaves_the_hubs_open()
    {
        ShellAccessGate.Evaluate(true, false, "/hubs/runs", user: null, out var message)
            .Should().Be(ShellAccessGate.Decision.Continue);
        message.Should().BeNull();
    }

    [Fact]
    public void Anonymous_on_without_session_requirement_leaves_the_shell_open()
    {
        ShellAccessGate.Evaluate(true, false, "/Tenants", user: null, out var message)
            .Should().Be(ShellAccessGate.Decision.Continue);
        message.Should().BeNull();
    }

    [Theory]
    [InlineData("/api/runs")]
    [InlineData("/api/runs/metrics")]
    [InlineData("/api/runs/start")]
    [InlineData("/api/api-health-runs/start-all")]
    [InlineData("/api/api-health-runs/start-all-for-pipeline")]
    [InlineData("/api/api-health-runs/22222222-2222-2222-2222-222222222222/status")]
    [InlineData("/api/api-health-runs/22222222-2222-2222-2222-222222222222/results")]
    [InlineData("/api/ehr-systems/readiness")]
    [InlineData("/api/ehr-systems/local/readiness")]
    [InlineData("/api/report-batches")]
    [InlineData("/api/report-batch-settings")]
    public void Anonymous_off_closes_native_automation_apis_when_bearer_is_disabled(string path)
    {
        ShellAccessGate.IsClosedNativeApi(false, false, false, path).Should().BeTrue();
    }

    [Theory]
    [InlineData("/api/runs/metrics")]
    [InlineData("/api/api-health-runs/start-all-for-pipeline")]
    [InlineData("/api/ehr-systems/readiness")]
    [InlineData("/api/ehr-systems/local/readiness")]
    [InlineData("/api/report-batches")]
    [InlineData("/api/report-batches/11111111-1111-1111-1111-111111111111")]
    [InlineData("/api/report-batch-settings")]
    public void Bearer_enabled_leaves_bearer_routes_to_the_auth_middleware(string path)
    {
        ShellAccessGate.IsClosedNativeApi(false, false, true, path).Should().BeFalse();
    }

    [Theory]
    [InlineData("/api/api-health-runs/start-all")]
    [InlineData("/api/api-health-runs/22222222-2222-2222-2222-222222222222/status")]
    [InlineData("/api/api-health-runs/22222222-2222-2222-2222-222222222222/results")]
    public void Bearer_enabled_still_closes_routes_that_are_not_bearer_protected(string path)
    {
        ShellAccessGate.IsClosedNativeApi(false, false, true, path).Should().BeTrue();
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/api/login")]
    [InlineData("/api/user")]
    [InlineData("/Tenants")]
    [InlineData("/hubs/runs")]
    public void The_closure_does_not_apply_outside_the_native_automation_api(string path)
    {
        ShellAccessGate.IsClosedNativeApi(false, false, false, path).Should().BeFalse();
    }

    [Fact]
    public void Anonymous_dev_mode_leaves_the_native_automation_api_open()
    {
        ShellAccessGate.IsClosedNativeApi(true, false, false, "/api/runs/metrics").Should().BeFalse();
        ShellAccessGate.IsClosedNativeApi(true, false, false, "/api/api-health-runs/start-all").Should().BeFalse();
        ShellAccessGate.IsClosedNativeApi(true, false, false, "/api/runs/start").Should().BeFalse();
    }

    [Fact]
    public void Sign_in_required_closes_native_automation_apis_even_when_anonymous_access_is_on()
    {
        ShellAccessGate.IsClosedNativeApi(true, true, false, "/api/runs/start").Should().BeTrue();
        ShellAccessGate.IsClosedNativeApi(true, true, false, "/api/runs").Should().BeTrue();
        ShellAccessGate.IsClosedNativeApi(true, true, false, "/api/api-health-runs/start-all").Should().BeTrue();
    }

    [Fact]
    public void Sign_in_required_still_leaves_bearer_routes_to_the_auth_middleware()
    {
        ShellAccessGate.IsClosedNativeApi(true, true, true, "/api/runs/start").Should().BeFalse();
        ShellAccessGate.IsClosedNativeApi(true, true, true, "/api/runs/metrics").Should().BeFalse();
        ShellAccessGate.IsClosedNativeApi(true, true, true, "/api/api-health-runs/start-all-for-pipeline").Should().BeFalse();
        ShellAccessGate.IsClosedNativeApi(true, true, true, "/api/api-health-runs/start-all").Should().BeTrue();
    }

    [Theory]
    [InlineData("/Automation")]
    [InlineData("/Automation/Run")]
    [InlineData("/Cleanup")]
    [InlineData("/Metrics")]
    [InlineData("/ApiHealth")]
    [InlineData("/Runs")]
    [InlineData("/hubs/runs")]
    [InlineData("/hubs/cleanup")]
    public void An_operator_may_open_automation_paths(string path)
    {
        ShellAccessGate.Evaluate(false, true, path, Operator(), out var message)
            .Should().Be(ShellAccessGate.Decision.Continue);
        message.Should().BeNull();
    }

    [Theory]
    [InlineData("/Automation")]
    [InlineData("/Cleanup")]
    [InlineData("/Metrics")]
    [InlineData("/ApiHealth")]
    [InlineData("/Runs")]
    [InlineData("/hubs/runs")]
    [InlineData("/hubs/cleanup")]
    public void A_signed_in_non_operator_is_forbidden_on_automation_paths(string path)
    {
        ShellAccessGate.Evaluate(false, true, path, SignedIn(), out var message)
            .Should().Be(ShellAccessGate.Decision.Forbidden);
        message.Should().BeNull();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Tenants")]
    [InlineData("/Home/overview")]
    [InlineData("/Home/overview/data")]
    [InlineData("/hubs/link")]
    public void A_signed_in_non_operator_keeps_non_automation_paths(string path)
    {
        ShellAccessGate.Evaluate(false, true, path, SignedIn(), out var message)
            .Should().Be(ShellAccessGate.Decision.Continue);
        message.Should().BeNull();
    }

    [Theory]
    [InlineData("/Automation")]
    [InlineData("/hubs/runs")]
    [InlineData("/hubs/cleanup")]
    [InlineData("/Metrics")]
    public void Anonymous_dev_mode_leaves_automation_paths_open(string path)
    {
        ShellAccessGate.Evaluate(true, false, path, user: null, out var message)
            .Should().Be(ShellAccessGate.Decision.Continue);
        message.Should().BeNull();
    }

    [Theory]
    [InlineData("/Automation")]
    [InlineData("/hubs/runs")]
    public void Sign_in_redirect_wins_for_an_unauthenticated_user_on_an_automation_path(string path)
    {
        ShellAccessGate.Evaluate(
                false,
                true,
                path,
                new AdminBffUser { IsAuthenticated = false },
                out var message)
            .Should().Be(ShellAccessGate.Decision.RedirectToLogin);
        message.Should().BeNull();
    }

    [Fact]
    public void A_missing_session_check_wins_over_the_operator_gate()
    {
        ShellAccessGate.Evaluate(true, true, "/Automation", user: null, out var message)
            .Should().Be(ShellAccessGate.Decision.Unavailable);
        message.Should().Be(ShellAccessGate.SessionCheckFailedMessage);
    }

    [Theory]
    [InlineData("/api/runs")]
    [InlineData("/api/api-health-runs/start-all-for-pipeline")]
    public void Bearer_routes_stay_outside_the_operator_gate(string path)
    {
        ShellAccessGate.IsSessionPublic(path).Should().BeTrue();
        ShellAccessGate.Evaluate(false, true, path, SignedIn(), out _).Should().Be(ShellAccessGate.Decision.Continue);
        ShellAccessGate.Evaluate(false, true, path, user: null, out _).Should().Be(ShellAccessGate.Decision.Continue);
    }

    [Theory]
    [InlineData("/hubs/runs")]
    [InlineData("/hubs/cleanup")]
    public void Automation_hubs_are_not_session_public(string path)
    {
        ShellAccessGate.IsSessionPublic(path).Should().BeFalse();
    }

    [Theory]
    [InlineData("/ApiHealth/RunAllStream/x.txt")]
    [InlineData("/Cleanup/SaveSettings/x.txt")]
    public void A_dotted_segment_on_an_automation_path_stays_behind_the_gate(string path)
    {
        // The same predicate decides whether Program loads the session user.
        ShellAccessGate.IsSessionPublic(path).Should().BeFalse();

        ShellAccessGate.Evaluate(false, true, path, SignedIn(), out _)
            .Should().Be(ShellAccessGate.Decision.Forbidden);

        ShellAccessGate.Evaluate(
                false,
                true,
                path,
                new AdminBffUser { IsAuthenticated = false },
                out _)
            .Should().Be(ShellAccessGate.Decision.RedirectToLogin);

        ShellAccessGate.Evaluate(false, true, path, Operator(), out _)
            .Should().Be(ShellAccessGate.Decision.Continue);
    }

    [Fact]
    public void A_static_file_stays_open_without_a_session()
    {
        ShellAccessGate.IsSessionPublic("/css/site.css").Should().BeTrue();
        ShellAccessGate.Evaluate(false, true, "/css/site.css", user: null, out _)
            .Should().Be(ShellAccessGate.Decision.Continue);
    }

    [Fact]
    public void Operator_means_the_link_admin_permission()
    {
        AutomationAccess.IsOperator(null).Should().BeFalse();
        AutomationAccess.IsOperator(SignedIn()).Should().BeFalse();
        AutomationAccess.IsOperator(new AdminBffUser
        {
            IsAuthenticated = true,
            Permissions = ["SomethingElse"]
        }).Should().BeFalse();
        AutomationAccess.IsOperator(Operator()).Should().BeTrue();
    }

    [Fact]
    public void The_shell_shows_automation_to_operators_and_to_anonymous_dev_mode()
    {
        AutomationAccess.ShowInShell(false, true, Operator()).Should().BeFalse();
        AutomationAccess.ShowInShell(true, false, user: null).Should().BeTrue();
        AutomationAccess.ShowInShell(true, true, Operator()).Should().BeTrue();
        AutomationAccess.ShowInShell(true, true, SignedIn()).Should().BeFalse();
        AutomationAccess.ShowInShell(true, true, user: null).Should().BeFalse();
    }

    private static AdminBffUser SignedIn() => new()
    {
        IsAuthenticated = true,
        Email = "ada@example.com"
    };

    private static AdminBffUser Operator() => new()
    {
        IsAuthenticated = true,
        Email = "ada@example.com",
        Permissions = ["IsLinkAdmin"]
    };
}

