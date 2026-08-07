using Ecommerce.Contracts.Events;
using ECommerce.Checkout.API.Consurmers;
using Ecommerce.SharedKernel.Errors;
using Ecommerce.SharedKernel.HealthChecks;
using Ecommerce.SharedKernel.Observability;
using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Driver;
using Serilog;
using static ECommerce.Checkout.API.DTOs.Contracts;

SerilogExtensions.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddSerilogLogging("checkout");

    builder.AddGlobalExceptionHandling(map =>
    {
        map.Map<MongoException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
        map.Map<Confluent.Kafka.KafkaException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
    });

    var mongoConnectionString = builder.Configuration.GetConnectionString("MongoDb");
    var mongoDatabaseName = builder.Configuration["MongoDb:Database"]!;
    var kafkaBootstrap = builder.Configuration["Kafka:BootstrapServers"]!;

    var mongoClient = new MongoClient(mongoConnectionString);
    var database = mongoClient.GetDatabase(mongoDatabaseName);

    builder.Services.AddSingleton(database);
    builder.Services.AddSingleton<IMongoClient>(mongoClient);

    builder.Services.AddOpenApi();

    builder.Services.AddHealthChecks()
        .AddMongoDb(
            clientFactory: sp => sp.GetRequiredService<IMongoClient>(),
            databaseNameFactory: _ => mongoDatabaseName,
            name: "mongodb",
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
        IMongoDatabase db,
        ITopicProducer<OrderCreatedEvent> producer) =>
    {
        httpContext.SetCorrelationId(order.Id);

        var collection = db.GetCollection<Order>("orders");

        await collection.InsertOneAsync(order);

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
catch (Exception ex)
{
    Log.Fatal(ex, "Falha fatal no startup do Checkout");
}
finally
{
    Log.CloseAndFlush();
}
