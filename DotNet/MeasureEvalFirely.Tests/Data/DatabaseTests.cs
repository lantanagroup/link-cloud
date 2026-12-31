using System.Text;
using System.Text.Json.Nodes;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.MeasureEvalFirely.MeasureImport;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Data;

[Collection(SqlServerCollection.Name)]
public class DatabaseTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task Migrations_GoUpDownAndUpAgain()
    {
        await using var database = await sqlServer.CreateDatabaseAsync("migrations");
        var migrator = database.GetService<IMigrator>();

        await migrator.MigrateAsync(Migration.InitialDatabase);
        Assert.Equal(["__EFMigrationsHistory"], await TablesAsync(database));

        await migrator.MigrateAsync();
        Assert.Equal(5, (await TablesAsync(database)).Count);
        Assert.False(database.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Import_IsVerified_UntilEitherSideChanges()
    {
        await using var database = await sqlServer.CreateDatabaseAsync("import");
        var source = ReferenceData.ReadMeasureBundle();

        Assert.Equal(["it has not been imported"], await FindDifferencesAsync(database, source));

        // Twice: an import replaces the one before.
        await SaveAsync(database, source);
        await SaveAsync(database, source);
        Assert.Empty(await FindDifferencesAsync(database, source));

        var differences = await FindDifferencesAsync(database, ChangeCql(source, "NHSNHelpers"));
        Assert.Contains(differences, difference => difference.StartsWith("MeasureEval's bundle has changed"));
        Assert.Contains("the CQL of NHSNHelpers-0.0.002 is not the CQL that was translated", differences);

        await database.MeasureLibraries.Where(library => library.Name == "FHIRHelpers")
                      .ExecuteUpdateAsync(update => update.SetProperty(library => library.Cql, "library FHIRHelpers"));
        Assert.Equal(
            ["the CQL of FHIRHelpers-4.0.2 is not the CQL that was translated"],
            await FindDifferencesAsync(database, source));
    }

    [Fact]
    public async Task PatientStatus_KeepsUtcDates_AndIsUniquePerCorrelation()
    {
        await using var database = await sqlServer.CreateDatabaseAsync("status");
        database.PatientEvaluationStatuses.Add(CreateStatus());
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        var report = (await database.PatientEvaluationStatuses.Include(status => status.Reports).SingleAsync()).Reports.Single();
        Assert.Equal(ReferenceData.PeriodStart, report.StartDate);
        Assert.Equal(DateTimeKind.Utc, report.StartDate.Kind);
        Assert.Null(report.Reportable);

        database.PatientEvaluationStatuses.Add(CreateStatus());
        await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
    }

    private static PatientEvaluationStatus CreateStatus()
    {
        return new PatientEvaluationStatus
        {
            FacilityId = "facility",
            CorrelationId = "correlation",
            PatientId = "patient",
            ReportableEvent = "Discharge",
            Reports =
            [
                new PatientEvaluationReport
                {
                    ReportType = ReferenceData.MeasureId,
                    StartDate = ReferenceData.PeriodStart,
                    EndDate = ReferenceData.PeriodEnd,
                    Frequency = "Monthly",
                    ReportTrackingId = "report"
                }
            ]
        };
    }

    private static Task SaveAsync(MeasureEvalFirelyDbContext database, string source)
    {
        var elm = CqlLibrary.ReadAll(source).ToDictionary(library => library, _ => new ElmLibrary("{}", "5.8.0", "options"));
        return MeasureCopy.SaveAsync(database, ReferenceData.MeasureId, source, elm, CancellationToken.None);
    }

    private static Task<IReadOnlyList<string>> FindDifferencesAsync(MeasureEvalFirelyDbContext database, string source)
    {
        return MeasureCopy.FindDifferencesAsync(database, ReferenceData.MeasureId, source, CancellationToken.None);
    }

    private static async Task<List<string>> TablesAsync(MeasureEvalFirelyDbContext database)
    {
        return await database.Database.SqlQuery<string>($"select name as Value from sys.tables").ToListAsync();
    }

    private static string ChangeCql(string bundleJson, string libraryName)
    {
        var bundle = JsonNode.Parse(bundleJson)!;
        var library = bundle["entry"]!.AsArray().Select(entry => entry!["resource"]!)
                                      .Single(resource => resource["resourceType"]!.GetValue<string>() == "Library"
                                                          && resource["name"]!.GetValue<string>() == libraryName);
        var content = library["content"]!.AsArray().Single(item => item!["contentType"]!.GetValue<string>() == "text/cql")!;
        var cql = Encoding.UTF8.GetString(Convert.FromBase64String(content["data"]!.GetValue<string>()));
        content["data"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(cql + "\n// changed"));
        return bundle.ToJsonString();
    }
}
