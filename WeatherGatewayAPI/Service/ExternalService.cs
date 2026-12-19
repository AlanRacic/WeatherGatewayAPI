using Microsoft.Extensions.Options;
using WeatherGatewayAPI.Dtos;

namespace WeatherGatewayAPI.Service;

public sealed class ExternalService(HttpClient client, IOptions<ExternalWeatherApiSettings> options,
    ILogger<ExternalService> logger) : IExternalService
{
    public async Task<ExternalServiceResult> GetWeatherByCityAsync(string city, CancellationToken cancellationToken)
    {
        var query = Uri.EscapeDataString(city);
        using var places = await SendAsync($"geo/1.0/direct?q={query}&limit=1", cancellationToken);
        if (!places.IsSuccessStatusCode) return Failure((int)places.StatusCode);

        var matches = await places.Content.ReadFromJsonAsync<Location?[]>(cancellationToken);
        if (matches is null) return Failure(502);
        if (matches.Length == 0) return Failure(404);

        var location = matches[0];
        if (location?.Lat is not double lat || location.Lon is not double lon ||
            lat is < -90 or > 90 || lon is < -180 or > 180 ||
            string.IsNullOrWhiteSpace(location.Name) || string.IsNullOrWhiteSpace(location.Country))
            return Failure(502);

        var path = FormattableString.Invariant($"data/2.5/weather?lat={lat}&lon={lon}&units=metric");
        using var response = await SendAsync(path, cancellationToken);
        if (!response.IsSuccessStatusCode) return Failure((int)response.StatusCode);

        var weather = await response.Content.ReadFromJsonAsync<ExternalWeatherResponse>(cancellationToken);
        if (weather?.Main?.Temp is not double temperature || !double.IsFinite(temperature))
            return Failure(502);

        return new ExternalServiceResult
        {
            Success = true, StatusCode = 200,
            Data = new WeatherDto(location.Name, location.Country, temperature,
                weather.Weather?.FirstOrDefault()?.Description ?? "No description")
        };
    }

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken ct)
    {
        // Keep the key and the full request URL out of application logs.
        var key = Uri.EscapeDataString(options.Value.ApiKey);
        var response = await client.GetAsync($"{path}&appid={key}", ct);
        logger.LogInformation("OpenWeather returned HTTP {StatusCode}", (int)response.StatusCode);
        return response;
    }

    private static ExternalServiceResult Failure(int status) => new()
    {
        StatusCode = status switch { 404 => 404, 429 => 503, _ => 502 },
        ErrorMessage = status switch
        {
            404 => "City not found.",
            429 => "Weather provider temporarily unavailable.",
            _ => "Invalid response from the weather provider."
        }
    };
}
