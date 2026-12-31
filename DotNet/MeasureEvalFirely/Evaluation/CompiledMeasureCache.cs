using System.Diagnostics;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using Microsoft.EntityFrameworkCore;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.MeasureEvalFirely.Evaluation;

/// <summary>
/// The imported measures, compiled when the service starts. The host waits for this before it starts the listener, so
/// no patient's evaluation includes compiling. An imported measure is picked up by a restart.
/// </summary>
public sealed class CompiledMeasureCache(
    IServiceScopeFactory scopeFactory,
    ILoggerFactory loggerFactory) : IHostedService, IDisposable
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<CompiledMeasureCache>();
    private readonly Dictionary<string, CompiledMeasure> _measures = [];

    /// <exception cref="DeadLetterException">The measure is not in the database.</exception>
    public CompiledMeasure Get(string measureId)
    {
        return _measures.TryGetValue(measureId, out var measure)
            ? measure
            : throw new DeadLetterException($"Measure '{measureId}' has not been imported.");
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<MeasureEvalFirelyDbContext>();
        var definitions = await database.MeasureDefinitions
                                        .AsNoTracking()
                                        .Include(measure => measure.Libraries)
                                        .ToListAsync(cancellationToken);
        if (definitions.Count == 0)
        {
            throw new InvalidOperationException("The database has no measures. Run MeasureEvalFirely.MeasureImport first.");
        }

        foreach (var definition in definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var started = Stopwatch.GetTimestamp();
            var measure = CompiledMeasure.Compile(definition, loggerFactory);
            _measures.Add(definition.Id, measure);
            WarmUp(measure);
            _logger.LogInformation("Compiled measure {MeasureId} in {ElapsedMs:F0} ms.",
                                   definition.Id,
                                   Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        foreach (var measure in _measures.Values)
        {
            measure.Dispose();
        }
    }

    // The first evaluation builds what the engine keeps for all later ones. MeasureEval evaluates a patient without
    // data for the same reason.
    private static void WarmUp(CompiledMeasure measure)
    {
        var now = DateTime.UtcNow;
        MeasureEvaluator.Evaluate(measure, now.AddMonths(-1), now, "warm-up", [new Patient { Id = "warm-up" }]);
    }
}
