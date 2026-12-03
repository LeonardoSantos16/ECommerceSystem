using ECommerce.BuildingBlocks.Domain;
using ECommerce.Checkout.API.Application.DTOs;
using ECommerce.Checkout.API.DTOs;

namespace ECommerce.Checkout.API.Controllers.Mappers
{
    public static class OrderApiMapper
    {
        public static CreateOrderCommand ToCommand(this CreateOrderRequest request, string idempotencyKey)
        {
            var address = request.ShippingAddress
                ?? throw new DomainValidationException(nameof(request.ShippingAddress), "O endereco de entrega e obrigatorio.");

            return new CreateOrderCommand(
                request.CustomerId,
                idempotencyKey,
                new ShippingAddressInput(address.ZipCode, address.Street, address.Number, address.District, address.City, address.State),
                (request.Items ?? [])
                    .Select(i => new OrderItemInput(i.ProductId, i.ProductName, i.UnitAmountInCents, i.Quantity))
                    .ToList());
        }

        public static OrderResponse ToResponse(this OrderResult result) => new(
            result.Id,
            result.CustomerId,
            result.Status,
            result.TotalAmountInCents,
            result.CreatedAt,
            new ShippingAddressRequest(
                result.ShippingAddress.ZipCode,
                result.ShippingAddress.Street,
                result.ShippingAddress.Number,
                result.ShippingAddress.District,
                result.ShippingAddress.City,
                result.ShippingAddress.State),
            result.Items
                .Select(i => new OrderItemRequest(i.ProductId, i.ProductName, i.UnitAmountInCents, i.Quantity))
                .ToList());
    }
}
