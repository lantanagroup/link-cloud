using System.Text;
using Azure;
using Confluent.Kafka;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Data.Sqlite;

namespace UnitTests.Report;

/// <summary>
/// Covers which failures are retried for the whole request, and when a request has no retry left.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionParticipantRulesTests
{
    public static TheoryData<Exception> RequestWideFailures => new()
    {
        new RequestFailedException(0, "unreachable"),
        new RequestFailedException(408, "timeout"),
        new RequestFailedException(429, "throttled"),
        new RequestFailedException(503, "busy"),
        new HttpRequestException(),
        new IOException(),
        new TimeoutException(),
        // The storage client's own network timeout; a shutdown is ruled out before the rule is asked.
        new TaskCanceledException(),
        new SqliteException("unreachable", 1),
        // EF Core wraps a transient database error when no retry strategy is configured.
        new InvalidOperationException("likely transient", new SqliteException("unreachable", 1)),
        // What the storage client throws once its own retries run out.
        new AggregateException(new RequestFailedException(0, "first"), new RequestFailedException(0, "second")),
        new ReportScrubException("failed", 3, new AggregateException(new RequestFailedException(503, "busy")))
    };

    public static TheoryData<Exception> ReportFailures => new()
    {
        new RequestFailedException(403, "forbidden"),
        new RequestFailedException(409, "leased"),
        new ReportScrubException("The report is not pending deletion"),
        new ReportScrubException("failed", 3, new RequestFailedException(403, "forbidden")),
        new ArgumentException("no report types")
    };

    [Theory]
    [MemberData(nameof(RequestWideFailures), DisableDiscoveryEnumeration = true)]
    public void IsRequestWide_OutageAnywhereInTheChain_IsTrue(Exception failure)
    {
        Assert.True(RetentionParticipantRules.IsRequestWide(failure));
    }

    [Theory]
    [MemberData(nameof(ReportFailures), DisableDiscoveryEnumeration = true)]
    public void IsRequestWide_FailureOfOneReport_IsFalse(Exception failure)
    {
        Assert.False(RetentionParticipantRules.IsRequestWide(failure));
    }

    // RetryListener dead-letters a count above the number of waits, so with three waits counts 1 to 3 are
    // retried, and the attempt that already carries 3 is the last.
    [Theory]
    [InlineData(null, 3, false)]
    [InlineData("1", 3, false)]
    [InlineData("2", 3, false)]
    [InlineData("3", 3, true)]
    [InlineData("4", 3, true)]
    [InlineData("not a number", 3, false)]
    [InlineData(null, 0, true)]
    public void IsLastAttempt_RetryCount_IsComparedWithTheConfiguredWaits(string? retryCount, int waits, bool expected)
    {
        var settings = new ConsumerSettings { ConsumerRetryDuration = Enumerable.Repeat("PT1S", waits).ToList() };

        Assert.Equal(expected, RetentionParticipantRules.IsLastAttempt(RetryHeaders(retryCount), settings));
    }

    [Fact]
    public void IsLastAttempt_RetriesDisabledOrNotConfigured_IsTrue()
    {
        var disabled = new ConsumerSettings { ConsumerRetryDuration = ["PT1S"], DisableRetryConsumer = true };

        Assert.True(RetentionParticipantRules.IsLastAttempt(new Headers(), disabled));
        Assert.True(RetentionParticipantRules.IsLastAttempt(null, new ConsumerSettings()));
    }

    private static Headers RetryHeaders(string? retryCount)
    {
        var headers = new Headers();
        if (retryCount is not null)
        {
            headers.Add("X-Retry-Count", Encoding.UTF8.GetBytes(retryCount));
        }

        return headers;
    }
}
