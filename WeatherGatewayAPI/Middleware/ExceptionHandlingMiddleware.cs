using System.Text.Json;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace WeatherGatewayAPI.Middleware;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try { await next(context); }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The caller disconnected. There is no client left to receive a timeout response.
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            var (status, title) = ex switch
            {
                OperationCanceledException or TimeoutRejectedException => (504, "Weather provider timed out."),
                HttpRequestException or BrokenCircuitException => (503, "Weather provider unavailable."),
                JsonException or NotSupportedException => (502, "Invalid weather provider response."),
                _ => (500, "An unexpected error occurred.")
            };
            logger.LogError("Request {TraceId} failed with {ExceptionType} (HTTP {StatusCode})",
                context.TraceIdentifier, ex.GetType().Name, status);
            context.Response.Clear();
            await Results.Problem(statusCode: status, title: title).ExecuteAsync(context);
        }
    }
}
