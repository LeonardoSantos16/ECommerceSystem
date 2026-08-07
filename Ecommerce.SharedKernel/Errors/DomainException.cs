namespace Ecommerce.SharedKernel.Errors;

public abstract class DomainException(string title, int status, string message)
    : Exception(message)
{
    public string Title { get; } = title;

    public int Status { get; } = status;
}
