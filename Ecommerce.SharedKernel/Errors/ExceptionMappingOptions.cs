using ECommerce.BuildingBlocks.Domain;
using Microsoft.AspNetCore.Http;

namespace Ecommerce.SharedKernel.Errors;

public sealed class ExceptionMappingOptions
{
    private readonly List<Func<Exception, ExceptionMapping?>> _rules = [];

    public bool IncludeExceptionMessage { get; set; }

  
    public ExceptionMappingOptions Map<TException>(int status, string title)
        where TException : Exception
        => Map(exception => exception is TException ? new ExceptionMapping(status, title) : null);

    public ExceptionMappingOptions Map(Func<Exception, ExceptionMapping?> rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _rules.Add(rule);
        return this;
    }

    internal ExceptionMapping Resolve(Exception exception)
    {
        if (exception is DomainException domain)
        {
            return new ExceptionMapping(domain.Status, domain.Title, domain.Message);
        }

        if (exception is DomainValidationException validation)
        {
            return new ExceptionMapping(StatusCodes.Status422UnprocessableEntity, "Validation Error", validation.Message);
        }

        foreach (var rule in _rules)
        {
            if (rule(exception) is { } mapping)
            {
                return mapping;
            }
        }

        return exception switch
        {
            BadHttpRequestException badRequest
                => new ExceptionMapping(badRequest.StatusCode, "Bad Request", badRequest.Message),

            TimeoutException
                => new ExceptionMapping(StatusCodes.Status503ServiceUnavailable, "Service Unavailable"),

            _ => new ExceptionMapping(StatusCodes.Status500InternalServerError, "Internal Server Error")
        };
    }
}
