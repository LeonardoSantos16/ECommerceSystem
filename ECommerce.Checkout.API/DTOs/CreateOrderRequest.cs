namespace ECommerce.Checkout.API.DTOs
{
    public sealed record CreateOrderRequest(
        Guid CustomerId,
        ShippingAddressRequest ShippingAddress,
        IReadOnlyList<OrderItemRequest> Items);

    public sealed record ShippingAddressRequest(
        string ZipCode,
        string Street,
        string Number,
        string District,
        string City,
        string State);

    public sealed record OrderItemRequest(
        Guid ProductId,
        string ProductName,
        long UnitAmountInCents,
        int Quantity);
}
