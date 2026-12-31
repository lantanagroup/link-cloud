using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;

namespace LantanaGroup.Link.MeasureEvalFirely.MeasureImport;

/// <summary>
/// Reads measure bundles from MeasureEval's database.
/// </summary>
public sealed class MeasureSource(string connectionString, string databaseName)
{
    private readonly IMongoCollection<BsonDocument> _measures =
        new MongoClient(connectionString).GetDatabase(databaseName).GetCollection<BsonDocument>("measureDefinition");

    /// <summary>
    /// Returns the bundle of a measure as FHIR JSON.
    /// </summary>
    public async Task<string> ReadBundleAsync(string measureId, CancellationToken cancellationToken)
    {
        var measure = await _measures.Find(Builders<BsonDocument>.Filter.Eq("_id", measureId))
                                     .FirstOrDefaultAsync(cancellationToken)
                      ?? throw new ImportException($"Measure '{measureId}' is not in MeasureEval's database.");

        return measure["bundle"].AsBsonDocument.ToJson(
            new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson });
    }
}
