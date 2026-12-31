using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using Microsoft.Extensions.Logging.Abstractions;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;

/// <summary>
/// Compiles the measure once for all the tests that evaluate it.
/// </summary>
public sealed class CompiledMeasureFixture : IDisposable
{
    public CompiledMeasure Measure { get; } = CompiledMeasure.Compile(ReferenceData.ReadMeasure(), NullLoggerFactory.Instance);

    public void Dispose()
    {
        Measure.Dispose();
    }
}

[CollectionDefinition(Name)]
public sealed class CompiledMeasureCollection : ICollectionFixture<CompiledMeasureFixture>
{
    public const string Name = "Compiled measure";
}
