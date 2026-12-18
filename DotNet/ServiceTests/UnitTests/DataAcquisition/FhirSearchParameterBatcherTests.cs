using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi;

namespace UnitTests.DataAcquisition;

[Trait("Category", "UnitTests")]
public class FhirSearchParameterBatcherTests
{
    [Fact]
    public void Split_NoOversizedParameter_ReturnsOriginalList()
    {
        var parameters = new List<string>
        {
            "patient=Patient-1",
            "encounter=enc-1,enc-2"
        };

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 20);

        Assert.Single(batches);
        Assert.Equal(parameters, batches[0]);
    }

    [Fact]
    public void Split_OversizedEncounterList_ChunksAndKeepsPatient()
    {
        var encounterIds = Enumerable.Range(1, 45).Select(i => $"enc-{i}").ToList();
        var parameters = new List<string>
        {
            "patient=Patient-1",
            $"encounter={string.Join(',', encounterIds)}"
        };

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 20);

        Assert.Equal(3, batches.Count);
        Assert.All(batches, batch => Assert.Contains("patient=Patient-1", batch));
        Assert.Equal(20, batches[0].Single(p => p.StartsWith("encounter=")).Split('=')[1].Split(',').Length);
        Assert.Equal(20, batches[1].Single(p => p.StartsWith("encounter=")).Split('=')[1].Split(',').Length);
        Assert.Equal(5, batches[2].Single(p => p.StartsWith("encounter=")).Split('=')[1].Split(',').Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Split_NonPositiveMaxIds_UsesDefaultCap(int maxIds)
    {
        var encounterIds = Enumerable.Range(1, 150).Select(i => $"enc-{i}");
        var parameters = new List<string>
        {
            "patient=Patient-1",
            $"encounter={string.Join(',', encounterIds)}"
        };

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds);

        Assert.Equal(2, batches.Count);
        Assert.All(batches, batch =>
            Assert.True(batch.Single(p => p.StartsWith("encounter=")).Split('=')[1].Split(',').Length
                        <= FhirSearchLimits.MaxIdsPerParameter));
    }

    [Fact]
    public void Split_TwoOversizedParameters_CartesianChunks()
    {
        var encounterIds = string.Join(',', Enumerable.Range(1, 3).Select(i => $"enc-{i}"));
        var resourceIds = string.Join(',', Enumerable.Range(1, 3).Select(i => $"id-{i}"));
        var parameters = new List<string>
        {
            "patient=Patient-1",
            $"encounter={encounterIds}",
            $"_id={resourceIds}"
        };

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 2);

        Assert.Equal(4, batches.Count);
        Assert.All(batches, batch =>
        {
            Assert.Contains("patient=Patient-1", batch);
            Assert.True(batch.Single(p => p.StartsWith("encounter=")).Split('=')[1].Split(',').Length <= 2);
            Assert.True(batch.Single(p => p.StartsWith("_id=")).Split('=')[1].Split(',').Length <= 2);
        });
    }

    [Fact]
    public void Split_EmptyParameters_ReturnsOneEmptyBatch()
    {
        var batches = FhirSearchLimits.SplitOversizedIdParameters([]);

        Assert.Single(batches);
        Assert.Empty(batches[0]);
    }

    // Epic ids are 45 characters. With "%2C" between them, 42 fit in a 2,048-character value and 43 do not.
    private static List<string> EpicLikeIds(int count) => Enumerable
        .Range(1, count)
        .Select(i => $"e{i:D4}".PadRight(45, 'A'))
        .ToList();

    [Fact]
    public void ChunkByEncodedLength_LongIds_CutsAtTheLengthLimit()
    {
        var ids = EpicLikeIds(100);

        var batches = FhirSearchLimits.ChunkByEncodedLength(ids, maxValues: 100, maxEncodedLength: 2048);

        Assert.Equal(new[] { 42, 42, 16 }, batches.Select(batch => batch.Length));
        Assert.All(batches, batch => Assert.True(EncodedValueLength(batch) <= 2048));
        Assert.Equal(ids, batches.SelectMany(batch => batch));
    }

    [Fact]
    public void ChunkByEncodedLength_ShortIds_CutsAtTheCountLimit()
    {
        var ids = Enumerable
            .Range(1, 250)
            .Select(i => $"id-{i}")
            .ToList();

        var batches = FhirSearchLimits.ChunkByEncodedLength(ids, maxValues: 100, maxEncodedLength: 2048);

        Assert.Equal(new[] { 100, 100, 50 }, batches.Select(batch => batch.Length));
        Assert.Equal(ids, batches.SelectMany(batch => batch));
    }

    [Fact]
    public void ChunkByEncodedLength_IdLongerThanTheLimit_GoesInABatchOfItsOwn()
    {
        var longId = new string('x', 60);
        List<string> ids = ["a", longId, "b"];

        var batches = FhirSearchLimits.ChunkByEncodedLength(ids, maxValues: 10, maxEncodedLength: 50);

        Assert.Equal(3, batches.Count);
        Assert.Equal(new[] { longId }, batches[1]);
        Assert.Equal(ids, batches.SelectMany(batch => batch));
    }

    [Fact]
    public void ChunkByEncodedLength_CountsEncodedCharacters()
    {
        // "a/b" encodes to "a%2Fb" (5 characters); two of them with "%2C" between are 13 characters.
        List<string> ids = ["a/b", "c/d", "e/f"];

        var batches = FhirSearchLimits.ChunkByEncodedLength(ids, maxValues: 10, maxEncodedLength: 13);

        Assert.Equal(new[] { 2, 1 }, batches.Select(batch => batch.Length));
    }

    [Fact]
    public void ChunkByEncodedLength_NoIds_ReturnsNoBatches()
    {
        var batches = FhirSearchLimits.ChunkByEncodedLength([], maxValues: 10, maxEncodedLength: 100);

        Assert.Empty(batches);
    }

    [Fact]
    public void EncodedQueryLength_EncodesValuesAndCountsSeparators()
    {
        List<string> parameters = ["_id=a,b", "_count=10"];

        // "_id=a%2Cb" (9) + "&" (1) + "_count=10" (9)
        Assert.Equal(19, FhirSearchLimits.EncodedQueryLength(parameters));
    }

    [Fact]
    public void Split_QueryStringOverTheLengthLimit_SplitsTheLongestParameter()
    {
        var encounters = EpicLikeIds(60)
            .Select(id => $"Encounter/{id}")
            .ToList();
        List<string> parameters = ["patient=Patient/p-1", $"encounter={string.Join(',', encounters)}"];

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 100, maxQueryStringLength: 2048);

        Assert.True(batches.Count > 1);
        Assert.All(batches, batch =>
        {
            Assert.Contains("patient=Patient/p-1", batch);
            Assert.True(FhirSearchLimits.EncodedQueryLength(batch) <= 2048);
        });
        var sentEncounters = batches
            .SelectMany(batch => batch.Single(p => p.StartsWith("encounter=")).Split('=')[1].Split(','))
            .ToList();
        Assert.Equal(encounters, sentEncounters);
    }

    [Fact]
    public void Split_TwoLongParameters_EveryBatchFitsAndEveryPairIsSent()
    {
        var encounters = EpicLikeIds(30);
        var ids = EpicLikeIds(30)
            .Select(id => $"x{id}")
            .ToList();
        List<string> parameters = [$"encounter={string.Join(',', encounters)}", $"_id={string.Join(',', ids)}"];

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 100, maxQueryStringLength: 1000);

        Assert.All(batches, batch => Assert.True(FhirSearchLimits.EncodedQueryLength(batch) <= 1000));
        var pairs = batches
            .SelectMany(batch =>
                from encounter in batch[0].Split('=')[1].Split(',')
                from id in batch[1].Split('=')[1].Split(',')
                select (encounter, id))
            .ToList();
        Assert.Equal(30 * 30, pairs.Count);
        Assert.Equal(pairs.Count, pairs.Distinct().Count());
    }

    [Fact]
    public void Split_NoLengthLimit_KeepsCountOnlyBehavior()
    {
        List<string> parameters = [$"_id={string.Join(',', EpicLikeIds(100))}"];

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 100);

        Assert.Single(batches);
    }

    [Fact]
    public void Split_SingleValueOverTheLimit_IsSentAsItIs()
    {
        List<string> parameters = [$"_id={new string('x', 3000)}"];

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 100, maxQueryStringLength: 2048);

        Assert.Equal(parameters, Assert.Single(batches));
    }

    [Theory]
    [InlineData(@"code=alpha\,beta")]
    [InlineData("_sort=date,-status")]
    [InlineData("_elements=id,status")]
    [InlineData("code:not=alpha,beta")]
    public void Split_ParameterThatSplittingWouldChange_IsSentAsItIs(string parameter)
    {
        List<string> parameters = ["patient=Patient/p-1", parameter];

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 1, maxQueryStringLength: 10);

        Assert.Equal(parameters, Assert.Single(batches));
    }

    [Fact]
    public void Split_IdListNextToALongerSortParameter_SplitsOnlyTheIdList()
    {
        var sort = $"_sort={string.Join(',', EpicLikeIds(10))}";
        List<string> parameters = ["encounter=a,b,c", sort];

        var batches = FhirSearchLimits.SplitOversizedIdParameters(parameters, maxIds: 100, maxQueryStringLength: 20);

        Assert.Equal(["encounter=a", "encounter=b", "encounter=c"], batches.Select(batch => batch[0]));
        Assert.All(batches, batch => Assert.Equal(sort, batch[1]));
    }

    private static int EncodedValueLength(IEnumerable<string> values) =>
        Uri.EscapeDataString(string.Join(',', values)).Length;
}
