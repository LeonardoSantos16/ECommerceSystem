namespace ECommerce.Payment.API.DTOs
{
    
    public record Order(string Id, string CustomerId, decimal TotalAmount);
}
