using ECommerce.BuildingBlocks.Domain;

namespace ECommerce.Checkout.API.Domain.Orders.ValueObject
{
    public sealed record OrderItem
    {
        public const int ProductNameMaxLength = 200;

        public Guid ProductId { get; }
        public string ProductName { get; }
        public long UnitAmountInCents { get; }
        public int Quantity { get; }

        public long TotalAmountInCents => checked(UnitAmountInCents * Quantity);

        // Usado pelo Create e pelo EF Core (binding pelos nomes dos parâmetros).
        private OrderItem(Guid productId, string productName, long unitAmountInCents, int quantity)
        {
            ProductId = productId;
            ProductName = productName;
            UnitAmountInCents = unitAmountInCents;
            Quantity = quantity;
        }

        public static OrderItem Create(Guid productId, string productName, long unitAmountInCents, int quantity)
        {
            return new OrderItem(
                Guard.NotEmpty(productId, nameof(ProductId)),
                Guard.NotEmpty(productName, nameof(ProductName), ProductNameMaxLength),
                Guard.NotNegative(unitAmountInCents, nameof(UnitAmountInCents)),
                Guard.Positive(quantity, nameof(Quantity)));
        }
    }
}
