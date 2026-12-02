using ECommerce.Checkout.API.Domain.Orders.Aggregate;

namespace ECommerce.Checkout.API.DTOs
{
    public sealed record OrderResponse(
        Guid Id,
        Guid CustomerId,
        string Status,
        long TotalAmountInCents,
        DateTime CreatedAt,
        ShippingAddressRequest ShippingAddress,
        IReadOnlyList<OrderItemRequest> Items)
    {
        public static OrderResponse From(Order order) => new(
            order.Id,
            order.CustomerId,
            order.Status.ToString(),
            order.TotalAmountInCents,
            order.CreatedAt,
            new ShippingAddressRequest(
                order.ShippingAddress.ZipCode,
                order.ShippingAddress.Street,
                order.ShippingAddress.Number,
                order.ShippingAddress.District,
                order.ShippingAddress.City,
                order.ShippingAddress.State),
            order.Items
                .Select(i => new OrderItemRequest(i.ProductId, i.ProductName, i.UnitAmountInCents, i.Quantity))
                .ToList());
    }
}
