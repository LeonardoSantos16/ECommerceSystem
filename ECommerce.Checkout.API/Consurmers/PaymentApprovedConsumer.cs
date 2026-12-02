using ECommerce.Checkout.API.Infrastructure.Context;
using Ecommerce.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace ECommerce.Checkout.API.Consurmers
{
    public class PaymentApprovedConsumer : IConsumer<PaymentApprovedEvent>
    {
        private readonly CheckoutDbContext _db;
        private readonly ILogger<PaymentApprovedConsumer> _logger;

        public PaymentApprovedConsumer(CheckoutDbContext db, ILogger<PaymentApprovedConsumer> logger)
        {
            _db = db;
            _logger = logger;
        }

        public async Task Consume(ConsumeContext<PaymentApprovedEvent> context)
        {
            var orderId = context.Message.OrderId;

            var updated = await _db.Orders
                .Where(o => o.Id == orderId && o.Status == "Pending")
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, "Approved"), context.CancellationToken);

            if (updated > 0)
            {
                _logger.LogInformation("Pedido {OrderId} atualizado para o status: APPROVED.", orderId);
                return;
            }

            var exists = await _db.Orders.AnyAsync(o => o.Id == orderId, context.CancellationToken);

            if (exists)
            {
                _logger.LogInformation("Pedido {OrderId} ja estava aprovado. Evento ignorado.", orderId);
            }
            else
            {
                _logger.LogWarning("Pedido {OrderId} não foi encontrado para atualização de status.", orderId);
            }
        }
    }
}
