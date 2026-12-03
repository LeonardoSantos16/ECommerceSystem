using ECommerce.Checkout.API.Application.Abstractions;
using ECommerce.Checkout.API.Application.DTOs;
using ECommerce.Checkout.API.Application.Mappers;
using ECommerce.Checkout.API.Domain.Orders;
using ECommerce.Checkout.API.Domain.Orders.Aggregate;

namespace ECommerce.Checkout.API.Application
{
    public class CreateOrderUseCase
    {
        private readonly IOrderRepository _orderRepository;
        private readonly IOrderEventPublisher _orderEventPublisher;
        public CreateOrderUseCase(IOrderRepository orderRepository, IOrderEventPublisher orderEventPublisher)
        {
            _orderRepository = orderRepository;
            _orderEventPublisher = orderEventPublisher;
        }

        public async Task<OrderResult> ExecuteAsync(CreateOrderCommand command, CancellationToken cancellationToken)
        {
            var existing = await _orderRepository.FindByIdempotencyKey(command.IdempotencyKey, command.CustomerId, cancellationToken);
            if (existing is not null)
                return existing.ToResult();

            var order = Order.Create(
                command.CustomerId,
                command.IdempotencyKey,
                command.ShippingAddress.ToDomain(),
                command.Items.ToDomain());

            if (!await _orderRepository.Create(order, cancellationToken))
            {
                var winner = await _orderRepository.FindByIdempotencyKey(command.IdempotencyKey, command.CustomerId, cancellationToken)
                    ?? throw new InvalidOperationException("Violacao de unicidade sem pedido correspondente.");
                return winner.ToResult();
            }

            await _orderEventPublisher.PublishOrderCreatedAsync(order, cancellationToken);

            return order.ToResult();
        }
    }
}
