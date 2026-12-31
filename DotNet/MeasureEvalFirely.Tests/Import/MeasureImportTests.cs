using System.Text.Json.Nodes;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.MeasureImport;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Import;

public class MeasureImportTests
{
    private static readonly CqlLibrary Library = new("Test", "1.0.0", "library Test");

    [Fact]
    public void Hash_IgnoresPropertyOrderAndWhiteSpace_ButNotValues()
    {
        var hash = MeasureSourceHash.Compute("""{"a":1,"b":{"c":"x","d":[1,2]}}""");

        Assert.Equal(hash, MeasureSourceHash.Compute("""{ "b": { "d": [1, 2], "c": "x" }, "a": 1 }"""));
        Assert.NotEqual(hash, MeasureSourceHash.Compute("""{"a":1,"b":{"c":"y","d":[1,2]}}"""));
        Assert.NotEqual(hash, MeasureSourceHash.Compute("""{"a":1,"b":{"c":"x","d":[2,1]}}"""));
    }

    [Fact]
    public void ReadAll_ReturnsEveryLibraryOfTheMeasure()
    {
        var libraries = CqlLibrary.ReadAll(ReferenceData.ReadMeasureBundle());

        Assert.Equal(
            ["FHIRHelpers-4.0.2", "NHSNAcuteCareHospitalMonthlyInitialPopulation-2.0.0-cibuild", "NHSNHelpers-0.0.002", "SharedResourceCreation-0.1.010"],
            libraries.Select(library => library.FileName).Order());
        Assert.All(libraries, library => Assert.Contains($"library {library.Name}", library.Cql.Replace("\"", "")));
    }

    [Fact]
    public void ReadAll_Throws_WhenALibraryNameIsAPath()
    {
        var bundle = JsonNode.Parse(ReferenceData.ReadMeasureBundle())!;
        bundle["entry"]!.AsArray().Select(entry => entry!["resource"]!)
                        .First(resource => resource["resourceType"]!.GetValue<string>() == "Library")["name"] = "../outside";

        Assert.Throws<ImportException>(() => CqlLibrary.ReadAll(bundle.ToJsonString()));
    }

    [Fact]
    public void ReadElm_Throws_OnATranslationError_ButNotOnAWarning()
    {
        const string info = """{"type":"CqlToElmInfo","translatorVersion":"5.8.0","translatorOptions":"EnableLocators","signatureLevel":"All"}""";
        static string Elm(string annotations) => $$"""{"library": {"annotation": [{{annotations}}] } }""";
        static string Problem(string severity) => $$"""{"type":"CqlToElmError","errorSeverity":"{{severity}}","startLine":7,"message":"bad"}""";

        var elm = ElmTranslator.ReadElm(Library, Elm($"{info},{Problem("warning")}"));
        var exception = Assert.Throws<ImportException>(() => ElmTranslator.ReadElm(Library, Elm($"{info},{Problem("error")}")));

        Assert.Equal(("5.8.0", "EnableLocators;signatures=All"), (elm.TranslatorVersion, elm.TranslatorOptions));
        Assert.Contains("line 7: bad", exception.Message);
    }
}
