using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.MeasureEvalFirely.MeasureImport;

/// <summary>
/// Writes measures to SQL Server, and checks that they still match what MeasureEval evaluates.
/// </summary>
public static class MeasureCopy
{
    /// <summary>
    /// Stores a measure and its ELM, replacing an earlier copy.
    /// </summary>
    public static async Task SaveAsync(
        MeasureEvalFirelyDbContext database,
        string measureId,
        string bundleJson,
        IReadOnlyDictionary<CqlLibrary, ElmLibrary> libraries,
        CancellationToken cancellationToken)
    {
        var measure = new MeasureDefinition
        {
            Id = measureId,
            BundleJson = bundleJson,
            SourceHash = MeasureSourceHash.Compute(bundleJson),
            ImportedDate = DateTime.UtcNow,
            Libraries = libraries.Select(pair => new MeasureLibrary
            {
                MeasureDefinitionId = measureId,
                Name = pair.Key.Name,
                Version = pair.Key.Version,
                Cql = pair.Key.Cql,
                ElmJson = pair.Value.Json,
                TranslatorVersion = pair.Value.TranslatorVersion,
                TranslatorOptions = pair.Value.TranslatorOptions
            }).ToList()
        };

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.MeasureDefinitions.Where(existing => existing.Id == measureId).ExecuteDeleteAsync(cancellationToken);
        database.MeasureDefinitions.Add(measure);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        database.ChangeTracker.Clear();
    }

    /// <summary>
    /// Compares the copy in SQL Server with MeasureEval's bundle, and returns what differs.
    /// </summary>
    public static async Task<IReadOnlyList<string>> FindDifferencesAsync(
        MeasureEvalFirelyDbContext database,
        string measureId,
        string sourceBundleJson,
        CancellationToken cancellationToken)
    {
        var copy = await database.MeasureDefinitions.AsNoTracking()
                                 .Include(measure => measure.Libraries)
                                 .FirstOrDefaultAsync(measure => measure.Id == measureId, cancellationToken);
        if (copy is null)
        {
            return ["it has not been imported"];
        }

        var differences = new List<string>();
        var sourceHash = MeasureSourceHash.Compute(sourceBundleJson);
        if (sourceHash != copy.SourceHash)
        {
            differences.Add($"MeasureEval's bundle has changed since the import on {copy.ImportedDate:u}");
        }

        if (MeasureSourceHash.Compute(copy.BundleJson) != copy.SourceHash)
        {
            differences.Add("the bundle in SQL Server has changed since the import");
        }

        // The service runs the ELM, so the CQL it came from has to be the CQL that MeasureEval runs.
        var sourceLibraries = CqlLibrary.ReadAll(sourceBundleJson);
        foreach (var library in sourceLibraries)
        {
            if (copy.Libraries.SingleOrDefault(row => row.Name == library.Name) is not { } row
                || row.Version != library.Version
                || row.Cql != library.Cql)
            {
                differences.Add($"the CQL of {library.FileName} is not the CQL that was translated");
            }
        }

        foreach (var row in copy.Libraries.Where(row => sourceLibraries.All(library => library.Name != row.Name)))
        {
            differences.Add($"{row.Name} is not in MeasureEval's bundle");
        }

        return differences;
    }
}
