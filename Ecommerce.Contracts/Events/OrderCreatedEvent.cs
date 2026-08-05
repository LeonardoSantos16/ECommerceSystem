using System;
using System.Collections.Generic;
using System.Text;

namespace Ecommerce.Contracts.Events
{
    public record OrderCreatedEvent
    {
        public required string OrderId { get; init; }
        public required string CustomerId { get; init; }
        public decimal TotalAmount { get; init; }
        public DateTime CreatedAt { get; init; } = DateTime.Now;
    }
}
