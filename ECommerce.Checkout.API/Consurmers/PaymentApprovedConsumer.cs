using ECommerce.Checkout.API.Domain.Orders.Aggregate;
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
            if (!Guid.TryParse(context.Message.OrderId, out var orderId))
            {
                _logger.LogWarning("Evento de pagamento com OrderId invalido: {OrderId}. Evento ignorado.", context.Message.OrderId);
                return;
            }

            var order = await _db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, context.CancellationToken);

            if (order is null)
            {
                _logger.LogWarning("Pedido {OrderId} não foi encontrado para atualização de status.", orderId);
                return;
            }

            if (order.Status == StatusOrder.Paid)
            {
                _logger.LogInformation("Pedido {OrderId} ja estava pago. Evento ignorado.", orderId);
                return;
            }

            order.MarkAsPaid();

            await _db.SaveChangesAsync(context.CancellationToken);

            _logger.LogInformation("Pedido {OrderId} atualizado para o status: {Status}.", orderId, order.Status);
        }
    }
}
