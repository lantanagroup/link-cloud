using System.Text.Json;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Configuration;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using LantanaGroup.Link.MeasureEvalFirely.Measurement;
using LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;
using LantanaGroup.Link.Shared.Application.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Measurement;

[CollectionDefinition(nameof(MeasurementCollection), DisableParallelization = true)]
public class MeasurementCollection : ICollectionFixture<CompiledMeasureFixture>;

/// <summary>
/// Not run in parallel with other tests: one of them compares the memory of all threads.
/// </summary>
[Collection(nameof(MeasurementCollection))]
public class EvaluationMeasurementTests(CompiledMeasureFixture fixture)
{
    private readonly RecordingLogger _logger = new();

    [Fact]
    public void Run_SwitchedOff_ReturnsTheReportAndLogsNothing()
    {
        var expected = new MeasureReport();

        var report = Run(new MeasurementSettings(), () => expected);

        Assert.Same(expected, report);
        Assert.Empty(_logger.Messages);
    }

    [Fact]
    public void Run_SwitchedOn_LogsWhatTheEvaluationCost()
    {
        byte[]? kept = null;
        Run(new MeasurementSettings { Enabled = true, RunId = "run-1" }, () =>
        {
            kept = new byte[1_000_000];
            Thread.Sleep(20);
            return CreateReport();
        });

        var record = Assert.Single(ReadRecords());
        Assert.NotNull(kept);
        Assert.InRange(record.GetProperty("durationMicros").GetInt64(), 15_000, 5_000_000);
        Assert.InRange(record.GetProperty("allocatedBytes").GetInt64(), 1_000_000, 1_100_000);
        Assert.Equal(700, record.GetProperty("parseMicros").GetInt64());
        Assert.Equal("Initial", record.GetProperty("phase").GetString());
        Assert.Equal(3, record.GetProperty("inputResources").GetInt32());
        Assert.Equal(1, record.GetProperty("outputResources").GetInt32());
        Assert.Equal(1, record.GetProperty("initialPopulationCount").GetInt32());
    }

    [Fact]
    public void Run_WritesTheFieldsThatMeasureEvalWrites()
    {
        Run(new MeasurementSettings { Enabled = true, RunId = "run-1" }, CreateReport);

        using var contract = JsonDocument.Parse(ReferenceData.ReadContract("evaluation-measurement.json"));
        Assert.Equal(Describe(contract.RootElement), Describe(Assert.Single(ReadRecords())));
    }

    [Fact]
    public void Run_MarksTheFirstEvaluationsAsWarmup()
    {
        var measurement = Create(new MeasurementSettings { Enabled = true, WarmupEvaluations = 2 });

        for (var i = 0; i < 3; i++)
        {
            Run(measurement, CreateReport);
        }

        Assert.Equal([1L, 2L, 3L], ReadRecords().Select(record => record.GetProperty("sequence").GetInt64()));
        Assert.Equal([true, true, false], ReadRecords().Select(record => record.GetProperty("warmup").GetBoolean()));
    }

    [Fact]
    public void Run_EvaluationFails_ThrowsAndLogsNothing()
    {
        Assert.Throws<InvalidOperationException>(
            () => Run(new MeasurementSettings { Enabled = true }, () => throw new InvalidOperationException()));
        Assert.Empty(_logger.Messages);
    }

    /// <summary>
    /// The memory measured is that of the evaluating thread, so it is complete only if the engine uses no other.
    /// </summary>
    [Fact]
    public void Evaluate_AllocatesOnTheCallingThreadOnly()
    {
        var name = "Patient-2bde0cec-001.supplemental.json";
        Evaluate(ReferenceData.ReadInput(name).ToList());
        var resources = ReferenceData.ReadInput(name).ToList();

        var allThreads = GC.GetTotalAllocatedBytes(precise: true);
        var thisThread = GC.GetAllocatedBytesForCurrentThread();
        Evaluate(resources);
        thisThread = GC.GetAllocatedBytesForCurrentThread() - thisThread;
        allThreads = GC.GetTotalAllocatedBytes(precise: true) - allThreads;

        Assert.True(thisThread > 1_000_000);
        Assert.InRange(allThreads, thisThread, thisThread * 1.02);
    }

    private void Evaluate(List<Resource> resources)
    {
        MeasureEvaluator.Evaluate(
            fixture.Measure,
            new DateTime(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2023, 12, 31, 23, 59, 59, DateTimeKind.Utc),
            "Patient-2bde0cec-001",
            resources);
    }

    private static MeasureReport CreateReport()
    {
        return new MeasureReport
        {
            Contained = [new Patient()],
            Group =
            [
                new MeasureReport.GroupComponent
                {
                    Population =
                    [
                        new MeasureReport.PopulationComponent
                        {
                            Code = new CodeableConcept("http://terminology.hl7.org/CodeSystem/measure-population", "initial-population"),
                            Count = 1
                        }
                    ]
                }
            ]
        };
    }

    private MeasureReport Run(MeasurementSettings settings, Func<MeasureReport> evaluate)
    {
        return Run(Create(settings), evaluate);
    }

    private static MeasureReport Run(EvaluationMeasurement measurement, Func<MeasureReport> evaluate)
    {
        var status = new PatientEvaluationStatus { FacilityId = "facility-1", CorrelationId = "c", PatientId = "patient-1", ReportableEvent = "Discharge" };
        return measurement.Run(evaluate, status, "measure-1", QueryType.Initial, 3, TimeSpan.FromMicroseconds(700));
    }

    private EvaluationMeasurement Create(MeasurementSettings settings)
    {
        return new EvaluationMeasurement(Options.Create(settings), _logger);
    }

    private IEnumerable<JsonElement> ReadRecords()
    {
        return _logger.Messages.Select(message =>
        {
            Assert.StartsWith("EVALUATION_MEASUREMENT {", message);
            return JsonDocument.Parse(message["EVALUATION_MEASUREMENT ".Length..]).RootElement;
        });
    }

    private static IEnumerable<string> Describe(JsonElement record)
    {
        return record.EnumerateObject().Select(field =>
            $"{field.Name}: {(field.Value.ValueKind == JsonValueKind.True ? JsonValueKind.False : field.Value.ValueKind)}");
    }

    private sealed class RecordingLogger : ILogger<EvaluationMeasurement>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}
