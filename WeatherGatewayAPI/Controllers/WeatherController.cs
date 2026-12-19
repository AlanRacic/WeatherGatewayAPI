using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WeatherGatewayAPI.Dtos;
using WeatherGatewayAPI.Service;

namespace WeatherGatewayAPI.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public sealed class WeatherController(IExternalService service, DemoCache demo) : ControllerBase
{
    [HttpGet]
    public Task<ActionResult<WeatherDto>> GetByCity([FromQuery] string city, CancellationToken ct)
        => SearchAsync(city, ct);

    [HttpPost("search")]
    public Task<ActionResult<WeatherDto>> SearchByCity([FromBody] WeatherSearchRequest request, CancellationToken ct)
        => SearchAsync(request.City, ct);

    [AllowAnonymous]
    [EnableRateLimiting("demo")]
    [HttpGet("/api/demo/weather")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<WeatherDto>> Demo(CancellationToken ct, [FromQuery] string city = "Zagreb")
        => ToResponse(await demo.GetAsync(city, service, ct));

    private async Task<ActionResult<WeatherDto>> SearchAsync(string? city, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(city) || city.Trim().Length > 100)
            return Problem(statusCode: 400, title: "Enter a city name of up to 100 characters.");
        return ToResponse(await service.GetWeatherByCityAsync(city.Trim(), ct));
    }

    private ActionResult<WeatherDto> ToResponse(ExternalServiceResult result)
    {
        if (!result.Success) return Problem(statusCode: result.StatusCode, title: result.ErrorMessage);
        return Ok(result.Data);
    }
}
