using Ecommerce.Contracts.Events;
using Ecommerce.SharedKernel.Errors;
using Ecommerce.SharedKernel.HealthChecks;
using Ecommerce.SharedKernel.Observability;
using ECommerce.Checkout.API.Application;
using ECommerce.Checkout.API.Application.Abstractions;
using ECommerce.Checkout.API.Consurmers;
using ECommerce.Checkout.API.Domain.Orders;
using ECommerce.Checkout.API.Infrastructure.Context;
using ECommerce.Checkout.API.Infrastructure.Messaging;
using ECommerce.Checkout.API.Infrastructure.Persistence.Repositories;
using MassTransit;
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
        map.Map(ex => ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
            ? new ExceptionMapping(StatusCodes.Status409Conflict, "Conflict", "O registro viola uma restricao de unicidade.")
            : null);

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
    builder.Services.AddScoped<IOrderRepository, OrderRepository>();
    builder.Services.AddScoped<IOrderEventPublisher, KafkaOrderEventPublisher>();
    builder.Services.AddScoped<CreateOrderUseCase>();

    builder.Services.AddControllers();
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

    app.MapControllers();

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
