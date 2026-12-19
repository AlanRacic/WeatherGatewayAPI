using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WeatherGatewayAPI.Dtos;
using Xunit;

namespace WeatherGatewayAPI.Tests;

public sealed class GatewayTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Demo = "/api/demo/weather";
    private const string Weather = "/api/Weather?city=Zagreb";

    private sealed class Provider : HttpMessageHandler
    {
        public ConcurrentQueue<Uri> Calls { get; } = new();
        public Func<int, HttpResponseMessage?> Reply { get; set; } = _ => null;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            Calls.Enqueue(uri);
            var result = Reply(Calls.Count);
            if (result != null) return Task.FromResult(result);
            return Task.FromResult(uri.AbsolutePath switch
            {
                "/geo/1.0/direct" => Json("""[{"name":"Zagreb","country":"HR","lat":45.81,"lon":15.98}]"""),
                "/data/2.5/weather" => Json("""{"main":{"temp":8.5},"weather":[{"description":"clear sky"}]}"""),
                _ => throw new InvalidOperationException("Unexpected provider path")
            });
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class Gateway(string environment = "Production") : WebApplicationFactory<Program>
    {
        public Provider Stub { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Jwt:Key", Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            builder.UseSetting("ExternalWeatherApi:ApiKey", "offline-test-only");
            builder.UseSetting("ExternalWeatherApi:BaseUrl", "https://api.openweathermap.org/");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureServices(services =>
                services.AddHttpClient("OpenWeather").ConfigurePrimaryHttpMessageHandler(() => Stub));
        }

        public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task DemoMapsCoordinatesAndCachesConcurrentRequests()
    {
        await using var app = new Gateway();
        using var client = app.Client();
        var rows = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => client.GetFromJsonAsync<WeatherDto>(Demo, Ct)));
        Assert.All(rows, row => Assert.Equal(new WeatherDto("Zagreb", "HR", 8.5, "clear sky"), row));
        Assert.Equal(2, app.Stub.Calls.Count);
        Assert.Contains("Zagreb%2CHR", app.Stub.Calls.First().Query);
        Assert.Contains("lat=45.81&lon=15.98&units=metric", app.Stub.Calls.Last().Query);
    }

    [Theory]
    [InlineData("/health", 200)]
    [InlineData(Weather, 401)]
    [InlineData(Demo + "?city=Paris", 400)]
    public async Task LocalChecksSkipProvider(string url, int status)
    {
        await using var app = new Gateway();
        using var client = app.Client();
        using var response = await client.GetAsync(url, Ct);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Empty(app.Stub.Calls);
    }

    [Fact]
    public async Task ProductionHidesTokenAndDocumentsBearer()
    {
        await using var app = new Gateway();
        using var client = app.Client();
        using var result = await client.PostAsync("/api/Auth/token", null, Ct);
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        using var spec = JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json", Ct));
        var paths = spec.RootElement.GetProperty("paths");
        Assert.False(paths.TryGetProperty("/api/Auth/token", out _));
        Assert.Contains("Bearer", paths.GetProperty("/api/Weather").GetProperty("get").GetProperty("security").ToString());
        Assert.False(paths.GetProperty(Demo).GetProperty("get").TryGetProperty("security", out _));
    }

    [Fact]
    public async Task DevelopmentTokenAuthorizesBothRoutes()
    {
        await using var app = new Gateway("Development");
        using var client = app.Client();
        using var result = await client.PostAsync("/api/Auth/token", null, Ct);
        var token = await result.Content.ReadFromJsonAsync<JsonElement>(Ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("token").GetString());
        using var get = await client.GetAsync(Weather, Ct);
        using var post = await client.PostAsJsonAsync("/api/Weather/search", new { city = "Zagreb" }, Ct);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        using var empty = await client.PostAsJsonAsync("/api/Weather/search", new { city = "  " }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Theory]
    [InlineData("[]", 404)]
    [InlineData("invalid", 502)]
    [InlineData("[{}]", 502)]
    public async Task HandlesInvalidLocations(string body, int expected)
    {
        await using var app = new Gateway();
        app.Stub.Reply = _ => Json(body);
        using var client = app.Client();
        using var response = await client.GetAsync(Demo, Ct);
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Single(app.Stub.Calls);
    }

    [Theory]
    [InlineData(401, 502)]
    [InlineData(404, 404)]
    [InlineData(429, 503)]
    public async Task DoesNotRetryProviderClientErrorsOrCacheFailures(int upstream, int expected)
    {
        await using var app = new Gateway();
        app.Stub.Reply = n => n == 1 ? new HttpResponseMessage((HttpStatusCode)upstream) : null;
        using var client = app.Client();
        using var response = await client.GetAsync(Demo, Ct);
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Single(app.Stub.Calls);
        using var success = await client.GetAsync(Demo, Ct);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
    }

    [Fact]
    public async Task RetriesTransientFailureOnce()
    {
        await using var app = new Gateway();
        app.Stub.Reply = n => n == 1 ? new HttpResponseMessage(HttpStatusCode.BadGateway) : null;
        using var client = app.Client();
        using var response = await client.GetAsync(Demo, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, app.Stub.Calls.Count);
    }

    [Fact]
    public async Task CircuitStopsCallsAfterRepeatedFailures()
    {
        await using var app = new Gateway();
        app.Stub.Reply = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        using var client = app.Client();
        for (int i = 0; i < 3; i++)
        {
            using var failed = await client.GetAsync(Demo, Ct);
            Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        }
        using var open = await client.GetAsync(Demo, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, open.StatusCode);
        Assert.Equal(6, app.Stub.Calls.Count);
    }

    [Fact]
    public async Task DemoLimitsRequestsPerMinute()
    {
        await using var app = new Gateway();
        using var client = app.Client();
        for (var i = 0; i < 12; i++)
        {
            using var result = await client.GetAsync(Demo, Ct);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        }
        using var limited = await client.GetAsync(Demo, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(2, app.Stub.Calls.Count);
    }
}
