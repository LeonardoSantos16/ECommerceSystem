using Ecommerce.Contracts.Events;
using MassTransit;

namespace Ecommerce.Notification.API.Consumers
{
    public class PaymentApprovedNotificationConsumer : IConsumer<PaymentApprovedEvent>
    {
        private readonly ILogger<PaymentApprovedNotificationConsumer> _logger;

        public PaymentApprovedNotificationConsumer(ILogger<PaymentApprovedNotificationConsumer> logger)
        {
            _logger = logger;
        }
        public async Task Consume(ConsumeContext<PaymentApprovedEvent> context)
        {
            var message = context.Message;

            _logger.LogInformation("Enviando e-mail para o cliente {CustomerId} sobre o pedido {OrderId}", message.CustomerId, message.OrderId);

            await Task.Delay(500);

            _logger.LogInformation("E-mail enviado: pedido {OrderId} pago com sucesso em {ApprovedAt}", message.OrderId, message.ApprovedAt);
        }
    }
}
