using Ecommerce.Contracts.Events;
using ECommerce.Payment.API.Consumers;
using Ecommerce.SharedKernel.Errors;
using Ecommerce.SharedKernel.HealthChecks;
using Ecommerce.SharedKernel.Observability;
using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Polly;
using Polly.CircuitBreaker;
using Serilog;
using StackExchange.Redis;

// Bootstrap logger: cobre falhas de startup antes do container de DI existir.
// O AddSerilogLogging abaixo troca o Log.Logger estatico pelo logger definitivo no Build().
SerilogExtensions.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddSerilogLogging("payment");

    builder.AddGlobalExceptionHandling(map =>
    {
        map.Map<RedisException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
        map.Map<Confluent.Kafka.KafkaException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
        map.Map<BrokenCircuitException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
    });

    var kafkaBootstrap = builder.Configuration["Kafka:BootstrapServers"]!;
    var redisConnectionString = builder.Configuration.GetConnectionString("Redis")!;

    // Os callbacks rodam em runtime, depois do Build(), entao o Log estatico
    // aqui ja resolve para o logger completo -- estes eventos chegam no Seq.
    var circuitBreakerPolicy = Policy.Handle<HttpRequestException>()
        .Or<TimeoutException>()
        .CircuitBreakerAsync(
            exceptionsAllowedBeforeBreaking: 2,
            durationOfBreak: TimeSpan.FromSeconds(30),
            onBreak: (exception, timespan) =>
            {
                Log.Warning(exception, "Circuit breaker ABERTO por {BreakSeconds}s", timespan.TotalSeconds);
            },
            onReset: () =>
            {
                Log.Information("Circuit breaker FECHADO. Operando normalmente.");
            },
            onHalfOpen: () =>
            {
                Log.Information("Circuit breaker MEIO-ABERTO. Testando proxima requisicao...");
            }
         );

    builder.Services.AddSingleton<AsyncCircuitBreakerPolicy>(circuitBreakerPolicy);
    builder.Services.AddControllers();
    builder.Services.AddOpenApi();
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    {
        var options = ConfigurationOptions.Parse(redisConnectionString);
        options.AbortOnConnectFail = false;
        options.ConnectTimeout = 3000;
        return ConnectionMultiplexer.Connect(options);
    });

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
            rider.AddConsumer<OrderCreatedConsumer>();
            rider.AddProducer<PaymentApprovedEvent>("payment-approved-topic");

            rider.UsingKafka((context, k) =>
            {
                k.Host(kafkaBootstrap);
                k.TopicEndpoint<OrderCreatedEvent>("order-created-topic", "payment-service-group", e =>
                {
                    e.CreateIfMissing(t =>
                    {
                        t.NumPartitions = 1;
                        t.ReplicationFactor = 1;
                    });
                    e.UseMessageRetry(r =>
                    {
                        r.Exponential(3, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2));
                    });
                    e.ConfigureConsumer<OrderCreatedConsumer>(context);

                    e.AutoOffsetReset = Confluent.Kafka.AutoOffsetReset.Earliest;
                });
            });
        });
    });

    builder.Services.AddHealthChecks()
        // Redis fica fora da readiness: nenhum endpoint HTTP daqui o usa.
        // Com o AbortOnConnectFail = false acima: Redis fora nao impede atender.
        .AddRedis(
            sp => sp.GetRequiredService<IConnectionMultiplexer>(),
            name: "redis",
            failureStatus: HealthStatus.Unhealthy,
            tags: ["dependencies", "cache"],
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

    var app = builder.Build();

    app.UseGlobalExceptionHandling();

    app.UseRequestLogging();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.UseHttpsRedirection();

    app.UseAuthorization();

    app.MapControllers();

    app.MapDefaultHealthChecks();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Falha fatal no startup do Payment");
}
finally
{
    // O sink do Seq envia em lotes: sem o flush o ultimo lote se perde no shutdown.
    Log.CloseAndFlush();
}
