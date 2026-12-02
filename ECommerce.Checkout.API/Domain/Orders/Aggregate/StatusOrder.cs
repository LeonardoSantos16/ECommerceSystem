namespace ECommerce.Checkout.API.Domain.Orders.Aggregate
{
    public enum StatusOrder
    {
        Pending,
        AwaitingPayment,
        Paid,
        Shipped,
        Delivered,
        Canceled
    }
}
