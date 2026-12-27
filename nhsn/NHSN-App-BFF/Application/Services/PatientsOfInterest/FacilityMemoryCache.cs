using Microsoft.Extensions.Caching.Memory;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;

public sealed class FacilityMemoryCache<T> where T : class
{
    private readonly IMemoryCache _cache;
    private readonly string _keyPrefix;
    private readonly TimeSpan _lifetime;

    public FacilityMemoryCache(IMemoryCache cache, string keyPrefix, int lifetimeMinutes)
    {
        _cache = cache;
        _keyPrefix = keyPrefix;
        _lifetime = TimeSpan.FromMinutes(lifetimeMinutes);
    }

    public T? Get(string facilityId) => _cache.TryGetValue(Key(facilityId), out T? value) ? value : null;

    public void Set(string facilityId, T value) => _cache.Set(Key(facilityId), value, _lifetime);

    public void Evict(string facilityId) => _cache.Remove(Key(facilityId));

    private string Key(string facilityId) => $"{_keyPrefix}:{facilityId}";
}
