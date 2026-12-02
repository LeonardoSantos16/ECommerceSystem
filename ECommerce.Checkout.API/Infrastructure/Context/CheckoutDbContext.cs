using ECommerce.Checkout.API.Domain.Orders.Aggregate;
using ECommerce.Checkout.API.Domain.Orders.ValueObject;
using Microsoft.EntityFrameworkCore;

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
            order.Property(o => o.Id).HasColumnName("id").ValueGeneratedNever();

            order.Property(o => o.CustomerId).HasColumnName("customer_id").IsRequired();

            order.Property(o => o.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(20).IsRequired();

            order.Property(o => o.IdempotencyKey).HasColumnName("idempotency_key")
                .HasMaxLength(Order.IdempotencyKeyMaxLength).IsRequired();
            order.HasIndex(o => new { o.CustomerId, o.IdempotencyKey }).IsUnique()
                .HasDatabaseName("ux_orders_customer_idempotency_key");

            order.Property(o => o.CreatedAt).HasColumnName("created_at").IsRequired();

            order.Property(o => o.TotalAmountInCents).HasColumnName("total_amount_in_cents").IsRequired();

            order.Property<uint>("Version").IsRowVersion();

            order.ComplexProperty(o => o.ShippingAddress, address =>
            {
                address.Property(a => a.ZipCode).HasColumnName("shipping_zip_code")
                    .HasMaxLength(ShippingAddress.ZipCodeLength).IsFixedLength().IsRequired();
                address.Property(a => a.Street).HasColumnName("shipping_street")
                    .HasMaxLength(ShippingAddress.StreetMaxLength).IsRequired();
                address.Property(a => a.Number).HasColumnName("shipping_number")
                    .HasMaxLength(ShippingAddress.NumberMaxLength).IsRequired();
                address.Property(a => a.District).HasColumnName("shipping_district")
                    .HasMaxLength(ShippingAddress.DistrictMaxLength).IsRequired();
                address.Property(a => a.City).HasColumnName("shipping_city")
                    .HasMaxLength(ShippingAddress.CityMaxLength).IsRequired();
                address.Property(a => a.State).HasColumnName("shipping_state")
                    .HasMaxLength(ShippingAddress.StateLength).IsFixedLength().IsRequired();
            });

            order.OwnsMany(o => o.Items, item =>
            {
                item.ToTable("order_items");

                item.WithOwner().HasForeignKey("order_id");
                item.Property<int>("id").ValueGeneratedOnAdd();
                item.HasKey("id");

                item.Property(i => i.ProductId).HasColumnName("product_id").IsRequired();
                item.Property(i => i.ProductName).HasColumnName("product_name")
                    .HasMaxLength(OrderItem.ProductNameMaxLength).IsRequired();
                item.Property(i => i.UnitAmountInCents).HasColumnName("unit_amount_in_cents").IsRequired();
                item.Property(i => i.Quantity).HasColumnName("quantity").IsRequired();

                item.Ignore(i => i.TotalAmountInCents);
            });

            order.Navigation(o => o.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}
