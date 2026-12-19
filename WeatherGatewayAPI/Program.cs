using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using WeatherGatewayAPI.Middleware;
using WeatherGatewayAPI.Service;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
services.AddControllers();
services.AddProblemDetails();
services.AddHealthChecks();
services.AddMemoryCache();
services.AddSingleton<DemoCache>();
services.AddEndpointsApiExplorer();
services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "WeatherGatewayAPI", Version = "v1",
        Description = "Try GET /api/demo/weather without a token. Temperatures are in °C. " +
            "Other weather operations require a Bearer token.\n\n" +
            "[Weather data provided by OpenWeather](https://openweathermap.org/)\n\n" +
            "![OpenWeather](https://openweathermap.org/themes/openweathermap/assets/img/logo_white_cropped.png)"
    });
    options.DocInclusionPredicate((_, api) => builder.Environment.IsDevelopment() ||
        api.ActionDescriptor.RouteValues["controller"] != "Auth");
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
        Description = "Paste only the JWT. Development users can obtain one from POST /api/Auth/token."
    });
    options.OperationFilter<BearerOperationFilter>();
});

services.AddOptions<ExternalWeatherApiSettings>()
    .BindConfiguration("ExternalWeatherApi")
    .Validate(s => s.BaseUrl == "https://api.openweathermap.org/", "Use the OpenWeather HTTPS base URL.")
    .Validate(s => !string.IsNullOrWhiteSpace(s.ApiKey), "Configure ExternalWeatherApi:ApiKey.")
    .Validate(s => s.TimeoutSeconds is >= 1 and <= 30, "TimeoutSeconds must be between 1 and 30.")
    .ValidateOnStart();
services.AddHttpClient<IExternalService, ExternalService>("OpenWeather", (sp, client) =>
{
    var settings = sp.GetRequiredService<IOptions<ExternalWeatherApiSettings>>().Value;
    client.BaseAddress = new Uri(settings.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
.RemoveAllLoggers()
.AddResilienceHandler("weather", WeatherResilience.Configure);

services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("demo", limiter =>
    {
        // Shared by public demo requests on this instance, independent of proxy headers.
        limiter.PermitLimit = 12;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
    });
    options.OnRejected = async (rejection, _) =>
        await Results.Problem(statusCode: 429, title: "Demo request limit reached. Try again shortly.")
            .ExecuteAsync(rejection.HttpContext);
});

services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IConfiguration>((options, config) =>
    {
        var jwt = config.GetSection("Jwt");
        var key = jwt["Key"];
        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32 ||
            string.IsNullOrWhiteSpace(jwt["Issuer"]) || string.IsNullOrWhiteSpace(jwt["Audience"]))
            throw new InvalidOperationException("Configure JWT issuer, audience and a signing key of at least 32 bytes.");

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
            ValidateIssuerSigningKey = true, ValidIssuer = jwt["Issuer"], ValidAudience = jwt["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
        };
    }).ValidateOnStart();
services.AddAuthorization();

var app = builder.Build();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseHttpsRedirection();
app.UseStatusCodePages();
app.UseSwagger();
app.UseSwaggerUI();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health");
app.MapControllers();
app.Run();

public partial class Program { }
