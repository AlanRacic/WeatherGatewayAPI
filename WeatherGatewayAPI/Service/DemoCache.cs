using Microsoft.Extensions.Caching.Memory;

namespace WeatherGatewayAPI.Service;

public sealed class DemoCache(IMemoryCache cache)
{
    private readonly Dictionary<string, SemaphoreSlim> gates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Zagreb,HR"] = new(1), ["Vienna,AT"] = new(1), ["Tokyo,JP"] = new(1)
    };

    public async Task<ExternalServiceResult> GetAsync(string city, IExternalService service, CancellationToken ct)
    {
        var key = gates.Keys.FirstOrDefault(k => k.Split(',')[0].Equals(city.Trim(), StringComparison.OrdinalIgnoreCase));
        if (key is null)
            return new() { StatusCode = 400, ErrorMessage = "Choose Zagreb, Vienna or Tokyo." };

        // Serialize cache misses per demo city so concurrent requests share one successful fetch.
        var gate = gates[key];
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(key, out ExternalServiceResult? cached) && cached is not null) return cached;
            var result = await service.GetWeatherByCityAsync(key, ct);
            if (result.Success) cache.Set(key, result, TimeSpan.FromMinutes(10));
            return result;
        }
        finally { gate.Release(); }
    }
}
