using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace WeatherGatewayAPI.Service;

public static class WeatherResilience
{
    public static void Configure(ResiliencePipelineBuilder<HttpResponseMessage> pipeline)
    {
        // The provider client only performs GETs. Never retry quota or other 4xx responses.
        static bool Transient(Outcome<HttpResponseMessage> outcome) =>
            outcome.Exception is HttpRequestException ||
            outcome.Result is { } response && (int)response.StatusCode is 408 or 500 or 502 or 503 or 504;

        pipeline.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 1, Delay = TimeSpan.FromMilliseconds(250), UseJitter = true,
            ShouldHandle = args => ValueTask.FromResult(Transient(args.Outcome))
        }).AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
        {
            SamplingDuration = TimeSpan.FromSeconds(30), MinimumThroughput = 6,
            FailureRatio = 0.5, BreakDuration = TimeSpan.FromSeconds(15),
            ShouldHandle = args => ValueTask.FromResult(Transient(args.Outcome))
        });
    }
}
