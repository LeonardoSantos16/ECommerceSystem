using Ecommerce.Contracts.Events;
using ECommerce.Checkout.API.Consurmers;
using HealthChecks.UI.Client;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Driver;
using Serilog;
using Serilog.Events;
using static ECommerce.Checkout.API.DTOs.Contracts;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, configuration) =>
    {
        configuration.ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("ServiceName", "checkout");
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

    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = (httpContext, elapsed, ex) =>
        {
            if (ex is not null || httpContext.Response.StatusCode > 499)
                return LogEventLevel.Error;

            if (httpContext.Request.Path.StartsWithSegments("/health"))
                return LogEventLevel.Verbose;

            return LogEventLevel.Information;
        };
    });

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.MapPost("/api/checkout/orders", async (
        Order order,
        IMongoDatabase db,
        ITopicProducer<OrderCreatedEvent> producer) =>
    {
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

    app.MapHealthChecks("/health/live", new HealthCheckOptions
    {
        Predicate = _ => false,
        ResponseWriter = (ctx, _) => ctx.Response.WriteAsync("OK")
    }).AllowAnonymous();

    app.MapHealthChecks("/health/ready", new HealthCheckOptions
    {
        Predicate = c => c.Tags.Contains("ready"),
        ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse,

        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
        }
    }).AllowAnonymous();

    // O 503 aqui e para monitoracao -- nao tira instancia do balanceamento.
    app.MapHealthChecks("/health/dependencies", new HealthCheckOptions
    {
        Predicate = c => c.Tags.Contains("dependencies"),
        ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse,
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
        }
    }).AllowAnonymous();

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
