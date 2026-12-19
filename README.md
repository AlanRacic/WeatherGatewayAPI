# WeatherGatewayAPI

An ASP.NET Core Web API built with .NET 10 that turns a city name into current weather conditions. It combines two OpenWeather calls into a single JSON response and runs on Azure App Service.

**Try the live demo** · [Zagreb](https://weathergatewayapi-a8hqgeavazg6a5c3.italynorth-01.azurewebsites.net/api/demo/weather?city=Zagreb) · [Vienna](https://weathergatewayapi-a8hqgeavazg6a5c3.italynorth-01.azurewebsites.net/api/demo/weather?city=Vienna) · [Tokyo](https://weathergatewayapi-a8hqgeavazg6a5c3.italynorth-01.azurewebsites.net/api/demo/weather?city=Tokyo)

[Swagger UI](https://weathergatewayapi-a8hqgeavazg6a5c3.italynorth-01.azurewebsites.net/swagger) · [Health check](https://weathergatewayapi-a8hqgeavazg6a5c3.italynorth-01.azurewebsites.net/health) · [GitHub Actions](https://github.com/AlanRacic/WeatherGatewayAPI/actions)

The demo requires no token or API key. It caches successful results for 10 minutes per city. The first request after a period of inactivity may take a few seconds.

### Example response for Zagreb

```json
{
  "city": "Zagreb",
  "country": "HR",
  "temperature": 11.83,
  "description": "few clouds",
  "unit": "°C",
  "source": "Weather data provided by OpenWeather (https://openweathermap.org/)"
}
```

[Weather data provided by OpenWeather](https://openweathermap.org/)

## How a request works

1. The [controller](WeatherGatewayAPI/Controllers/WeatherController.cs) validates the city and routes public demo requests through a [per-city cache](WeatherGatewayAPI/Service/DemoCache.cs).
2. On a cache miss, a [typed HttpClient](WeatherGatewayAPI/Service/ExternalService.cs) resolves the city through the OpenWeather Geocoding API and uses the coordinates to request current conditions in metric units.
3. The gateway validates both responses and maps them to a compact DTO. Clients receive the same fields regardless of how the provider structures its payloads.

## Endpoints

| Method | Path | Access | Purpose |
| --- | --- | --- | --- |
| GET | `/api/demo/weather?city=Zagreb` | Public | Zagreb (default), Vienna or Tokyo |
| GET | `/api/Weather?city=London` | JWT Bearer | Look up a city by name |
| POST | `/api/Weather/search` | JWT Bearer | Send a JSON body such as `{"city":"London"}` |
| POST | `/api/Auth/token` | Development only | Issue a local test token |
| GET | `/health` | Public | Check application liveness without calling OpenWeather |

## Handling traffic and provider failures

- **Demo limits.** Each application instance accepts 12 demo requests per minute, shared across callers. Concurrent requests for the same city share a successful lookup. Failed responses are never cached. Authenticated searches bypass the demo cache.
- **Retries and timeouts.** Each upstream operation has a five-second timeout by default. The [resilience pipeline](WeatherGatewayAPI/Service/WeatherResilience.cs) retries a network failure or HTTP 408, 500, 502, 503 or 504 once with jitter. It skips retries when the provider reports a quota limit.
- **Circuit breaker.** Once at least six attempts have occurred in a 30-second window, a failure rate of 50% or more opens the circuit for 15 seconds.
- **Error responses.** The gateway returns Problem Details for errors. A local demo limit returns 429, an invalid provider response returns 502, provider throttling or an open circuit returns 503, and a provider timeout returns 504.

## Run the tests

With the .NET 10 SDK installed, run these commands from the repository root. The [xUnit integration tests](WeatherGatewayAPI.Tests/GatewayTests.cs) use `WebApplicationFactory` and a simulated provider, so they require no OpenWeather credentials and consume no live quota.

```shell
dotnet build -c Release
dotnet run --project WeatherGatewayAPI.Tests/WeatherGatewayAPI.Tests.csproj -c Release --no-build
```

The tests cover JWT access, production restrictions on token issuance, coordinate mapping, concurrent demo requests, rate limits, retries and circuit breaker behavior.

## Run locally with OpenWeather

1. Open `WeatherGatewayAPI.slnx` in Visual Studio. Right-click the **WeatherGatewayAPI** project and select **Manage User Secrets**.
2. Set `ExternalWeatherApi:ApiKey` to your [OpenWeather API key](https://home.openweathermap.org/api_keys). Set `Jwt:Key` to a separate signing key generated from at least 32 cryptographically random bytes and encoded as Base64. Keep both values outside the repository.
3. Select the **https** launch profile or run the following command from the repository root.

```shell
dotnet run --project WeatherGatewayAPI/WeatherGatewayAPI.csproj --launch-profile https
```

Open [local Swagger UI](https://localhost:7065/swagger/index.html). To test protected routes in Development, execute `POST /api/Auth/token`, select **Authorize** and paste only the token. Then try `GET /api/Weather` with a city of your choice.

## Deployment

The [GitHub Actions workflow](.github/workflows/master_weathergatewayapi.yml) builds the solution and runs the tests on pull requests targeting `master`. A successful push build on `master` publishes the API and deploys it to Azure App Service using OpenID Connect.

Azure App Service supplies `ExternalWeatherApi__ApiKey` and `Jwt__Key` through application settings. The [startup configuration](WeatherGatewayAPI/Program.cs) validates the provider and JWT settings before accepting requests.

## License

[MIT](LICENSE)
