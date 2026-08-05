namespace ECommerce.Checkout.API.DTOs
{
    public class Contracts
    {
        public record Order(string Id, string CustomerId, decimal TotalAmount, string Status = "Pending");
    }
}
