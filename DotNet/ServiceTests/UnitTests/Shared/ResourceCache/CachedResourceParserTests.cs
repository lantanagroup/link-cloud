using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services.ResourceCache;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;
using StackExchange.Redis.Extensions.Core.Abstractions;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.ResourceCache;

[Trait("Category", "UnitTests")]
public class CachedResourceParserTests
{
    private readonly RedisResourceCache _cache;

    public CachedResourceParserTests()
    {
        var database = new Mock<IDatabase>();
        database.Setup(d => d.HashGetAllAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .Returns(async () =>
                {
                    await Task.Yield();
                    return [new HashEntry("Patient/p1", """{"resourceType":"Patient","id":"p1"}""")];
                });
        var redis = new Mock<IRedisDatabase>();
        redis.SetupGet(item => item.Database).Returns(database.Object);
        _cache = new RedisResourceCache(
            redis.Object, Options.Create(new ResourceCacheSettings()), NullLogger<RedisResourceCache>.Instance);
    }

    [Fact]
    public async Task Measure_AddsUpTheParsingOfACacheRead()
    {
        using var time = CachedResourceParser.Measure();
        Assert.Equal(TimeSpan.Zero, time.Elapsed);

        var resource = Assert.Single(await _cache.GetAsync("correlation"));

        Assert.Equal("p1", resource.Id);
        Assert.True(time.Elapsed > TimeSpan.Zero);
    }

    [Fact]
    public async Task Measure_Disposed_StopsAdding()
    {
        var time = CachedResourceParser.Measure();
        time.Dispose();

        Assert.Single(await _cache.GetAsync("correlation"));

        Assert.Equal(TimeSpan.Zero, time.Elapsed);
    }
}
