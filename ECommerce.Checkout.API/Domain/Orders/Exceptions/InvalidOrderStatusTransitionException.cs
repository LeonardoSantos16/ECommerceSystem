using ECommerce.Checkout.API.Domain.Orders.Aggregate;
using Ecommerce.SharedKernel.Errors;

namespace ECommerce.Checkout.API.Domain.Orders.Exceptions
{
    public sealed class InvalidOrderStatusTransitionException(StatusOrder from, StatusOrder to)
        : DomainException(
            "Invalid Order Status Transition",
            StatusCodes.Status409Conflict,
            $"O pedido não pode passar de {from} para {to}.")
    {
        public StatusOrder From { get; } = from;
        public StatusOrder To { get; } = to;
    }
}
