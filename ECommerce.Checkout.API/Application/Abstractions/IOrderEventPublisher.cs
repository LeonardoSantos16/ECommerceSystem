using ECommerce.Checkout.API.Domain.Orders.Aggregate;

namespace ECommerce.Checkout.API.Application.Abstractions
{
    public interface IOrderEventPublisher
    {
        Task PublishOrderCreatedAsync(Order order, CancellationToken cancellationToken);
    }
}
