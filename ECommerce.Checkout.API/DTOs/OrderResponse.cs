namespace ECommerce.Checkout.API.DTOs
{
    public sealed record OrderResponse(
        Guid Id,
        Guid CustomerId,
        string Status,
        long TotalAmountInCents,
        DateTime CreatedAt,
        ShippingAddressRequest ShippingAddress,
        IReadOnlyList<OrderItemRequest> Items);
}
