using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.MeasureImport;
using Microsoft.EntityFrameworkCore;

const string usage = """
    Copies measures from MeasureEval's Mongo database to MeasureEvalFirely's SQL Server database, translating their
    CQL to ELM. Needs Docker.

    MeasureEvalFirely.MeasureImport [--verify] [--measure <id>]... [--mongo <connection>] [--mongo-database <name>] [--sql <connection>]

      --verify          Changes nothing. Checks that both databases hold the same measures; exits with 1 if not.
      --measure         A measure id. May be repeated. Default: NHSNAcuteCareHospitalMonthlyInitialPopulation.
      --mongo           Default: MONGO_CONNECTION, else the local Docker Compose instance.
      --mongo-database  Default: link-measureeval.
      --sql             Default: ConnectionStrings__DatabaseConnection.
    """;

var verify = false;
var measureIds = new List<string>();
var mongo = Environment.GetEnvironmentVariable("MONGO_CONNECTION") ?? "mongodb://localhost:17017/?directConnection=true";
var mongoDatabase = "link-measureeval";
var sql = Environment.GetEnvironmentVariable("ConnectionStrings__DatabaseConnection");

for (var index = 0; index < args.Length; index++)
{
    string Value() => ++index < args.Length ? args[index] : throw new ImportException($"{args[index - 1]} needs a value.");
    try
    {
        switch (args[index])
        {
            case "--verify": verify = true; break;
            case "--measure": measureIds.Add(Value()); break;
            case "--mongo": mongo = Value(); break;
            case "--mongo-database": mongoDatabase = Value(); break;
            case "--sql": sql = Value(); break;
            default: throw new ImportException($"Unknown option {args[index]}.");
        }
    }
    catch (ImportException ex)
    {
        Console.Error.WriteLine($"{ex.Message}\n\n{usage}");
        return 2;
    }
}

if (string.IsNullOrWhiteSpace(sql))
{
    Console.Error.WriteLine($"No SQL Server connection.\n\n{usage}");
    return 2;
}

if (measureIds.Count == 0)
{
    measureIds.Add("NHSNAcuteCareHospitalMonthlyInitialPopulation");
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    stop.Cancel();
};

try
{
    var source = new MeasureSource(mongo, mongoDatabase);
    await using var database = new MeasureEvalFirelyDbContext(
        new DbContextOptionsBuilder<MeasureEvalFirelyDbContext>().UseSqlServer(sql).Options);

    if (!verify)
    {
        await database.Database.MigrateAsync(stop.Token);
    }
    else if (!await database.Database.CanConnectAsync(stop.Token))
    {
        throw new ImportException("MeasureEvalFirely's database cannot be opened. Import first, or check the connection.");
    }

    var matches = true;
    foreach (var measureId in measureIds)
    {
        var bundle = await source.ReadBundleAsync(measureId, stop.Token);
        if (!verify)
        {
            var elm = await ElmTranslator.TranslateAsync(CqlLibrary.ReadAll(bundle), stop.Token);
            await MeasureCopy.SaveAsync(database, measureId, bundle, elm, stop.Token);
            Console.WriteLine($"{measureId}: imported {elm.Count} libraries, hash {MeasureSourceHash.Compute(bundle)}");
            continue;
        }

        var differences = await MeasureCopy.FindDifferencesAsync(database, measureId, bundle, stop.Token);
        matches &= differences.Count == 0;
        Console.WriteLine(differences.Count == 0
            ? $"{measureId}: matches, hash {MeasureSourceHash.Compute(bundle)}"
            : $"{measureId}: DIFFERS\n  - {string.Join("\n  - ", differences)}");
    }

    return matches ? 0 : 1;
}
catch (ImportException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
