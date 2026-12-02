using Microsoft.EntityFrameworkCore;
using static ECommerce.Checkout.API.DTOs.Contracts;

namespace ECommerce.Checkout.API.Infrastructure.Context;

public sealed class CheckoutDbContext(DbContextOptions<CheckoutDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("orders");

            order.HasKey(o => o.Id);
            order.Property(o => o.Id).HasColumnName("id").HasMaxLength(64).ValueGeneratedNever();

            order.Property(o => o.CustomerId).HasColumnName("customer_id").HasMaxLength(64).IsRequired();
            order.Property(o => o.TotalAmount).HasColumnName("total_amount").HasPrecision(18, 2);
            order.Property(o => o.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
        });
    }
}
