namespace WeatherGatewayAPI.Dtos;

internal sealed record Location(string? Name, string? Country, double? Lat, double? Lon);
internal sealed record ExternalWeatherResponse(MainInfo? Main, List<WeatherInfo?>? Weather);
internal sealed record MainInfo(double? Temp);
internal sealed record WeatherInfo(string? Description);
