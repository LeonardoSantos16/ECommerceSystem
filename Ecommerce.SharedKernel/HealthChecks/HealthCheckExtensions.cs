using HealthChecks.UI.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Ecommerce.SharedKernel.HealthChecks;

public static class HealthCheckExtensions
{
    public const string ReadyTag = "ready";
    public const string DependenciesTag = "dependencies";

    public static IEndpointRouteBuilder MapDefaultHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = (ctx, _) => ctx.Response.WriteAsync("OK")
        }).AllowAnonymous();

        endpoints.MapTaggedHealthChecks("/health/ready", ReadyTag);

        // O 503 aqui e para monitoracao -- nao tira instancia do balanceamento.
        endpoints.MapTaggedHealthChecks("/health/dependencies", DependenciesTag);

        return endpoints;
    }

    public static IEndpointConventionBuilder MapTaggedHealthChecks(
        this IEndpointRouteBuilder endpoints,
        string pattern,
        string tag)
    {
        return endpoints.MapHealthChecks(pattern, new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(tag),
            ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse,
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status200OK,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
            }
        }).AllowAnonymous();
    }
}
