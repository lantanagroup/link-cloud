using System.IO.Compression;
using System.Text.Json;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.MeasureEvalFirely.MeasureImport;
using LantanaGroup.Link.Shared.Application.SerDes;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests;

/// <summary>
/// Reads Resources/reference-data.zip: the ELM of the ACH Monthly measure, evaluation input for synthetic patients,
/// and the MeasureReports that MeasureEval (Java) returned for that input.
/// </summary>
public static class ReferenceData
{
    public const string MeasureId = "NHSNAcuteCareHospitalMonthlyInitialPopulation";
    public static readonly DateTime PeriodStart = new(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime PeriodEnd = new(2023, 12, 31, 23, 59, 59, DateTimeKind.Utc);

    /// <summary>
    /// The saved evaluations, by file name. "Overlap" is a patient with a laboratory result that also has the vital
    /// signs and procedure categories, so three definitions return it. "Sparse" has only required properties and no meta,
    /// and in "SparseCodes" half of the resources also lack codes and categories.
    /// </summary>
    public static IEnumerable<string> Cases()
    {
        using var archive = Open();
        return archive.Entries.Where(entry => entry.FullName.StartsWith("input/")).Select(entry => entry.Name).ToList();
    }

    public static List<Resource> ReadInput(string name)
    {
        var bundle = JsonSerializer.Deserialize<Bundle>(Read($"input/{name}"), LinkFhirSerializerOptions.ForFhirLenientSerialization)!;
        return bundle.Entry.Select(entry => entry.Resource!).ToList();
    }

    public static string ReadJavaReport(string name)
    {
        return Read($"java/{name}");
    }

    /// <summary>
    /// The .mr file that MeasureEval stored for a patient.
    /// </summary>
    public static string ReadJavaPayload(string patientId)
    {
        return Read($"mr/{patientId}.mr");
    }

    public static MeasureDefinition ReadMeasure()
    {
        var bundle = ReadMeasureBundle();
        return new MeasureDefinition
        {
            Id = MeasureId,
            BundleJson = bundle,
            SourceHash = MeasureSourceHash.Compute(bundle),
            Libraries = CqlLibrary.ReadAll(bundle).Select(library =>
            {
                var elm = ElmTranslator.ReadElm(library, Read($"elm/{library.FileName}.json"));
                return new MeasureLibrary
                {
                    MeasureDefinitionId = MeasureId,
                    Name = library.Name,
                    Version = library.Version,
                    Cql = library.Cql,
                    ElmJson = elm.Json,
                    TranslatorVersion = elm.TranslatorVersion,
                    TranslatorOptions = elm.TranslatorOptions
                };
            }).ToList()
        };
    }

    public static string ReadMeasureBundle()
    {
        return ReadFile("measure.json");
    }

    /// <summary>
    /// A file of ServiceTests/Resources/Contracts, which the services on both sides of a contract test against.
    /// </summary>
    public static string ReadContract(string name)
    {
        return ReadFile(name);
    }

    private static string ReadFile(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Resources", name));
    }

    private static string Read(string path)
    {
        using var archive = Open();
        using var reader = new StreamReader(archive.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }

    private static ZipArchive Open()
    {
        return ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "Resources", "reference-data.zip"));
    }
}
