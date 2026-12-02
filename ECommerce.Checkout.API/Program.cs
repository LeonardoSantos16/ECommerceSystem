using Ecommerce.Contracts.Events;
using ECommerce.Checkout.API.Consurmers;
using ECommerce.Checkout.API.Infrastructure.Context;
using Ecommerce.SharedKernel.Errors;
using Ecommerce.SharedKernel.HealthChecks;
using Ecommerce.SharedKernel.Observability;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Serilog;
using static ECommerce.Checkout.API.DTOs.Contracts;

SerilogExtensions.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddSerilogLogging("checkout");

    builder.AddGlobalExceptionHandling(map =>
    {
        // A ordem importa: PostgresException herda de NpgsqlException, entao a
        // violacao de unicidade precisa ser resolvida antes da regra de indisponibilidade.
        map.Map(ex => ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
            ? new ExceptionMapping(StatusCodes.Status409Conflict, "Conflict", "Ja existe um pedido com este Id.")
            : null);

        // So falha de conexao/IO vira 503. PostgresException e erro devolvido pelo
        // servidor (constraint, SQL invalido) -- o banco esta de pe, entao cai no 500.
        // O EF embrulha a falha de conexao (DbUpdateException no SaveChanges,
        // InvalidOperationException "transient failure" nas queries), por isso a busca na cadeia.
        map.Map(ex =>
        {
            for (var inner = ex; inner is not null; inner = inner.InnerException)
            {
                if (inner is NpgsqlException)
                {
                    return inner is PostgresException
                        ? null
                        : new ExceptionMapping(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
                }
            }

            return null;
        });

        map.Map<Confluent.Kafka.KafkaException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
    });

    var postgresConnectionString = builder.Configuration.GetConnectionString("Postgres")!;
    var kafkaBootstrap = builder.Configuration["Kafka:BootstrapServers"]!;

    builder.Services.AddDbContextPool<CheckoutDbContext>(options =>
        options.UseNpgsql(postgresConnectionString));

    builder.Services.AddOpenApi();

    builder.Services.AddHealthChecks()
        .AddNpgSql(
            connectionString: postgresConnectionString,
            name: "postgres",
            failureStatus: HealthStatus.Unhealthy,
            tags: ["ready", "db"],
            timeout: TimeSpan.FromSeconds(2))
        .AddKafka(
            setup =>
            {
                setup.BootstrapServers = kafkaBootstrap;
                setup.MessageTimeoutMs = 1500;
                setup.SocketTimeoutMs = 1500;
                setup.MessageSendMaxRetries = 0;
            },
            topic: "healthchecks-topic",
            name: "kafka",
            failureStatus: HealthStatus.Unhealthy,
            tags: ["ready", "messaging"],
            timeout: TimeSpan.FromSeconds(3));

    builder.Services.AddMassTransit(x =>
    {
        x.ConfigureHealthCheckOptions(options =>
        {
            options.Name = "masstransit";
            options.Tags.Clear();
            options.Tags.Add("dependencies");
        });

        x.UsingInMemory((context, cfg) =>
        {
            cfg.ConfigureEndpoints(context);
        });

        x.AddRider(rider =>
        {
            rider.AddConsumer<PaymentApprovedConsumer>();

            rider.AddProducer<OrderCreatedEvent>("order-created-topic");

            rider.UsingKafka((context, k) =>
            {
                k.Host(kafkaBootstrap);
                k.ClientId = $"checkout-{Guid.NewGuid()}";
                k.TopicEndpoint<PaymentApprovedEvent>("payment-approved-topic", "checkout-service-group", e =>
                {
                    e.CreateIfMissing(t =>
                    {
                        t.NumPartitions = 1;
                        t.ReplicationFactor = 1;
                    });
                    e.ConfigureConsumer<PaymentApprovedConsumer>(context);
                    e.AutoOffsetReset = Confluent.Kafka.AutoOffsetReset.Earliest;
                });
            });
        });
    });

    var app = builder.Build();

    app.UseGlobalExceptionHandling();

    app.UseRequestLogging();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.MapPost("/api/checkout/orders", async (
        Order order,
        HttpContext httpContext,
        CheckoutDbContext db,
        ITopicProducer<OrderCreatedEvent> producer) =>
    {
        httpContext.SetCorrelationId(order.Id);

        order = order with { Status = "Pending" };

        db.Orders.Add(order);
        await db.SaveChangesAsync();

        await producer.Produce(new OrderCreatedEvent
        {
            OrderId = order.Id,
            CustomerId = order.CustomerId,
            TotalAmount = order.TotalAmount,
            CreatedAt = DateTime.UtcNow
        });

        return Results.Accepted($"/api/checkout/orders/{order.Id}", order);
    });

    app.MapDefaultHealthChecks();

    app.Run();
}
// HostAbortedException e como o `dotnet ef` interrompe o host em design time
// para extrair o DbContext -- nao e falha de startup.
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Falha fatal no startup do Checkout");
}
finally
{
    Log.CloseAndFlush();
}
