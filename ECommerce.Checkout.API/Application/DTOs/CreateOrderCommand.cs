namespace ECommerce.Checkout.API.Application.DTOs
{
    public sealed record CreateOrderCommand(
        Guid CustomerId,
        string IdempotencyKey,
        ShippingAddressInput ShippingAddress,
        IReadOnlyList<OrderItemInput> Items);

    public sealed record ShippingAddressInput(
        string ZipCode,
        string Street,
        string Number,
        string District,
        string City,
        string State);

    public sealed record OrderItemInput(
        Guid ProductId,
        string ProductName,
        long UnitAmountInCents,
        int Quantity);
}
