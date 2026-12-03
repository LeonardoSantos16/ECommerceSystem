using Ecommerce.Contracts.Events;
using ECommerce.Checkout.API.Application.Abstractions;
using ECommerce.Checkout.API.Domain.Orders.Aggregate;
using MassTransit;

namespace ECommerce.Checkout.API.Infrastructure.Messaging
{
    public sealed class KafkaOrderEventPublisher(ITopicProducer<OrderCreatedEvent> producer) : IOrderEventPublisher
    {
        public Task PublishOrderCreatedAsync(Order order, CancellationToken cancellationToken)
            => producer.Produce(new OrderCreatedEvent
            {
                OrderId = order.Id.ToString(),
                CustomerId = order.CustomerId.ToString(),
                TotalAmount = order.TotalAmountInCents / 100m,
                CreatedAt = order.CreatedAt
            }, cancellationToken);
    }
}
