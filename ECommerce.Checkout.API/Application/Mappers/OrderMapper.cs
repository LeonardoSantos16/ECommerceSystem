using ECommerce.Checkout.API.Application.DTOs;
using ECommerce.Checkout.API.Domain.Orders.Aggregate;
using ECommerce.Checkout.API.Domain.Orders.ValueObject;

namespace ECommerce.Checkout.API.Application.Mappers
{
    public static class OrderMapper
    {
        public static ShippingAddress ToDomain(this ShippingAddressInput input)
            => ShippingAddress.Create(input.ZipCode, input.Street, input.Number, input.District, input.City, input.State);

        public static OrderItem ToDomain(this OrderItemInput input)
            => OrderItem.Create(input.ProductId, input.ProductName, input.UnitAmountInCents, input.Quantity);

        public static IEnumerable<OrderItem> ToDomain(this IEnumerable<OrderItemInput> inputs)
            => inputs.Select(ToDomain);

        public static OrderResult ToResult(this Order order) => new(
            order.Id,
            order.CustomerId,
            order.Status.ToString(),
            order.TotalAmountInCents,
            order.CreatedAt,
            new ShippingAddressResult(
                order.ShippingAddress.ZipCode,
                order.ShippingAddress.Street,
                order.ShippingAddress.Number,
                order.ShippingAddress.District,
                order.ShippingAddress.City,
                order.ShippingAddress.State),
            order.Items
                .Select(i => new OrderItemResult(i.ProductId, i.ProductName, i.UnitAmountInCents, i.Quantity, i.TotalAmountInCents))
                .ToList());
    }
}
