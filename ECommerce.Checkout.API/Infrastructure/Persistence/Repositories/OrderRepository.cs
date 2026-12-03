using ECommerce.Checkout.API.Domain.Orders;
using ECommerce.Checkout.API.Domain.Orders.Aggregate;
using ECommerce.Checkout.API.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ECommerce.Checkout.API.Infrastructure.Persistence.Repositories
{
    public class OrderRepository : IOrderRepository
    {
        private readonly CheckoutDbContext _context;

        public OrderRepository(CheckoutDbContext context)
        {
            _context = context;
        }

        public async Task<bool> Create(Order order, CancellationToken cancellationToken)
        {
            _context.Add(order);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                _context.ChangeTracker.Clear();
                return false;
            }
        }

        public async Task<Order?> FindByIdempotencyKey(string idempotencyKey, Guid customerId, CancellationToken cancellationToken)
        {
            var order = await _context.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.CustomerId == customerId && o.IdempotencyKey == idempotencyKey, cancellationToken);
            return order;
        }
    }
}
