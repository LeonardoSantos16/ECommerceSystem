using ECommerce.Checkout.API.Domain.Orders.Aggregate;

namespace ECommerce.Checkout.API.Domain.Orders
{
    public interface IOrderRepository
    {
        Task<bool> Create(Order order, CancellationToken cancellationToken);
        Task<Order?> FindByIdempotencyKey(string idempotencyKey, Guid customerId, CancellationToken cancellationToken);
    }
}
