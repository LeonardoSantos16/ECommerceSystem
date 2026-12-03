namespace ECommerce.Checkout.API.Application.DTOs
{
    public sealed record OrderResult(
        Guid Id,
        Guid CustomerId,
        string Status,
        long TotalAmountInCents,
        DateTime CreatedAt,
        ShippingAddressResult ShippingAddress,
        IReadOnlyList<OrderItemResult> Items);

    public sealed record ShippingAddressResult(
        string ZipCode,
        string Street,
        string Number,
        string District,
        string City,
        string State);

    public sealed record OrderItemResult(
        Guid ProductId,
        string ProductName,
        long UnitAmountInCents,
        int Quantity,
        long TotalAmountInCents);
}
