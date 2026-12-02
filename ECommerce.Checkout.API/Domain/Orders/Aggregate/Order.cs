using ECommerce.BuildingBlocks.Domain;
using ECommerce.Checkout.API.Domain.Orders.Exceptions;
using ECommerce.Checkout.API.Domain.Orders.ValueObject;

namespace ECommerce.Checkout.API.Domain.Orders.Aggregate
{
    public class Order : AggregateRootBase<Guid>
    {
        public const int IdempotencyKeyMaxLength = 64;

        private readonly List<OrderItem> _items = [];

        public Guid CustomerId { get; private set; }
        public StatusOrder Status { get; private set; }
        public string IdempotencyKey { get; private set; }
        public DateTime CreatedAt { get; private set; }
        public ShippingAddress ShippingAddress { get; private set; }
        public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

        // Calculado a partir dos itens; nunca informado de fora.
        // Fica persistido para consultas e para o evento, mas só o agregado o altera.
        public long TotalAmountInCents { get; private set; }

        private Order(Guid id, Guid customerId, string idempotencyKey, ShippingAddress shippingAddress, List<OrderItem> items)
            : base(id)
        {
            CustomerId = customerId;
            IdempotencyKey = idempotencyKey;
            ShippingAddress = shippingAddress;
            Status = StatusOrder.Pending;
            CreatedAt = DateTime.UtcNow;
            _items.AddRange(items);
            TotalAmountInCents = CalculateTotal(_items);
        }

        private Order() : base(Guid.Empty)
        {
            IdempotencyKey = null!;
            ShippingAddress = null!;
        }

        public static Order Create(
            Guid customerId, string idempotencyKey, ShippingAddress shippingAddress, IEnumerable<OrderItem> items)
        {
            ArgumentNullException.ThrowIfNull(shippingAddress);

            var itemList = items?.ToList() ?? [];

            if (itemList.Count == 0)
                throw new DomainValidationException(nameof(Items), "O pedido deve ter pelo menos um item.");

            return new Order(
                Guid.NewGuid(),
                Guard.NotEmpty(customerId, nameof(CustomerId)),
                Guard.NotEmpty(idempotencyKey, nameof(IdempotencyKey), IdempotencyKeyMaxLength),
                shippingAddress,
                itemList);
        }

        public void MarkAsPaid()
        {
            if (Status is not (StatusOrder.Pending or StatusOrder.AwaitingPayment))
                throw new InvalidOrderStatusTransitionException(Status, StatusOrder.Paid);

            Status = StatusOrder.Paid;
        }

        private static long CalculateTotal(IEnumerable<OrderItem> items)
            => items.Aggregate(0L, (total, item) => checked(total + item.TotalAmountInCents));
    }
}
