namespace WeatherGatewayAPI.Dtos;

public sealed record WeatherDto(string City, string Country, double Temperature, string Description)
{
    public string Unit => "°C";
    public string Source => "Weather data provided by OpenWeather (https://openweathermap.org/)";
}
