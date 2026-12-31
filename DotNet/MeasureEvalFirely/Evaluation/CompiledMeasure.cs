using System.Text.Json;
using Hl7.Cql.CodeGeneration.NET.Toolkit;
using Hl7.Cql.CodeGeneration.NET.Toolkit.Extensions;
using Hl7.Cql.Invocation.Toolkit;
using Hl7.Cql.Invocation.Toolkit.Extensions;
using Hl7.Cql.Runtime;
using Hl7.Cql.ValueSets;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.Shared.Application.SerDes;
using ElmLibrary = Hl7.Cql.Elm.Library;

namespace LantanaGroup.Link.MeasureEvalFirely.Evaluation;

/// <summary>
/// A measure compiled to .NET code. Compiling takes seconds, so this is done once and shared.
/// </summary>
public sealed class CompiledMeasure : IDisposable
{
    private readonly LibrarySetInvoker _libraries;

    private CompiledMeasure(
        Measure measure,
        LibrarySetInvoker libraries,
        IValueSetDictionary valueSets,
        DefinitionInvoker initialPopulation,
        IReadOnlyList<SupplementalData> supplementalData)
    {
        Measure = measure;
        _libraries = libraries;
        ValueSets = valueSets;
        InitialPopulation = initialPopulation;
        SupplementalData = supplementalData;
    }

    public Measure Measure { get; }

    public IValueSetDictionary ValueSets { get; }

    public DefinitionInvoker InitialPopulation { get; }

    /// <summary>In the measure's order, which decides whose copy is kept when two definitions return one resource.</summary>
    public IReadOnlyList<SupplementalData> SupplementalData { get; }

    /// <summary>
    /// Compiles a stored measure. Fails on anything the measure needs that is missing or not supported, so that a
    /// problem shows up at startup and not as a wrong result.
    /// </summary>
    public static CompiledMeasure Compile(MeasureDefinition definition, ILoggerFactory loggerFactory)
    {
        var bundle = JsonSerializer.Deserialize<Bundle>(definition.BundleJson, LinkFhirSerializerOptions.ForFhirLenientSerialization)!;
        var resources = bundle.Entry.Select(entry => entry.Resource).ToList();
        var measure = resources.OfType<Measure>().Single();
        var valueSets = resources.OfType<ValueSet>().ToList();

        var libraries = new ElmToolkit(loggerFactory)
                        .AddElmLibraries(definition.Libraries.Select(library => ElmLibrary.ParseFromJson(library.ElmJson)))
                        .CreateLibrarySetInvoker(definition.Id);
        try
        {
            var main = libraries.LibraryInvokers[FindMainLibrary(measure, resources.OfType<Library>())];
            EnsureValueSetsPresent(libraries, valueSets);

            var population = measure.Group.Single().Population.Single();
            if (!ReportabilityRule.IsInitialPopulation(population.Code))
            {
                throw new NotSupportedException($"Measure {definition.Id} has a population other than the initial population.");
            }

            return new CompiledMeasure(
                measure,
                libraries,
                ValueSetProvider.Load(valueSets),
                Find(main, population.Criteria),
                measure.SupplementalData
                       .Select(data => new SupplementalData(data.ElementId!, data.Description, Find(main, data.Criteria)))
                       .ToList());
        }
        catch
        {
            libraries.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _libraries.Dispose();
    }

    private static CqlVersionedLibraryIdentifier FindMainLibrary(Measure measure, IEnumerable<Library> libraries)
    {
        var canonical = measure.Library.Single()!.Split('|')[0];
        var library = libraries.Single(library => library.Url == canonical);
        return CqlVersionedLibraryIdentifier.ParseFromIdentifierAndVersion(library.Name!, library.Version);
    }

    // Firely treats a value set it does not know as empty.
    private static void EnsureValueSetsPresent(LibrarySetInvoker libraries, IEnumerable<ValueSet> valueSets)
    {
        var present = valueSets.Select(valueSet => valueSet.Url).ToHashSet();
        var missing = libraries.LibraryInvokers.Values
                               .SelectMany(library => library.SelectValueSets())
                               .Select(found => found.valueSet.id!)
                               .Where(id => !present.Contains(id))
                               .Distinct()
                               .ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"The measure bundle lacks value sets: {string.Join(", ", missing)}");
        }
    }

    private static DefinitionInvoker Find(LibraryInvoker library, Expression criteria)
    {
        return library.Definitions.Values.Single(
            definition => definition.DefinitionName == criteria.Expression_ && definition.Parameters.Length == 0);
    }
}

/// <summary>
/// A supplemental data element of the measure and the CQL definition that returns it.
/// </summary>
public sealed record SupplementalData(string Id, string? Description, DefinitionInvoker Definition);
