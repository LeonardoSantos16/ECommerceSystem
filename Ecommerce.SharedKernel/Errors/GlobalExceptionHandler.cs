using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ecommerce.SharedKernel.Errors;

public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IOptions<ExceptionMappingOptions> options,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    private readonly ExceptionMappingOptions _options = options.Value;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var method = httpContext.Request.Method;
        var path = httpContext.Request.Path;

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation("Requisicao {Method} {Path} abortada pelo cliente", method, path);
            return true;
        }

        var mapping = _options.Resolve(exception);

        var correlationId = httpContext.GetCorrelationId();
        using var scope = correlationId is null
            ? null
            : logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });

        logger.Log(
            mapping.Status >= StatusCodes.Status500InternalServerError ? LogLevel.Error : LogLevel.Warning,
            exception,
            "Excecao nao tratada em {Method} {Path} -- respondendo {StatusCode} {Title}",
            method, path, mapping.Status, mapping.Title);

        httpContext.Response.StatusCode = mapping.Status;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = mapping.Status,
                Title = mapping.Title,
                Detail = mapping.Detail ?? (_options.IncludeExceptionMessage ? exception.Message : null),
                Instance = path
            }
        });
    }
}
