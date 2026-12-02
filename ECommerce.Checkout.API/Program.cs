using Ecommerce.Contracts.Events;
using ECommerce.BuildingBlocks.Domain;
using ECommerce.Checkout.API.Consurmers;
using ECommerce.Checkout.API.Domain.Orders.Aggregate;
using ECommerce.Checkout.API.Domain.Orders.ValueObject;
using ECommerce.Checkout.API.DTOs;
using ECommerce.Checkout.API.Infrastructure.Context;
using Ecommerce.SharedKernel.Errors;
using Ecommerce.SharedKernel.HealthChecks;
using Ecommerce.SharedKernel.Observability;
using MassTransit;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Serilog;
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
            ? new ExceptionMapping(StatusCodes.Status409Conflict, "Conflict", "O registro viola uma restricao de unicidade.")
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
        CreateOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        HttpContext httpContext,
        CheckoutDbContext db,
        ITopicProducer<OrderCreatedEvent> producer,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Bad Request",
                detail: "O header Idempotency-Key e obrigatorio.");
        }

        idempotencyKey = idempotencyKey.Trim();

        var existing = await FindByIdempotencyKeyAsync(db, request.CustomerId, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return AcceptedOrder(existing);
        }

        var address = request.ShippingAddress
            ?? throw new DomainValidationException(nameof(request.ShippingAddress), "O endereco de entrega e obrigatorio.");

        var order = Order.Create(
            request.CustomerId,
            idempotencyKey,
            ShippingAddress.Create(address.ZipCode, address.Street, address.Number, address.District, address.City, address.State),
            (request.Items ?? []).Select(i => OrderItem.Create(i.ProductId, i.ProductName, i.UnitAmountInCents, i.Quantity)));

        httpContext.SetCorrelationId(order.Id.ToString());

        db.Orders.Add(order);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();

            var winner = await FindByIdempotencyKeyAsync(db, request.CustomerId, idempotencyKey, cancellationToken);
            if (winner is null)
            {
                throw;
            }

            return AcceptedOrder(winner);
        }

        await producer.Produce(new OrderCreatedEvent
        {
            OrderId = order.Id.ToString(),
            CustomerId = order.CustomerId.ToString(),
            TotalAmount = order.TotalAmountInCents / 100m,
            CreatedAt = order.CreatedAt
        }, cancellationToken);

        return AcceptedOrder(order);
    });

    static Task<Order?> FindByIdempotencyKeyAsync(
        CheckoutDbContext db, Guid customerId, string idempotencyKey, CancellationToken cancellationToken)
        => db.Orders
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.CustomerId == customerId && o.IdempotencyKey == idempotencyKey, cancellationToken);

    static IResult AcceptedOrder(Order order)
        => Results.Accepted($"/api/checkout/orders/{order.Id}", OrderResponse.From(order));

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
