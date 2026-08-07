using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ecommerce.SharedKernel.Errors;

public static class ExceptionHandlingExtensions
{
    public const string CorrelationIdItemKey = "CorrelationId";

    public static void SetCorrelationId(this HttpContext httpContext, string? correlationId)
    {
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            httpContext.Items[CorrelationIdItemKey] = correlationId;
        }
    }

    public static string? GetCorrelationId(this HttpContext httpContext)
        => httpContext.Items.TryGetValue(CorrelationIdItemKey, out var value) ? value as string : null;

    public static IHostApplicationBuilder AddGlobalExceptionHandling(
        this IHostApplicationBuilder builder,
        Action<ExceptionMappingOptions>? configure = null)
    {
        var isDevelopment = builder.Environment.IsDevelopment();

        builder.Services.Configure<ExceptionMappingOptions>(options =>
        {
            options.IncludeExceptionMessage = isDevelopment;
            configure?.Invoke(options);
        });

        builder.Services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions["traceId"] =
                    Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

                if (context.HttpContext.GetCorrelationId() is { } correlationId)
                {
                    context.ProblemDetails.Extensions["correlationId"] = correlationId;
                }
            };
        });

        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        return builder;
    }

    public static IApplicationBuilder UseGlobalExceptionHandling(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();

        return app;
    }
}
