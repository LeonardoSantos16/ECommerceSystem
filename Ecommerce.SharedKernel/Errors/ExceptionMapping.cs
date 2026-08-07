namespace Ecommerce.SharedKernel.Errors;

public readonly record struct ExceptionMapping(int Status, string Title, string? Detail = null);
