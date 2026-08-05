namespace Ecommerce.Contracts.Events
{
    public record PaymentApprovedEvent
    {
        public required string OrderId { get; init; }
        public required string CustomerId { get; init; }
        public required DateTime ApprovedAt { get; init; }
    }
}
